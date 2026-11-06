using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace TT_Lab.Converter.ViewModels;

// The Log tab: the lines the session's log gets (Log.LineWritten, but Debug and Trace, which only go to the file), handed to the UI thread
// in batches at most every 100 ms, the last 2000 of them kept: a line at a time would run ahead of input and drawing when a conversion logs
// thousands
internal sealed class LogViewModel : ViewModelBase, IDisposable
{
    private const int MostLines = 2000;

    private readonly ConcurrentQueue<string> _pending = new();
    private int _flushing;

    public LogViewModel()
    {
        Log.LineWritten += OnLineWritten;
        Log.Cleared += OnCleared;
    }

    public ObservableCollection<string> Lines { get; } = [];

    public void Dispose()
    {
        Log.LineWritten -= OnLineWritten;
        Log.Cleared -= OnCleared;
    }

    // What's waiting goes into the list, on the UI thread
    internal void Flush()
    {
        _flushing = 0;
        while (_pending.TryDequeue(out var line))
        {
            Lines.Add(line);
        }

        while (Lines.Count > MostLines)
        {
            Lines.RemoveAt(0);
        }
    }

    private void OnLineWritten(string line, Log.LogType type)
    {
        if (type is Log.LogType.Debug or Log.LogType.Trace)
        {
            return;
        }

        _pending.Enqueue(line);
        if (System.Threading.Interlocked.Exchange(ref _flushing, 1) == 0)
        {
            // From any thread: a timer of the dispatcher's is made on its thread
            _ = Task.Delay(100).ContinueWith(_ => Dispatcher.UIThread.Post(Flush, DispatcherPriority.Background), TaskScheduler.Default);
        }
    }

    private void OnCleared()
    {
        Dispatcher.UIThread.Post(() =>
        {
            _pending.Clear();
            Lines.Clear();
        });
    }
}
