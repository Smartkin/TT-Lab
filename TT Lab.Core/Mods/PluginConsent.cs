using System.Collections.Generic;

namespace TT_Lab.Mods;

// What the user is asked before a plugin's core part a mod carries runs: the plugin's ID and version, the SHA-256 of the part (a
// Util.FileListing of its plugin.json and core files), which a consent is bound to, and the mods carrying it
internal sealed record PluginConsent(string Id, string Version, string CorePartSha256, IReadOnlyList<string> CarriedBy);
