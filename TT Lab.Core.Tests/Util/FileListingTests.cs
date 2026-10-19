using System.Security.Cryptography;
using System.Text;
using TT_Lab.Util;

namespace TT_Lab.Tests.Util;

// A listing is what a disc, a plugin or a mod's files are in one hash: the same files listed in any order hash the same, and every line
// says one file's path, length and content
public sealed class FileListingTests
{
    private static readonly string A = new('A', 64);
    private static readonly string B = string.Concat(Enumerable.Repeat("0123456789ABCDEF", 4));
    private static readonly string C = string.Concat(Enumerable.Repeat("fedcba9876543210", 4));

    [Fact]
    public void TheListingIsALineOfEveryFileInTheOrdinalOrderOfThePaths()
    {
        (string, long, string)[] files = [("a/b", 3, A), ("B/x", 10, B), ("a.b", 0, C), ("é.txt", 1234567890123, C)];

        var text = FileListing.Text(files);

        // Upper case before lower case, '.' before '/', bytes past ASCII last: the code units' order whatever the culture
        Assert.Equal($"B/x\t10\t{B.ToLowerInvariant()}\na.b\t0\t{C}\na/b\t3\t{A.ToLowerInvariant()}\né.txt\t1234567890123\t{C}\n", text);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant(), FileListing.Sha256(files));
    }

    [Fact]
    public void TheOrderTheFilesComeInDoesntMatter()
    {
        (string, long, string)[] files = [("Crash6/Crash.BH", 4096, A), ("Crash6/Crash.BD", 123456789, B), ("SLES_525.68", 2000000, C)];

        Assert.Equal(FileListing.Sha256(files), FileListing.Sha256(files.AsEnumerable().Reverse()));
        Assert.Equal(64, FileListing.Sha256(files).Length);
        Assert.Matches("^[0-9a-f]{64}$", FileListing.Sha256(files));
    }

    [Fact]
    public void ListingNothingIsTheHashOfNothing()
    {
        Assert.Equal("", FileListing.Text([]));
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", FileListing.Sha256([]));
    }

    // Each of them could make two listings read alike
    [Fact]
    public void WhatWouldBreakTheLinesIsRefused()
    {
        Assert.Throws<ArgumentException>(() => FileListing.Sha256([("a\tb", 1, A)]));
        Assert.Throws<ArgumentException>(() => FileListing.Sha256([("a\nb", 1, A)]));
        Assert.Throws<ArgumentException>(() => FileListing.Sha256([("", 1, A)]));
        Assert.Throws<ArgumentException>(() => FileListing.Sha256([("a", -1, A)]));
        Assert.Throws<ArgumentException>(() => FileListing.Sha256([("a", 1, "abc")]));
        Assert.Throws<ArgumentException>(() => FileListing.Sha256([("a", 1, new string('g', 64))]));
        Assert.Throws<ArgumentException>(() => FileListing.Sha256([("a", 1, A), ("b", 1, B), ("a", 2, C)]));
    }

    [Fact]
    public void AFilesHashIsItsContents()
    {
        var bytes = Encoding.UTF8.GetBytes("Crash Twinsanity");
        using var stream = new MemoryStream(bytes);

        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), FileListing.Sha256Of(stream));
    }

    // A plugin's or a mod's folder: every file with its path from the folder, hidden ones too, links as what they lead to
    [Fact]
    public void AFoldersFilesAreListedWithTheirPathsFromIt()
    {
        var folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "sub", "deeper"));
            File.WriteAllText(Path.Combine(folder, "plugin.json"), "{}");
            File.WriteAllText(Path.Combine(folder, ".hidden"), "hidden");
            File.WriteAllBytes(Path.Combine(folder, "sub", "deeper", "Core.dll"), [1, 2, 3]);
            Directory.CreateDirectory(Path.Combine(folder, "empty"));
            if (!OperatingSystem.IsWindows())
            {
                File.CreateSymbolicLink(Path.Combine(folder, "link.json"), "plugin.json");
                File.CreateSymbolicLink(Path.Combine(folder, "dangling"), "nowhere");
                Directory.CreateSymbolicLink(Path.Combine(folder, "sub", "up"), "..");
            }

            var files = FileListing.OfFolder(folder).OrderBy(file => file.Path, StringComparer.Ordinal).ToList();

            List<(string, long, string)> expected =
            [
                (".hidden", 6, FileListing.Sha256OfFile(Path.Combine(folder, ".hidden"))),
                ("plugin.json", 2, FileListing.Sha256OfFile(Path.Combine(folder, "plugin.json"))),
                ("sub/deeper/Core.dll", 3, FileListing.Sha256OfFile(Path.Combine(folder, "sub", "deeper", "Core.dll")))
            ];
            if (!OperatingSystem.IsWindows())
            {
                expected.Insert(1, ("link.json", 2, FileListing.Sha256OfFile(Path.Combine(folder, "plugin.json"))));
            }

            Assert.Equal(expected, files);
            Assert.Equal(FileListing.Sha256(expected), FileListing.Sha256(FileListing.OfFolder(folder)));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
