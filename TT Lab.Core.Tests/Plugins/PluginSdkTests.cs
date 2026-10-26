using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using TT_Lab.Mods;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Plugins;

// The plugin SDK's check before a plugin compiles (Plugins/Sdk/build/TTLab.Plugin.targets, _TtLabCheckPlugin): an ID and a version TT Lab
// refuses as it loads the plugin (PluginManifest checks them with ModId and SemVer) don't build. The check's patterns take what ModId and
// SemVer take and nothing else, and MSBuild runs it with them
public sealed class PluginSdkTests
{
    private const string CheckTarget = "_TtLabCheckPlugin";

    private static readonly string[] Ids =
    [
        "smartkin.notes", "a.b", "a_b-c.d-e_f", "0.9", "-.-", "_._", $"{new string('a', 32)}.{new string('b', 32)}", $"{new string('a', 33)}.b",
        $"a.{new string('b', 33)}", "con.notes", "prn.notes", "aux.notes", "nul.notes", "com0.notes", "com9.notes", "lpt1.notes", "smartkin.con",
        "smartkin.nul", "smartkin.lpt9", "smartkin.com5", "com10.notes", "smartkin.console", "cons.notes", "nulls.x", "x.auxiliary", "Smartkin.notes",
        "smartkin.Notes", "CON.notes", "smartkin", "a.b.c", ".b", "a.", ".", "", "smart kin.notes", "smärtkin.notes", "smartkin.notes\n",
        "smartkin.no+tes", "smartkin..notes"
    ];

    private static readonly string[] Versions =
    [
        "1.0.0", "0.0.0", "10.20.30", "1.2.3-beta", "1.2.3-beta.1", "1.2.3-0", "1.2.3-0a", "1.2.3-a-b", "1.2.3--", "1.2.3-x.7.z.92",
        "1.2.3+build.5", "1.2.3+001", "1.2.3-alpha+001", "1.2.3-rc.1+exp.sha.5114f85", "2147483647.2147483647.2147483647", "2147483648.0.0",
        "0.2147483648.0", "9999999999.0.0", "1999999999.0.0", "2100000000.0.0", "2147483640.0.0", "2147483650.0.0", "1.0.0-99999999999999",
        "1.0", "1", "1.0.0.0", "01.0.0", "1.01.0", "1.0.01", "1.0.0-01", "1.0.0-", "1.0.0+", "1.0.0-a..b", "1.0.0-a_b", "1.0.0+a+b", "1.0.0+a_b",
        "v1.0.0", " 1.0.0", "1.0.0 ", "1.0.0\n", "1-0.0.0", "1.0.0-é", "", "a.b.c", "1.-1.0"
    ];

    // The check's properties in order, each with the earlier ones put in where it names them: the patterns as MSBuild hands them to the regex
    private static Dictionary<string, string> CheckProperties(out IReadOnlyList<string> written)
    {
        var target = XDocument.Load(TargetsFile()).Root!.Elements("Target").Single(element => (string?)element.Attribute("Name") == CheckTarget);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var raw = new List<string>();
        foreach (var property in target.Elements("PropertyGroup").SelectMany(group => group.Elements()))
        {
            raw.Add(property.Value);
            values[property.Name.LocalName] = Regex.Replace(property.Value, @"\$\(([^)]+)\)", match => values[match.Groups[1].Value]);
        }

        written = raw;
        return values;
    }

    private static string TargetsFile()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, "Plugins", "Sdk", "build", "TTLab.Plugin.targets");
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException("The plugin SDK's TTLab.Plugin.targets wasn't found above the tests");
    }

    [Fact]
    public void TheChecksPatternsTakeTheIdsAndVersionsTtLabTakes()
    {
        var properties = CheckProperties(out var written);
        var ids = new Regex(properties["_TtLabPluginIdPattern"]);
        var versions = new Regex(properties["_TtLabVersionPattern"]);

        // MSBuild hands a property to the regex as it's written: nothing it expands or escapes, and no backslash after a property, which
        // MSBuild on Linux and macOS turns into a slash
        Assert.All(properties.Values, value => Assert.DoesNotMatch(@"[$@%';]", value));
        Assert.All(written, value => Assert.DoesNotMatch(@"\$\([^)]*\)\\", value));
        Assert.All(Ids, id => Assert.True(ids.IsMatch(id) == ModId.IsValid(id), $"\"{id}\": the pattern {(ids.IsMatch(id) ? "takes" : "refuses")} it, ModId doesn't"));
        Assert.All(Versions, version => Assert.True(versions.IsMatch(version) == (SemVer.WhyNot(version) == null),
            $"\"{version}\": the pattern {(versions.IsMatch(version) ? "takes" : "refuses")} it, SemVer doesn't"));
    }

    // A project of the SDK's targets checking a plugin of each ID and version with MSBuild, the way a plugin's build checks itself
    [Fact]
    public async Task MSBuildRefusesWhatTtLabWouldNotLoad()
    {
        var folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", $"sdk_{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            var tooLong = $"smartkin.{new string('n', 33)}";
            var cases = new[] { ("smartkin.notes", "1.2.0-beta.1+build.5"), ("con.notes", "1.0.0"), (tooLong, "1.0.0"), ("smartkin.notes", "01.0.0") };
            var project = new XElement("Project",
                new XElement("ItemGroup", cases.Select((plugin, index) => new XElement("Case", new XAttribute("Include", index), new XAttribute("Id", plugin.Item1),
                    new XAttribute("Version", plugin.Item2)))),
                new XElement("Target", new XAttribute("Name", "Probe"),
                    new XElement("MSBuild", new XAttribute("Projects", "$(MSBuildProjectFullPath)"), new XAttribute("Targets", CheckTarget),
                        new XAttribute("Properties", "TtLabPluginId=%(Case.Id);Version=%(Case.Version);TtLabPluginEntry=Plugin.Entry;TtLabSdkPluginApi=1"),
                        new XAttribute("ContinueOnError", "true"))),
                new XElement("Import", new XAttribute("Project", TargetsFile())));
            var file = Path.Combine(folder, "probe.proj");
            project.Save(file);

            var start = new ProcessStartInfo(TestDotnet.Host())
            {
                WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
            };
            foreach (var argument in new[] { "msbuild", file, "-t:Probe", "-nologo", "-nodeReuse:false", "-v:m" })
            {
                start.ArgumentList.Add(argument);
            }

            // The test run's own MSBuild settings aren't the probe's
            foreach (var variable in start.Environment.Keys.Where(key => key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                start.Environment.Remove(variable);
            }

            using var msbuild = Process.Start(start)!;
            var output = msbuild.StandardOutput.ReadToEndAsync();
            var errors = msbuild.StandardError.ReadToEndAsync();
            await msbuild.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
            var text = await output + await errors;

            Assert.Contains("TtLabPluginId con.notes isn't a plugin ID", text);
            Assert.Contains($"TtLabPluginId {tooLong} isn't a plugin ID", text);
            Assert.Contains("Version 01.0.0 isn't a plugin's version", text);
            Assert.DoesNotContain("TtLabPluginId smartkin.notes isn't", text);
            Assert.DoesNotContain("Version 1.2.0-beta.1+build.5 isn't", text);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
