using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.VisualTree;

namespace TT_Lab.Tests.Support;

// Avalonia's binding warnings of a window's controls, the log sink a test puts in place while it shows the window. Other tests' controls may
// log while this one waits, only the window's own count. A view gets its view model before it's in the window, so what its bindings logged
// then counts once it's there
internal sealed class BindingErrors(Window window) : ILogSink
{
    private readonly List<(object? Source, string Line)> _pending = [];

    public List<string> Lines { get; } = [];

    public void Settle()
    {
        foreach (var entry in _pending.Where(entry => IsInWindow(entry.Source)).ToList())
        {
            Lines.Add(entry.Line);
            _pending.Remove(entry);
        }
    }

    public bool IsEnabled(LogEventLevel level, string area) => area == LogArea.Binding && level >= LogEventLevel.Warning;

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate)
    {
        Log(level, area, source, messageTemplate, []);
    }

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
    {
        if (!IsEnabled(level, area))
        {
            return;
        }

        _pending.Add((source, $"{source}: {messageTemplate} {string.Join(", ", propertyValues)}"));
        Settle();
    }

    // A key binding is in no tree, it's the window's when one of its elements has it
    private bool IsInWindow(object? source)
    {
        if (source is KeyBinding keyBinding)
        {
            return window.GetSelfAndVisualDescendants().OfType<InputElement>().Any(element => element.KeyBindings.Contains(keyBinding));
        }

        if (source is Visual visual && visual.GetVisualRoot() == window)
        {
            return true;
        }

        for (var element = source as StyledElement; element != null; element = element.Parent ?? element.TemplatedParent as StyledElement)
        {
            if (element == window)
            {
                return true;
            }
        }

        return false;
    }
}
