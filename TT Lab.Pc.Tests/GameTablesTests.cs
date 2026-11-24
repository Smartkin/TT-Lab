using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.Pc.Tables;
using TT_Lab.Tests.Support;

namespace TT_Lab.Pc.Tests;

// Tables.json of made-up executables: the tables found wherever they are by what they hold, their layouts in the releases, and what isn't there left out
public sealed class GameTablesTests
{
    private const uint Languages = 0x108000;
    private const uint Titles = 0x108100;
    private const uint Screens = 0x108200;
    private const uint Movies = 0x108300;
    private const uint FogList = 0x108400;
    private const uint Fog = 0x109010;

    // The PAL release's addresses
    private const uint PalLanguages = 0x2E6F00;
    private const uint PalTitles = 0x2E7060;
    private const uint PalScreens = 0x2E70C8;
    private const uint PalMovies = 0x2E70F8;
    private const uint PalFog = 0x2F6FF8;

    private static readonly string?[] ScreenNames =
        ["Legal", @"Loading\A", @"Loading\B", @"Loading\C", @"GameOver\A", @"GameOver\B", @"GameOver\C", @"GameOver\D", @"GameOver\E", null, null, @"Credits\A"];

    // Words and texts at addresses of a test ELF
    private sealed class Executable
    {
        private readonly Dictionary<uint, uint> _words = [];
        private uint _nextText = TestElf.LoadAddress + 0x40;

        public Executable Put(uint address, params uint[] words)
        {
            for (var index = 0; index < words.Length; index++)
            {
                _words[address + (uint)index * 4] = words[index];
            }

            return this;
        }

        public uint Text(string text)
        {
            var address = _nextText;
            var bytes = Encoding.ASCII.GetBytes(text + "\0");
            Array.Resize(ref bytes, (bytes.Length + 3) & ~3);
            for (var at = 0; at < bytes.Length; at += 4)
            {
                Put(address + (uint)at, BitConverter.ToUInt32(bytes, at));
            }

            _nextText += (uint)bytes.Length;
            return address;
        }

        // Pointers to the texts, 0 for none
        public Executable PutTexts(uint address, params string?[] texts) => Put(address, texts.Select(text => text == null ? 0 : Text(text)).ToArray());

        public Executable PutFog(uint address)
        {
            for (var table = 0; table < 8; table++)
            {
                Put(address + (uint)table * 0x400, Enumerable.Range(0, 256).Select(slot => FogColor(table, slot)).ToArray());
            }

            return this;
        }

        public Executable PutFogList(uint address, uint fog) => Put(address, Enumerable.Range(0, 8).Select(table => fog + (uint)table * 0x400).ToArray());

        public Executable PutMovies(uint address, params (string File, uint Bits)[] movies)
        {
            return Put(address, movies.SelectMany(movie => new[] { Text(movie.File), movie.Bits }).ToArray());
        }

        public byte[] Make() => TestElf.Make(new Dictionary<string, uint>(), _words, symbolTable: false);
    }

    // A slot of a table is told by its red, the alphas end at the one leaving the picture as it is
    private static uint FogColor(int table, int slot) => (uint)slot | (uint)(table + 0x10) << 8 | (uint)(0xF0 - table) << 16 | (uint)((slot + 1) / 2) << 24;

    private static uint Bits(bool widescreen, uint streams, uint width, uint height) => (widescreen ? 1u : 0) | streams << 1 | width << 4 | height << 16;

    // An executable with every table
    private static Executable Whole(string without = "")
    {
        var executable = new Executable();
        if (without != "Languages")
        {
            executable.PutTexts(Languages, "English", "French", "German", "Spanish", "Italian");
        }

        if (without != "LevelTitles")
        {
            executable.PutTexts(Titles, "Hub01", "Level01", "Level01", "Level02", "Hub01");
        }

        if (without != "ScreenPictures")
        {
            executable.PutTexts(Screens, ScreenNames);
        }

        if (without != "Movies")
        {
            executable.PutMovies(Movies, (@"FMV\Logo", Bits(false, 1, 640, 480)), (@"FMV\One_a", Bits(true, 5, 512, 288)),
                (@"FMV\More\Last", Bits(false, 1, 512, 448)));
        }

        if (without != "Fog")
        {
            executable.PutFog(Fog).PutFogList(FogList, Fog);
        }

        return executable;
    }

    private static GameTables Read(Executable executable) => GameTables.Read(executable.Make());

    private static IEnumerable<string?> Strings(JToken? table, string key) => table!.Select(entry => (string?)entry[key]);

    private static IEnumerable<string?> LanguagesOf(GameTables tables) => tables.ToJson()["Languages"]!.Select(language => (string?)language);

    private static void AssertMovie(string file, bool widescreen, int audioStreams, int width, int height, JToken? movie)
    {
        var expected = new JObject { ["File"] = file, ["Widescreen"] = widescreen, ["AudioStreams"] = audioStreams, ["Width"] = width, ["Height"] = height };
        Assert.True(JToken.DeepEquals(expected, movie), $"{movie}");
    }

    [Fact]
    public void EveryTableIsThereAfterTheFormat()
    {
        var tables = Read(Whole());

        Assert.Empty(tables.Warnings);
        Assert.Equal(["Format", "Fog", "Movies", "LevelTitles", "ScreenPictures", "Languages"], tables.ToJson().Properties().Select(property => property.Name));
        Assert.Equal(PcFormat.Number, (int)tables.ToJson()["Format"]!);
    }

    [Fact]
    public void LanguagesAreInTheOrderOfTheirNumbers()
    {
        Assert.Equal(["English", "French", "German", "Spanish", "Italian"], LanguagesOf(Read(Whole())));
    }

    // The NTSC releases: a list of one among other pointers to texts
    [Fact]
    public void ALanguageOfItsOwnIsFoundAmongOtherPointers()
    {
        var tables = Read(Whole("Languages").PutTexts(Languages, "Code", "AgentLab", "American", null, "Other"));

        Assert.Empty(tables.Warnings);
        Assert.Equal(["American"], LanguagesOf(tables));
    }

    [Fact]
    public void LevelTitlesAreTheLanguagesPictures()
    {
        // Pointers to a title somewhere else are no table
        var titles = Read(Whole().PutTexts(Titles - 0x40, "Level08").PutTexts(Titles + 0x40, "Level09")).ToJson()["LevelTitles"];

        Assert.Equal(["Hub01", "Level01", "Level01", "Level02", "Hub01"], Strings(titles, "Title"));
        Assert.Equal("Language/Titles/{language}/Level02.png", (string?)titles![3]!["Picture"]);
    }

    [Fact]
    public void ScreenPicturesSayWhatTheyAreFor()
    {
        var screens = Read(Whole()).ToJson()["ScreenPictures"];

        Assert.Equal(["Legal", "Loading", "Loading", "Loading", "GameOverCortex", "GameOverCrash", "GameOverCrashAndCortex", "GameOverMechaBandicoot", "GameOverNina",
            "Gallery", "Gallery", "Credits"], Strings(screens, "Use"));
        Assert.Equal(["Language/Legal/{language}.png", "Language/Loading/A.png", "Language/Loading/B.png", "Language/Loading/C.png", "Language/GameOver/A.png",
            "Language/GameOver/B.png", "Language/GameOver/C.png", "Language/GameOver/D.png", "Language/GameOver/E.png", null, null, "Language/Credits/A.png"],
            Strings(screens, "Picture"));
        Assert.Equal(JTokenType.Null, screens![9]!["Picture"]!.Type);
    }

    // PAL 1.01's and NTSC 2.00's layout
    [Fact]
    public void AMoviesWordIsUnpacked()
    {
        var movies = Read(Whole()).ToJson()["Movies"];

        Assert.Equal(["FMV/LOGO.mp4", "FMV/ONE_A.mp4", "FMV/MORE/LAST.mp4"], Strings(movies, "File"));
        AssertMovie("FMV/ONE_A.mp4", true, 5, 512, 288, movies![1]);
        AssertMovie("FMV/MORE/LAST.mp4", false, 1, 512, 448, movies[2]);
    }

    // NTSC 1.00's: what's in the byte next to the first isn't anything
    [Fact]
    public void AMovieOfThreeWordsIsReadToo()
    {
        var executable = Whole("Movies");
        executable.Put(Movies, executable.Text(@"FMV\Logo"), 640u << 16, 480, executable.Text(@"FMV\One_a"), 512u << 16 | 0xCD01, 0xCDCD0000 | 288,
            executable.Text(@"FMV\Two"), 512u << 16 | 0x100, 448);
        var tables = Read(executable);

        Assert.Empty(tables.Warnings);
        var movies = tables.ToJson()["Movies"];
        Assert.Equal(["FMV/LOGO.mp4", "FMV/ONE_A.mp4", "FMV/TWO.mp4"], Strings(movies, "File"));
        AssertMovie("FMV/ONE_A.mp4", true, 1, 512, 288, movies![1]);
        AssertMovie("FMV/TWO.mp4", false, 1, 512, 448, movies[2]);
    }

    // A palette's bits 3 and 4 of an index change places in the GS's memory, what the executable has is in that order
    [Theory]
    [InlineData(0, 0)]
    [InlineData(7, 7)]
    [InlineData(8, 16)]
    [InlineData(15, 23)]
    [InlineData(16, 8)]
    [InlineData(23, 15)]
    [InlineData(24, 24)]
    [InlineData(40, 48)]
    [InlineData(0x93, 0x8B)]
    [InlineData(255, 255)]
    public void AFogEntryIsTheOneADepthLooksUp(int entry, int slot)
    {
        var fog = Read(Whole()).ToJson()["Fog"]!;

        Assert.Equal(8, fog.Count());
        Assert.All(fog, table => Assert.Equal(256, table.Count()));
        for (var table = 0; table < 8; table++)
        {
            Assert.Equal([slot, table + 0x10, 0xF0 - table, (slot + 1) / 2], fog[table]![entry]!.Select(value => (int)value));
        }
    }

    // Lists of pointers as far apart, to what a fog table can't be: an alpha past the one leaving the picture as it is, and nothing at all
    [Fact]
    public void OnlyAListOfFogTablesIsTheFogs()
    {
        const uint others = 0x110000;
        const uint empty = 0x114000;
        var executable = Whole().PutFog(others).Put(others, 0xEE).Put(others + 0x420, 0x81000000).PutFogList(FogList - 0x40, others)
            .Put(empty + 0x4000, 1).PutFogList(FogList - 0x20, empty);

        Assert.Equal(0, (int)Read(executable).ToJson()["Fog"]![0]![0]![0]!);

        // A pointer to the first table alone
        var tables = Read(executable.Put(FogList, [Fog, .. new uint[7]]));
        Assert.Null(tables.ToJson()["Fog"]);
        Assert.Contains("fog colors", Assert.Single(tables.Warnings));
    }

    [Theory]
    [InlineData("Fog", "fog colors")]
    [InlineData("Movies", "movies")]
    [InlineData("LevelTitles", "level titles")]
    [InlineData("ScreenPictures", "screen pictures")]
    [InlineData("Languages", "languages")]
    public void ATableThatIsntThereIsLeftOutWithAWarning(string table, string what)
    {
        var tables = Read(Whole(table));

        var warning = Assert.Single(tables.Warnings);
        Assert.Contains($"no {what} in", warning);
        Assert.Contains(PcFormat.TablesEntry, warning);
        var keys = tables.ToJson().Properties().Select(property => property.Name).ToList();
        Assert.Equal(5, keys.Count);
        Assert.DoesNotContain(table, keys);
    }

    [Fact]
    public void APointerOnItsOwnIsNoTable()
    {
        var titles = Read(Whole("LevelTitles").PutTexts(Titles, "Level09"));
        Assert.Contains("level titles", Assert.Single(titles.Warnings));

        var movies = Read(Whole("Movies").PutMovies(Movies, (@"FMV\Logo", Bits(false, 1, 640, 480))));
        Assert.Contains("movies", Assert.Single(movies.Warnings));
    }

    [Fact]
    public void ScreenPicturesOfAnotherShapeAreLeftOut()
    {
        var tables = Read(Whole("ScreenPictures").PutTexts(Screens, [.. ScreenNames[..9], null, @"Extras\A", @"Credits\A"]));

        Assert.Contains("screen pictures", Assert.Single(tables.Warnings));
    }

    // PAL's executable with other names in it
    [Fact]
    public void PalsAddressesAreLookedAtWhenNothingIsFound()
    {
        var titles = Enumerable.Range(1, 25).Select(number => $"World{number}").ToArray();
        var movies = Enumerable.Range(1, 20).Select(number => ($@"Video\{number}", Bits(false, 3, 320, 240))).ToArray();
        var tables = Read(new Executable().PutTexts(PalLanguages, "One", "Two", "Three", "Four", "Five").PutTexts(PalTitles, titles)
            .PutTexts(PalScreens, ["Warning", .. ScreenNames[1..]]).PutMovies(PalMovies, movies).PutFog(PalFog));

        Assert.Empty(tables.Warnings);
        var json = tables.ToJson();
        Assert.Equal(["One", "Two", "Three", "Four", "Five"], LanguagesOf(tables));
        Assert.Equal(titles, Strings(json["LevelTitles"], "Title"));
        Assert.Equal("Language/Warning/{language}.png", (string?)json["ScreenPictures"]![0]!["Picture"]);
        Assert.Equal(20, json["Movies"]!.Count());
        AssertMovie("VIDEO/20.mp4", false, 3, 320, 240, json["Movies"]![19]);
        Assert.Equal(16, (int)json["Fog"]![0]![8]![0]!);
    }

    // What the tables hold is looked for first: another release has anything else at PAL's addresses
    [Fact]
    public void WhatATableHoldsComesBeforePalsAddress()
    {
        var titles = Enumerable.Range(1, 25).Select(number => $"World{number}").ToArray();
        var tables = Read(Whole().PutTexts(PalLanguages, "One", "Two", "Three", "Four", "Five").PutTexts(PalTitles, titles));

        Assert.Equal(5, LanguagesOf(tables).Count());
        Assert.Equal("English", LanguagesOf(tables).First());
        Assert.Equal("Hub01", (string?)tables.ToJson()["LevelTitles"]![0]!["Title"]);
    }

    [Fact]
    public void WhatIsntAnExecutableIsOneWarning()
    {
        var tables = GameTables.Read("BOOT2 = cdrom0:"u8.ToArray());

        Assert.Contains("isn't an ELF file", Assert.Single(tables.Warnings));
        Assert.Equal(["Format"], tables.ToJson().Properties().Select(property => property.Name));
    }

    [Fact]
    public void TheJsonIsTheCallersOwn()
    {
        var tables = Read(Whole());
        tables.ToJson()["Languages"]!.Children().First().Remove();

        Assert.Equal(5, tables.ToJson()["Languages"]!.Count());
    }
}
