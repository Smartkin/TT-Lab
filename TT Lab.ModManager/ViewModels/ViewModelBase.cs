using System.Runtime.CompilerServices;
using ReactiveUI;

namespace TT_Lab.ModManager.ViewModels;

internal abstract class ViewModelBase : ReactiveObject
{
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (Equals(field, value))
        {
            return false;
        }

        this.RaiseAndSetIfChanged(ref field, value, propertyName);
        return true;
    }

    protected void Raise(string propertyName) => this.RaisePropertyChanged(propertyName);
}
