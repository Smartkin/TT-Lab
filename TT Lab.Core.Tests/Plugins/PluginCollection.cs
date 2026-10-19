using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Plugins;

// The tests that load plugins run alone, after the others (what a plugin registers is global to the process), the test plugin loaded once
// for them and what they loaded taken back once they're done. A project can be opened in them (nothing runs alongside)
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PluginCollection : ICollectionFixture<LoadedTestPlugin>
{
    public const string Name = "Plugins";
}
