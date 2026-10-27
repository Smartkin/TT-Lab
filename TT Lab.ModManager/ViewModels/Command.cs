using System;
using System.Threading.Tasks;
using System.Windows.Input;

namespace TT_Lab.ModManager.ViewModels;

// A command of a view model: no scheduler of ReactiveUI's in between, so tests run it where they are. What it runs of a task is awaited
// by its own continuation, a failure logged like everything the UI thread runs
internal sealed class Command : ICommand
{
    private readonly Func<object?, Task> _execute;
    private readonly Func<bool>? _canExecute;
    private bool _running;

    public Command(Action execute, Func<bool>? canExecute = null) : this(_ =>
    {
        execute();
        return Task.CompletedTask;
    }, canExecute)
    {
    }

    public Command(Func<Task> execute, Func<bool>? canExecute = null) : this(_ => execute(), canExecute)
    {
    }

    public Command(Func<object?, Task> execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => !_running && (_canExecute?.Invoke() ?? true);

    public async void Execute(object? parameter)
    {
        await ExecuteAsync(parameter);
    }

    public async Task ExecuteAsync(object? parameter = null)
    {
        if (!CanExecute(parameter))
        {
            return;
        }

        _running = true;
        RaiseCanExecuteChanged();
        try
        {
            await _execute(parameter);
        }
        catch (Exception exception)
        {
            Log.WriteLine($"{exception.Message}\n{exception}", Log.LogType.Error);
        }
        finally
        {
            _running = false;
            RaiseCanExecuteChanged();
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
