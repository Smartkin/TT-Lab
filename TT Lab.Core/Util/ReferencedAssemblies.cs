using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TT_Lab.Util;

// What a published single file can leave out without a word, a package only a project reference brings in (Publish.targets): every assembly
// TT Lab.Core and TwinTech reference loaded, the ones that don't with why. The self-tests of the published files check it (the ModManager's
// --self-test, TT Lab's --self-test-plugins): TT Lab's had no Microsoft.Msagl, which only the blueprints' layout loads
internal static class ReferencedAssemblies
{
    public static List<string> NotLoading()
    {
        var missing = new List<string>();
        var references = new[] { typeof(ReferencedAssemblies).Assembly, typeof(Twinsanity.Libraries.ADPCM).Assembly }.SelectMany(assembly => assembly.GetReferencedAssemblies())
            .DistinctBy(name => name.FullName);
        foreach (var name in references)
        {
            try
            {
                Assembly.Load(name);
            }
            catch (Exception exception) when (exception is FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                missing.Add($"{name.Name}: {exception.Message.Trim()}");
            }
        }

        return missing;
    }
}
