using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TT_Lab.Tools.Engine.Patches;

// An engine folder's .gitignore read the way git reads one at a repository's root, the subset the decomp's uses and a little more: blank
// lines and # comments, ! negating, a leading / or a slash in the middle anchoring the pattern to the root (else it matches a name at any
// depth), a trailing / for folders alone, *, ? and [...] within a name, ** across folders, \ escaping, the last matching pattern deciding,
// and whatever is under an ignored folder ignored whatever a later pattern says (git never looks inside one). TT Lab's own engine.json and
// .git are always ignored, after the file's patterns and in any case (Windows' file systems take .GIT for .git). Paths are relative to the
// folder with '/', the file's patterns compared with their case
internal sealed class IgnoreRules
{
    public const string FileName = ".gitignore";

    private static readonly string[] AlwaysIgnored = ["/engine.json", ".git"];

    private readonly List<Rule> _rules;

    private sealed record Rule(Regex Pattern, bool Negated, bool FoldersOnly);

    private IgnoreRules(List<Rule> rules)
    {
        _rules = rules;
    }

    // engine.json and .git alone
    public static IgnoreRules Default { get; } = Parse(string.Empty);

    public static IgnoreRules Parse(string text)
    {
        var rules = new List<Rule>();
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (ParseRule(line, false) is { } rule)
            {
                rules.Add(rule);
            }
        }

        rules.AddRange(AlwaysIgnored.Select(line => ParseRule(line, true)!));
        return new IgnoreRules(rules);
    }

    // The folder's .gitignore, Default when it has none
    public static IgnoreRules Of(string folder)
    {
        var file = Path.Combine(folder, FileName);
        return File.Exists(file) ? Parse(File.ReadAllText(file, Encoding.UTF8)) : Default;
    }

    public bool IsIgnored(string path, bool isFolder)
    {
        var parts = path.Split('/');
        for (var depth = 1; depth < parts.Length; depth++)
        {
            if (Matches(string.Join('/', parts, 0, depth), true))
            {
                return true;
            }
        }

        return Matches(path, isFolder);
    }

    private bool Matches(string path, bool isFolder)
    {
        var ignored = false;
        foreach (var rule in _rules)
        {
            if ((!rule.FoldersOnly || isFolder) && rule.Pattern.IsMatch(path))
            {
                ignored = !rule.Negated;
            }
        }

        return ignored;
    }

    private static Rule? ParseRule(string line, bool ignoreCase)
    {
        // Trailing spaces go unless escaped
        var end = line.Length;
        while (end > 0 && line[end - 1] == ' ' && !(end > 1 && line[end - 2] == '\\'))
        {
            end--;
        }

        var pattern = line[..end];
        if (pattern.Length == 0 || pattern[0] == '#')
        {
            return null;
        }

        var negated = pattern[0] == '!';
        if (negated)
        {
            pattern = pattern[1..];
        }

        var foldersOnly = pattern.EndsWith('/');
        if (foldersOnly)
        {
            pattern = pattern.TrimEnd('/');
        }

        if (pattern.Length == 0)
        {
            return null;
        }

        var anchored = pattern.Contains('/');
        pattern = pattern.TrimStart('/');
        var regex = new StringBuilder("^");
        if (!anchored)
        {
            regex.Append("(?:.*/)?");
        }

        for (var i = 0; i < pattern.Length; i++)
        {
            var character = pattern[i];
            switch (character)
            {
                case '*' when i + 1 < pattern.Length && pattern[i + 1] == '*':
                {
                    var atStart = i == 0 || pattern[i - 1] == '/';
                    var atEnd = i + 2 == pattern.Length || pattern[i + 2] == '/';
                    if (atStart && atEnd)
                    {
                        // **/ any folders (none too), a trailing /** everything inside
                        if (i + 2 == pattern.Length)
                        {
                            regex.Append(".*");
                        }
                        else
                        {
                            regex.Append("(?:.*/)?");
                            i++;
                        }

                        i++;
                    }
                    else
                    {
                        regex.Append("[^/]*");
                        i++;
                    }

                    break;
                }
                case '*':
                    regex.Append("[^/]*");
                    break;
                case '?':
                    regex.Append("[^/]");
                    break;
                case '[' when ClassEnd(pattern, i) is var classEnd && classEnd > i:
                    regex.Append(ClassOf(pattern, i + 1, classEnd));
                    i = classEnd;
                    break;
                case '\\' when i + 1 < pattern.Length:
                    regex.Append(Regex.Escape(pattern[++i].ToString()));
                    break;
                default:
                    regex.Append(Regex.Escape(character.ToString()));
                    break;
            }
        }

        regex.Append('$');
        return new Rule(new Regex(regex.ToString(), RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None)), negated,
            foldersOnly);
    }

    // Where the class starting at the [ ends (its ]), -1 for a [ that starts none; a ] first in the class is one of its characters
    private static int ClassEnd(string pattern, int open)
    {
        var i = open + 1;
        if (i < pattern.Length && pattern[i] is '!' or '^')
        {
            i++;
        }

        if (i < pattern.Length && pattern[i] == ']')
        {
            i++;
        }

        for (; i < pattern.Length; i++)
        {
            if (pattern[i] == ']')
            {
                return i;
            }
        }

        return -1;
    }

    private static string ClassOf(string pattern, int start, int end)
    {
        var regex = new StringBuilder("(?!/)[");
        var i = start;
        if (pattern[i] is '!' or '^')
        {
            regex.Append('^');
            i++;
        }

        for (; i < end; i++)
        {
            var character = pattern[i];
            regex.Append(character is '\\' or ']' or '[' or '^' ? "\\" + character : character.ToString());
        }

        return regex.Append(']').ToString();
    }
}
