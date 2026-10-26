using Newtonsoft.Json.Linq;
using TT_Lab.Mods;
using TT_Lab.Plugins;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Plugins;

// The consents remembered to run the plugins mods carry: by the plugin's ID, version and the part's SHA-256, another part of a version asked
// about again; forgotten by plugin or all of them; a file that doesn't read remembers nothing
public sealed class PluginConsentStoreTests : IDisposable
{
    private static readonly string Water = new('a', 64);

    private readonly TestPlugins.Root _root = new();

    public void Dispose() => _root.Dispose();

    private string File => Path.Combine(_root.Path, PluginConsentStore.FileName);

    [Fact]
    public void ConsentsAreKeptByIdVersionAndHash()
    {
        var store = new PluginConsentStore(File);
        var water = new PluginConsent("x.water", "1.0.0", Water, ["Beach Remix"]);
        Assert.False(store.IsAllowed(water));

        store.Allow(water);
        store.Allow(new PluginConsent("x.fire", "2.0.0", new string('b', 64), []));

        // Read anew: another program may have changed the file
        var read = new PluginConsentStore(File);
        Assert.True(read.IsAllowed(water));
        Assert.True(read.IsAllowed(water with { CorePartSha256 = Water.ToUpperInvariant(), CarriedBy = [] }));
        Assert.False(read.IsAllowed(water with { Version = "1.0.1" }));
        Assert.False(read.IsAllowed(water with { CorePartSha256 = new string('c', 64) }));
        var allowed = read.Allowed.Single(consent => consent.Id == "x.water");
        Assert.Equal(("1.0.0", Water), (allowed.Version, allowed.CorePartSha256));
        Assert.Equal(["Beach Remix"], allowed.CarriedBy);
        Assert.True(allowed.Allowed > DateTimeOffset.UtcNow.AddMinutes(-5));
        // Allowed again it's one consent
        store.Allow(water);
        Assert.Equal(2, store.Allowed.Count);

        store.Forget("x.water");
        Assert.False(store.IsAllowed(water));
        Assert.Equal(["x.fire"], store.Allowed.Select(consent => consent.Id));
        store.Forget();
        Assert.Empty(store.Allowed);
    }

    [Fact]
    public void AFileThatDoesntReadAllowsNothing()
    {
        System.IO.File.WriteAllText(File, "not JSON");
        var store = new PluginConsentStore(File);
        var water = new PluginConsent("x.water", "1.0.0", Water, []);

        Assert.False(store.IsAllowed(water));
        store.Allow(water);
        Assert.True(store.IsAllowed(water));

        // A newer format's consents aren't taken
        System.IO.File.WriteAllText(File, new JObject
        {
            ["Format"] = 2, ["Allowed"] = new JArray(new JObject { ["Id"] = "x.water", ["Version"] = "1.0.0", ["CorePartSha256"] = Water })
        }.ToString());
        Assert.False(store.IsAllowed(water));
    }
}
