using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Pc.Tables;

// The tables of the game's PS2 executable that sceneries, scripts and the game's screens refer to by number, as the resource package's Tables.json.
// Every release has them at other addresses, so they're found by what they hold. PAL 1.01's addresses (the decomp's) are only looked at when nothing of
// that is found, as in an executable with other names in it. A table that isn't there is left out, which the warnings say
internal sealed class GameTables
{
    // g_GameLanguageNames, g_LevelTitles, g_ScreenPictures, g_Movies and g_FilterPalettes
    private const UInt32 PalLanguages = 0x2E6F00;
    private const UInt32 PalLevelTitles = 0x2E7060;
    private const UInt32 PalScreenPictures = 0x2E70C8;
    private const UInt32 PalMovies = 0x2E70F8;
    private const UInt32 PalFog = 0x2F6FF8;
    private const int PalLanguageCount = 5;
    private const int PalLevelTitleCount = 25;
    private const int PalMovieCount = 20;

    private const int FogTables = 8;
    private const int FogEntries = 256;
    private const int FogEntrySize = 4;
    private const int FogTableSize = FogEntries * FogEntrySize;
    // The alpha that leaves the picture as it is
    private const Byte NoFog = 0x80;

    private const string MoviesFolder = @"FMV\";
    private const UInt32 MovieSize = 8;
    private const UInt32 Ntsc100MovieSize = 12;
    // A pointer on its own isn't a table, and the next one says how big a movie is
    private const int LeastRun = 2;

    private const string LegalScreen = "Legal";
    private const string GalleryUse = "Gallery";
    // What stands for the language's name in a path
    private const string LanguagePlaceholder = "{language}";

    private static readonly HashSet<string> LanguageNames = ["English", "American", "French", "German", "Spanish", "Italian", "Japanese"];
    private static readonly Regex LevelTitle = new(@"^(Hub|Level)\d\d$", RegexOptions.CultureInvariant);

    // What each of the g_ScreenPictures is for (OLEG::TilesPicture). One of the loading screens is picked at random. A gallery's picture is the file the
    // gallery names, it takes the two numbers in turns so that the next one is read
    private static readonly string[] ScreenUses =
    [
        LegalScreen, "Loading", "Loading", "Loading", "GameOverCortex", "GameOverCrash", "GameOverCrashAndCortex", "GameOverMechaBandicoot", "GameOverNina",
        GalleryUse, GalleryUse, "Credits"
    ];

    private readonly JObject _json = new() { ["Format"] = PcFormat.Number };
    private readonly List<string> _warnings = [];

    private GameTables()
    {
    }

    public IReadOnlyList<string> Warnings => _warnings;

    public static GameTables Read(byte[] executable)
    {
        ArgumentNullException.ThrowIfNull(executable);
        var tables = new GameTables();
        ExecutableData data;
        try
        {
            data = new ExecutableData(executable);
        }
        catch (InvalidDataException exception)
        {
            tables._warnings.Add($"The game's executable couldn't be read, {PcFormat.TablesEntry} has nothing of it: {exception.Message}");
            return tables;
        }

        tables.Add("Fog", "fog colors", ReadFog(data));
        tables.Add("Movies", "movies", ReadMovies(data));
        tables.Add("LevelTitles", "level titles", ReadLevelTitles(data));
        tables.Add("ScreenPictures", "screen pictures", ReadScreenPictures(data));
        tables.Add("Languages", "languages", ReadLanguages(data));
        return tables;
    }

    public JObject ToJson() => (JObject)_json.DeepClone();

    private void Add(string key, string what, JArray table)
    {
        if (table.Count == 0)
        {
            _warnings.Add($"TT Lab finds no {what} in the game's executable, {PcFormat.TablesEntry} leaves them out");
            return;
        }

        _json[key] = table;
    }

    // Every table's colors as red, green, blue and alpha. The executable has a table the way the game uploads it to the GS, a CSM1 palette: 16 rows of 16 colors
    // where bits 3 and 4 of an index have changed places. The game (FilterColours) looks a pixel's color up by bits 8 to 15 of its depth, so entry i here is
    // what a depth with i in those bits gets
    private static JArray ReadFog(ExecutableData data)
    {
        var fog = new JArray();
        if (FindFog(data) is not { } address)
        {
            return fog;
        }

        var bytes = data.From(address);
        for (var table = 0; table < FogTables; table++)
        {
            var colors = new JArray();
            for (var index = 0; index < FogEntries; index++)
            {
                var slot = (index & 0xE7) | (index & 0x8) << 1 | (index & 0x10) >> 1;
                var color = bytes.Slice(table * FogTableSize + slot * FogEntrySize, FogEntrySize);
                colors.Add(new JArray((int)color[0], (int)color[1], (int)color[2], (int)color[3]));
            }

            fog.Add(colors);
        }

        return fog;
    }

    // The tables are one after the other, and the game also has a list of pointers to them (g_FilterPaletteColours), which nothing else looks like
    private static UInt32? FindFog(ExecutableData data)
    {
        foreach (var (address, first) in data.Words())
        {
            if (IsFog(data, first) && IsFogList(data, address, first))
            {
                return first;
            }
        }

        return IsFog(data, PalFog) ? PalFog : null;
    }

    private static bool IsFogList(ExecutableData data, UInt32 address, UInt32 first)
    {
        for (UInt32 table = 1; table < FogTables; table++)
        {
            if (data.Word(address + table * ExecutableData.WordSize) != first + table * FogTableSize)
            {
                return false;
            }
        }

        return true;
    }

    // A table's last entry, of the nearest depth that's fogged, leaves the picture as it is, and no alpha is past that one's
    private static bool IsFog(ExecutableData data, UInt32 address)
    {
        var bytes = data.From(address);
        if (bytes.Length < FogTables * FogTableSize)
        {
            return false;
        }

        for (var end = FogTableSize; end <= FogTables * FogTableSize; end += FogTableSize)
        {
            if (bytes[end - 1] != NoFog)
            {
                return false;
            }
        }

        for (var alpha = FogEntrySize - 1; alpha < FogTables * FogTableSize; alpha += FogEntrySize)
        {
            if (bytes[alpha] > NoFog)
            {
                return false;
            }
        }

        return true;
    }

    private static JArray ReadMovies(ExecutableData data)
    {
        var movies = data.LongestRun(IsMovie, MovieSize);
        var ntsc100 = data.LongestRun(IsMovie, Ntsc100MovieSize);
        if (ntsc100.Count > movies.Count)
        {
            return new JArray(ntsc100.Select(movie => ReadNtsc100Movie(data, movie)));
        }

        if (movies.Count < LeastRun)
        {
            movies = data.Table(PalMovies, MovieSize, PalMovieCount);
        }

        return new JArray(movies.Select(movie => ReadMovie(data, movie)));
    }

    private static bool IsMovie(string file) => file.StartsWith(MoviesFolder, StringComparison.OrdinalIgnoreCase);

    // The file and a word of GameMovieBits: whether the picture is 16:9, how many sounds it has (1 for every language, else one for each by its number), its width
    // and its height
    private static JObject ReadMovie(ExecutableData data, UInt32 address)
    {
        var bits = data.Word(address + 0x4);
        return Movie(data, address, (bits & 0x1) != 0, bits >> 0x1 & 0x7, bits >> 0x4 & 0xFFF, bits >> 0x10 & 0xFFF);
    }

    // NTSC 1.00 has whether it's 16:9 in a byte, the width and the height in halfwords at 6 and 8. It has no count of the sounds: it plays the one of the language's
    // number, and has one language
    private static JObject ReadNtsc100Movie(ExecutableData data, UInt32 address)
    {
        var first = data.Word(address + 0x4);
        return Movie(data, address, (first & 0xFF) != 0, 1, first >> 0x10, data.Word(address + 0x8) & 0xFFFF);
    }

    // The path is the converter's of the video, in upper case like the discs' but for the extension
    private static JObject Movie(ExecutableData data, UInt32 address, bool widescreen, UInt32 audioStreams, UInt32 width, UInt32 height) => new()
    {
        ["File"] = $"{data.TextAt(address)!.Replace('\\', '/').ToUpperInvariant()}.mp4",
        ["Widescreen"] = widescreen,
        ["AudioStreams"] = audioStreams,
        ["Width"] = width,
        ["Height"] = height
    };

    // By the area play is in, the number the scripts' SetPlayArea sets: the picture the pause menu shows
    private static JArray ReadLevelTitles(ExecutableData data)
    {
        var titles = data.LongestRun(LevelTitle.IsMatch, ExecutableData.WordSize);
        if (titles.Count < LeastRun)
        {
            titles = data.Table(PalLevelTitles, ExecutableData.WordSize, PalLevelTitleCount);
        }

        return new JArray(titles.Select(address => data.TextAt(address)!).Select(title => new JObject
        {
            ["Title"] = title, ["Picture"] = PictureOf($@"Titles\{LanguagePlaceholder}\{title}")
        }));
    }

    private static JArray ReadScreenPictures(ExecutableData data)
    {
        var pictures = new JArray();
        var start = data.PointersTo(text => text == LegalScreen).Append(PalScreenPictures).FirstOrDefault(address => AreScreenPictures(data, address));
        if (start == 0)
        {
            return pictures;
        }

        for (var number = 0; number < ScreenUses.Length; number++)
        {
            var screen = data.TextAt(start + (UInt32)number * ExecutableData.WordSize);
            // The legal screen is the only one with a picture for each language
            var file = ScreenUses[number] == LegalScreen ? $@"{screen}\{LanguagePlaceholder}" : screen;
            pictures.Add(new JObject { ["Use"] = ScreenUses[number], ["Picture"] = file == null ? JValue.CreateNull() : PictureOf(file) });
        }

        return pictures;
    }

    private static bool AreScreenPictures(ExecutableData data, UInt32 start)
    {
        for (var number = 0; number < ScreenUses.Length; number++)
        {
            var address = start + (UInt32)number * ExecutableData.WordSize;
            if (ScreenUses[number] == GalleryUse ? data.Word(address) != 0 : data.TextAt(address) == null)
            {
                return false;
            }
        }

        return true;
    }

    // By the game's numbers for them, what their folders and files are called on the disc
    private static JArray ReadLanguages(ExecutableData data)
    {
        var languages = data.LongestRun(LanguageNames.Contains, ExecutableData.WordSize);
        if (languages.Count == 0)
        {
            languages = data.Table(PalLanguages, ExecutableData.WordSize, PalLanguageCount);
        }

        return new JArray(languages.Select(address => data.TextAt(address)));
    }

    // A picture of the disc's Language folder, whose PSM is a PNG of the same name in the package
    private static string PictureOf(string file) => $"Language/{file.Replace('\\', '/')}.png";
}
