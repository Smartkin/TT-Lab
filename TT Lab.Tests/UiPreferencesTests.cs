using System.Reflection;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests;

// The editor's settings are keys of its own in the core's store (PreferencesTests in the core's tests), which is the process's
[Collection(ProjectCollection.Name)]
public sealed class UiPreferencesTests
{
    // The editor's keys are registered as soon as one is read, under the names settings files have them by
    [Fact]
    public void TheEditorsKeysAreRegisteredUnderTheirNames()
    {
        var keys = typeof(UiPreferences).GetFields(BindingFlags.Public | BindingFlags.Static).ToList();

        Assert.NotEmpty(keys);
        Assert.All(keys, field =>
        {
            var key = (string)field.GetValue(null)!;
            Assert.Equal(field.Name, key);
            Assert.NotNull(Preferences.GetPreference<object>(key));
        });
    }
}
