using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Pc.Documents;
using TT_Lab.Pc.Packaging;

namespace TT_Lab.Pc;

// Sound effects. A spoken one is the same sound in every language: one link stands for all of them ({language}), so they're named alike, each its own entry
// whatever its samples, and where one of them is another in a level they all have that level's path
internal sealed partial class PcPackager
{
    private const string SoundExtension = ".wav";

    private readonly Dictionary<string, string> _spokenUnits = new(StringComparer.Ordinal);
    private readonly PackagePaths _spokenPaths = new();

    // A spoken sound: its assets by their languages
    private sealed record SpokenSound(string Key, SortedDictionary<string, SoundEffect> Languages)
    {
        public SoundEffect First => Languages.Values.First();
    }

    private void MakeSounds()
    {
        var made = new ConcurrentDictionary<(string Uri, string? Level), Content>();
        var sounds = _made.OfType<SoundEffect>().ToList();
        // A level's own values of a sound (its rate, its loop) make it another
        ForEach(sounds.SelectMany(sound => Versions(sound)).ToList(), "Sound effects", 0.14, 0.21, version => version.Asset.URI, version =>
        {
            made[(version.Asset.URI, version.Level?.Path)] = Add(SoundDocuments.Bytes(ViewOf(version)), false);
        });
        var spoken = sounds.Where(sound => LanguageOf(sound) != null).ToList();
        var plain = sounds.Where(sound => LanguageOf(sound) == null)
            .SelectMany(sound => Contexts(sound, LevelsWith(sound.URI)).Select(context => (Sound: sound, context.Level, context.Version)))
            .Where(context => made.ContainsKey((context.Sound.URI, context.Version)))
            .Select(context => ContentOf(context.Sound, context.Level, made[(context.Sound.URI, context.Version)], PcKinds.SoundEffect, SoundExtension)).ToList();
        Assign(PcKinds.SoundEffect, plain, over: _source.Base is { } package ? new PlainBase(package, spoken.SelectMany(sound => PathsOf(package, sound))) : null);
        MakeSpokenSounds(spoken, made);
    }

    private IEnumerable<string?> PathsOf(PackageBase package, IAsset asset) => _levels.Select(level => package.PathOf(asset.URI, level.Path)).Append(package.PathOf(asset.URI, null));

    private void MakeSpokenSounds(IEnumerable<SoundEffect> assets, ConcurrentDictionary<(string Uri, string? Level), Content> made)
    {
        var spoken = SpokenSoundsOf(assets);
        var contents = new List<AssetContent>();
        foreach (var sound in spoken)
        {
            foreach (var asset in sound.Languages.Values)
            {
                _spokenUnits[asset.URI] = sound.Key;
            }

            var stem = EntryNames.StemOfSpoken(sound.First, PcKinds.SoundEffect);
            foreach (var level in _levels.Where(level => sound.Languages.Values.Any(asset => level.Has(asset.URI))).Select(level => (string?)level.Path).DefaultIfEmpty(null))
            {
                if (PartsOf(sound, level) is { Count: > 0 } parts)
                {
                    contents.Add(new AssetContent(sound.Key, level, SpokenBase.ContentOf(parts), PcKinds.SoundEffect, stem, SoundExtension, Origin.Of(sound.First.URI)));
                }
            }
        }

        _book.Assign(contents, false, _spokenPaths, _source.Base is { } package ? new SpokenBase(package, spoken.ToDictionary(sound => sound.Key, LanguagesOf, StringComparer.Ordinal)) : null);
        var sounds = spoken.ToDictionary(sound => sound.Key, StringComparer.Ordinal);
        foreach (var (key, level) in contents.Select(content => (content.Uri, content.Level)))
        {
            var path = _spokenPaths[key, level]!;
            foreach (var (language, content) in PartsOf(sounds[key], level))
            {
                var languagePath = EntryNames.WithLanguage(path, language);
                var asset = sounds[key].Languages[language];
                _paths.Set(asset.URI, null, EntryNames.WithLanguage(_spokenPaths[key, null]!, language));
                if (level != null)
                {
                    _paths.Set(asset.URI, level, languagePath);
                }

                if (!_entries.TryGetValue(languagePath, out var entry))
                {
                    if (_book.Take(languagePath) is { } taken)
                    {
                        Problem($"{asset.URI}: {taken} is another file's");
                    }

                    SetEntry(languagePath, PcKinds.SoundEffect, content);
                }
                else if (entry.Content != content)
                {
                    Problem($"{asset.URI}: {languagePath} is another sound's");
                }
            }
        }

        // What each language's content is in a level
        SortedDictionary<string, Content> PartsOf(SpokenSound sound, string? level)
        {
            var parts = new SortedDictionary<string, Content>(StringComparer.Ordinal);
            foreach (var (language, asset) in sound.Languages)
            {
                var version = level == null ? null : _levelsByPath[level].VersionOf(asset.URI);
                if (made.TryGetValue((asset.URI, version), out var content))
                {
                    parts[language] = content;
                }
            }

            return parts;
        }
    }

    // The languages' assets of one sound: what a build puts into the languages' sections under one ID (one variant of it) of a package. Two of a language
    // with the ID are sounds of their own
    private List<SpokenSound> SpokenSoundsOf(IEnumerable<SoundEffect> sounds)
    {
        var spoken = new List<SpokenSound>();
        foreach (var sound in sounds.GroupBy(sound => ((string)sound.Package, sound.ID, sound.Variation ?? string.Empty)))
        {
            var byLanguage = sound.GroupBy(asset => LanguageOf(asset)!, StringComparer.Ordinal)
                .ToDictionary(language => language.Key, language => language.OrderBy(asset => (string)asset.URI, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
            for (var index = 0; index < byLanguage.Values.Max(assets => assets.Count); index++)
            {
                var languages = new SortedDictionary<string, SoundEffect>(StringComparer.Ordinal);
                foreach (var (language, assets) in byLanguage.Where(language => index < language.Value.Count))
                {
                    languages[language] = assets[index];
                }

                spoken.Add(new SpokenSound(languages.Values.First().URI, languages));
            }
        }

        foreach (var sound in spoken)
        {
            var missing = _languages.Where(language => !sound.Languages.ContainsKey(language)).ToList();
            if (missing.Count > 0)
            {
                Warn($"{sound.First.URI} isn't spoken in {string.Join(", ", missing)}: there's nothing of it to play there");
            }
        }

        return spoken;
    }

    private static Dictionary<string, string> LanguagesOf(SpokenSound sound)
    {
        return sound.Languages.ToDictionary(language => language.Key, language => (string)language.Value.URI, StringComparer.Ordinal);
    }

    // A base's other sounds: what's the same as a spoken one's isn't its entry, which can be another by now
    private sealed class PlainBase(PackageBase package, IEnumerable<string?> spoken) : IBasePaths
    {
        private readonly HashSet<string> _spoken = spoken.OfType<string>().ToHashSet(StringComparer.Ordinal);

        public string? PathOf(string uri, string? level) => package.PathOf(uri, level);

        public string? HashOf(string path) => package.HashOf(path);

        public string? PathOfContent(string kind, string hash) => package.PathOfContent(kind, hash) is { } path && !_spoken.Contains(path) ? path : null;

        public bool HasPath(string path) => package.HasPath(path);
    }

    // A base's spoken sounds by the paths their languages have in common
    private sealed class SpokenBase(PackageBase package, Dictionary<string, Dictionary<string, string>> sounds) : IBasePaths
    {
        private readonly List<string> _languages = sounds.Values.SelectMany(languages => languages.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        // The languages' contents as one
        public static Content ContentOf(SortedDictionary<string, Content> languages)
        {
            return ContentStore.ContentOf(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', languages.Select(language => $"{language.Key} {language.Value.Hash}"))));
        }

        public string? PathOf(string uri, string? level)
        {
            return sounds[uri].Select(language => package.PathOf(language.Value, level) is { } path ? EntryNames.WithoutLanguage(path, language.Key) : null).FirstOrDefault(path => path != null);
        }

        public string? HashOf(string path)
        {
            var languages = new SortedDictionary<string, Content>(StringComparer.Ordinal);
            foreach (var language in _languages)
            {
                if (package.HashOf(EntryNames.WithLanguage(path, language)) is { } hash)
                {
                    languages[language] = new Content(hash, 0);
                }
            }

            return ContentOf(languages).Hash;
        }

        public string? PathOfContent(string kind, string hash) => null;

        public bool HasPath(string path) => _languages.Any(language => package.HasPath(EntryNames.WithLanguage(path, language)));
    }
}
