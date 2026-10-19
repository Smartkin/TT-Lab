using TT_Lab.Mods;

namespace TT_Lab.Tests.Mods;

public sealed class VersionTests
{
    [Theory]
    [InlineData("0.0.0")]
    [InlineData("1.2.3")]
    [InlineData("1.2.3-alpha")]
    [InlineData("1.2.3-alpha.1")]
    [InlineData("1.0.0-0.3.7")]
    [InlineData("1.0.0-x.7.z.92")]
    [InlineData("1.0.0-x-y-z.--")]
    [InlineData("1.0.0+20130313144700")]
    [InlineData("1.0.0-beta+exp.sha.5114f85")]
    [InlineData("1.0.0+21AF26D3----117B344092BD")]
    [InlineData("2147483647.0.0")]
    public void SemanticVersionsReadAsTheyreWritten(string text)
    {
        Assert.Null(SemVer.WhyNot(text));
        Assert.Equal(text, SemVer.Parse(text).ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.0")]
    [InlineData("1.0.0.0")]
    [InlineData("01.0.0")]
    [InlineData("1.01.0")]
    [InlineData("1.0.00")]
    [InlineData("v1.0.0")]
    [InlineData(" 1.0.0")]
    [InlineData("1.0.0 ")]
    [InlineData("-1.0.0")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0-01")]
    [InlineData("1.0.0-alpha..1")]
    [InlineData("1.0.0-al pha")]
    [InlineData("1.0.0+")]
    [InlineData("1.0.0+a..b")]
    [InlineData("1.0.0-é")]
    [InlineData("2147483648.0.0")]
    public void WhatIsntASemanticVersionIsRefused(string text)
    {
        Assert.NotNull(SemVer.WhyNot(text));
        Assert.False(SemVer.TryParse(text, out _));
        Assert.Throws<FormatException>(() => SemVer.Parse(text));
    }

    // semver.org's order, pre-releases before their release and numbers by their value
    [Fact]
    public void VersionsGoInSemversOrder()
    {
        string[] ordered =
        [
            "0.9.9", "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0", "1.0.1",
            "1.1.0", "1.10.0", "2.0.0-0", "2.0.0"
        ];
        var versions = ordered.Select(SemVer.Parse).ToList();

        for (var i = 1; i < versions.Count; i++)
        {
            Assert.True(versions[i - 1] < versions[i], $"{versions[i - 1]} < {versions[i]}");
            Assert.True(versions[i] > versions[i - 1]);
        }

        Assert.Equal(ordered, Enumerable.Reverse(versions).OrderBy(version => version).Select(version => version.ToString()));
    }

    [Fact]
    public void BuildMetadataIsLeftOutOfTheOrderButNotOfEquality()
    {
        var first = SemVer.Parse("1.0.0+a");
        var second = SemVer.Parse("1.0.0+b");

        Assert.Equal(0, first.CompareTo(second));
        Assert.NotEqual(first, second);
        Assert.Equal(SemVer.Parse("1.0.0+a"), first);
        Assert.Equal(SemVer.Parse("1.0.0"), first.Core);
        Assert.Equal(new SemVer(1, 0, 0), SemVer.Parse("1.0.0"));
    }

    [Theory]
    [InlineData("1.2.3", "1.2.3", true)]
    [InlineData("1.2.3", "1.2.4", false)]
    [InlineData("=1.2.3", "1.2.3", true)]
    [InlineData("^1.2.3", "1.2.3", true)]
    [InlineData("^1.2.3", "1.9.9", true)]
    [InlineData("^1.2.3", "1.2.2", false)]
    [InlineData("^1.2.3", "2.0.0", false)]
    [InlineData("^1.2.3", "2.0.0-beta", false)]
    [InlineData("^1.2.3", "1.3.0-beta", false)]
    [InlineData("^0.2.3", "0.2.9", true)]
    [InlineData("^0.2.3", "0.3.0", false)]
    [InlineData("^0.0.3", "0.0.3", true)]
    [InlineData("^0.0.3", "0.0.4", false)]
    [InlineData("^1.2.3-beta.2", "1.2.3-beta.3", true)]
    [InlineData("^1.2.3-beta.2", "1.2.3", true)]
    [InlineData("^1.2.3-beta.2", "1.2.3-alpha", false)]
    [InlineData("^1.2.3-beta.2", "1.2.4-alpha", false)]
    [InlineData("~1.2.3", "1.2.9", true)]
    [InlineData("~1.2.3", "1.3.0", false)]
    [InlineData("~1.2.3", "1.2.2", false)]
    [InlineData("~1.2.3", "1.3.0-alpha", false)]
    [InlineData(">=1.0.0 <2.0.0", "1.5.0", true)]
    [InlineData(">=1.0.0 <2.0.0", "2.0.0", false)]
    [InlineData(">=1.0.0 <2.0.0", "0.9.9", false)]
    [InlineData(">1.0.0", "1.0.0", false)]
    [InlineData(">1.0.0", "1.0.1", true)]
    [InlineData("<=1.0.0", "1.0.0", true)]
    [InlineData("<=1.0.0", "1.0.1", false)]
    [InlineData("<1.0.0", "0.9.0", true)]
    [InlineData("<1.0.0", "1.0.0-beta", false)]
    [InlineData(">=1.0.0-beta.2", "1.0.0-rc.1", true)]
    [InlineData(">=1.0.0-beta.2", "1.0.0", true)]
    [InlineData(">=1.0.0-beta.2", "1.1.0-alpha", false)]
    [InlineData("1.0.0+build", "1.0.0", true)]
    [InlineData("^2147483647.0.0", "2147483647.2147483647.2147483647", true)]
    [InlineData("^2147483647.0.0", "2147483646.9.9", false)]
    [InlineData("^2147483647.0.0", "2147483647.1.0-beta", false)]
    [InlineData("^0.2147483647.0", "0.2147483647.5", true)]
    [InlineData("^0.2147483647.0", "1.0.0-alpha", false)]
    [InlineData("^0.0.2147483647", "0.0.2147483647", true)]
    [InlineData("^0.0.2147483647", "0.1.0", false)]
    [InlineData("~1.2147483647.0", "1.2147483647.9", true)]
    [InlineData("~1.2147483647.0", "2.0.0-0", false)]
    [InlineData("~2147483647.2147483647.0", "2147483647.2147483647.2147483647", true)]
    public void RangesTakeTheVersionsTheirComparatorsDo(string range, string version, bool takes)
    {
        Assert.Equal(takes, VersionRange.Parse(range).Contains(SemVer.Parse(version)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("^")]
    [InlineData(">= 1.0.0")]
    [InlineData("1.0")]
    [InlineData("~>1.0.0")]
    [InlineData("1.0.0 || 2.0.0")]
    [InlineData("*")]
    [InlineData("1.x")]
    [InlineData("^^1.0.0")]
    public void WhatIsntARangeIsRefused(string text)
    {
        Assert.NotNull(VersionRange.WhyNot(text));
        Assert.False(VersionRange.TryParse(text, out _));
        Assert.Throws<FormatException>(() => VersionRange.Parse(text));
    }

    // The next version of the largest numbers went past an int, and reading the range threw
    [Fact]
    public void EveryComparatorOfTheLargestNumbersIsARange()
    {
        string[] versions = ["2147483647.2147483647.2147483647", "2147483647.0.0", "0.2147483647.0", "0.0.2147483647", "0.2147483647.2147483647", "1.2147483647.0-beta"];
        foreach (var comparator in new[] { "", "=", ">=", ">", "<=", "<", "^", "~" })
        {
            foreach (var version in versions)
            {
                Assert.Null(VersionRange.WhyNot(comparator + version));
                Assert.True(VersionRange.TryParse(comparator + version, out var range));
                Assert.Equal(comparator is "" or "=" or ">=" or "<=" or "^" or "~", range.Contains(SemVer.Parse(version)));
            }
        }

        Assert.Equal("^2147483647.0.0", VersionRange.Caret(SemVer.Parse("2147483647.0.0")).ToString());
    }

    [Fact]
    public void RangesAreWrittenTheOneWay()
    {
        Assert.Equal(">=1.0.0 <2.0.0", VersionRange.Parse("  >=1.0.0   <2.0.0 ").ToString());
        Assert.Equal("1.2.3", VersionRange.Parse("=1.2.3").ToString());
        Assert.Equal("^1.2.0", VersionRange.Caret(SemVer.Parse("1.2.0")).ToString());
        Assert.True(VersionRange.Caret(SemVer.Parse("1.2.0")).Contains(SemVer.Parse("1.9.0")));
        Assert.Equal("1.2.0", VersionRange.Exact(SemVer.Parse("1.2.0")).ToString());
    }

    [Theory]
    [InlineData("smartkin.beach-remix")]
    [InlineData("a.b")]
    [InlineData("a_b.c-d")]
    [InlineData("0.9")]
    [InlineData("abcdefghijklmnopqrstuvwxyz012345.abcdefghijklmnopqrstuvwxyz012345")]
    public void ModIdsAreAnAuthorsNameAndAModsWithOneDot(string id)
    {
        Assert.Null(ModId.WhyNot(id));
        Assert.True(ModId.IsValid(id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("smartkin")]
    [InlineData("a.b.c")]
    [InlineData(".b")]
    [InlineData("a.")]
    [InlineData("A.b")]
    [InlineData("a b.c")]
    [InlineData("a.b/c")]
    [InlineData("é.b")]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456.b")]
    public void WhatIsntAModIdIsRefused(string id)
    {
        Assert.NotNull(ModId.WhyNot(id));
        Assert.False(ModId.IsValid(id));
    }

    // Windows opens the device for a folder named con.beach: the mod opened everywhere and couldn't be extracted there
    [Theory]
    [InlineData("con.beach")]
    [InlineData("nul.beach")]
    [InlineData("aux.x")]
    [InlineData("prn.x")]
    [InlineData("com1.x")]
    [InlineData("lpt9.x")]
    [InlineData("com0.x")]
    [InlineData("smartkin.con")]
    public void DeviceNamesArentIdParts(string id)
    {
        Assert.Contains("the name of a device on Windows", ModId.WhyNot(id));
        Assert.False(ModId.IsValid(id));
    }

    [Theory]
    [InlineData("cons.beach")]
    [InlineData("com10.x")]
    [InlineData("com.x")]
    [InlineData("a.lpt")]
    [InlineData("con-x.beach")]
    public void NamesLikeDevicesAreIdParts(string id)
    {
        Assert.Null(ModId.WhyNot(id));
    }

    [Theory]
    [InlineData("Smartkin", "Beach Remix", "smartkin.beach-remix")]
    [InlineData(null, null, "author.mod")]
    [InlineData("  José ", "Crash's Ñ Mod!!", "jose.crash-s-n-mod")]
    [InlineData("---", "...", "author.mod")]
    [InlineData("a_b", "x--y", "a_b.x-y")]
    [InlineData("Me", "A very long project name that goes on and on", "me.a-very-long-project-name-that-go")]
    [InlineData("Me", "A very long project name that i x", "me.a-very-long-project-name-that-i")]
    [InlineData("Con", "Nul", "con-author.nul-mod")]
    [InlineData("COM1", "Beach", "com1-author.beach")]
    public void SuggestedIdsAreIds(string? author, string? name, string expected)
    {
        var suggested = ModId.Suggest(author, name);

        Assert.Equal(expected, suggested);
        Assert.True(ModId.IsValid(suggested));
    }

    [Fact]
    public void ReleasesMatchByTheirIdAndFiles()
    {
        var release = new ReleaseRecord("PS2", "ps2-pal-1.01", "PS2 PAL 1.01", "SLES_525.68", new string('a', 64), new string('b', 64));

        Assert.True(release.Matches(release with { Name = "Another name" }));
        Assert.True(release.Matches(release with { DiscSha256 = new string('B', 64) }));
        Assert.False(release.Matches(release with { DiscSha256 = new string('c', 64) }));
        Assert.True(release.IsSameRelease(release with { DiscSha256 = new string('c', 64) }));
        Assert.False(release.IsSameRelease(release with { Id = "ps2-ntsc-1.00" }));
        Assert.False(release.Matches(release with { Platform = "Xbox" }));
    }
}
