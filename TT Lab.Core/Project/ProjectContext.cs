using System.Threading;
using TT_Lab.Util;

namespace TT_Lab.Project;

/// <summary>
/// The project open in the process (one at a time), where the core and plugins reach it
/// </summary>
// The manager setting its opened project sets them, the UI may still take the manager from the service locator: it's the same one
public static class ProjectContext
{
    private static IProject? _current;
    private static ProjectManager? _manager;

    /// <summary>
    /// The open project, null while none is. It changes as projects open and close (a plugin's context tells when,
    /// <see cref="Plugins.CorePluginContext.ProjectOpened"/>): read it when it's needed, don't keep it. From any thread
    /// </summary>
    public static IProject? Current => Volatile.Read(ref _current);

    internal static ProjectManager? Manager => Volatile.Read(ref _manager);

    // A project read without a manager keeps the one there was. The directories found are the last project's, or its own as they were
    // before it got opened again
    internal static void Set(IProject? project, ProjectManager? manager)
    {
        if (manager != null)
        {
            Volatile.Write(ref _manager, manager);
        }

        Volatile.Write(ref _current, project);
        DirectoryCase.Forget();
    }

    // No project and no manager: tests reset it once they're done with their project
    internal static void Reset()
    {
        Volatile.Write(ref _manager, null);
        Volatile.Write(ref _current, null);
        DirectoryCase.Forget();
    }
}
