using System.Threading;
using TT_Lab.Util;

namespace TT_Lab.Project;

// The project open in the process and the manager that opened it, where the core reaches them (one project per process). The manager
// setting its opened project sets them, the UI may still take the manager from the service locator: it's the same one
public static class ProjectContext
{
    private static IProject? _current;
    private static ProjectManager? _manager;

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
