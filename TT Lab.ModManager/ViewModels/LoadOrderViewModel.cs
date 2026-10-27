using System.Collections.ObjectModel;
using System.Linq;
using TT_Lab.Mods.Install;

namespace TT_Lab.ModManager.ViewModels;

// A mod of the load order: the plan's version of it, and whether it's in only because others need it
internal sealed record LoadOrderItem(string Id, string Name, string Version, bool Pulled)
{
    public string Text => Pulled ? $"{Name} {Version} (needed)" : $"{Name} {Version}";
}

// The enabled mods in the order they're installed in, the later ones' values winning: what they depend on first, else the player's order,
// which dragging a mod (or moving it up and down) changes. A mod dropped above one it depends on snaps below it, and the reason is told
internal sealed class LoadOrderViewModel : ViewModelBase
{
    private readonly ModManagerModel _model;
    private string _reasons = string.Empty;
    private LoadOrderItem? _selected;

    public LoadOrderViewModel(ModManagerModel model)
    {
        _model = model;
        MoveUp = new Command(() => MoveBy(-1), () => Selected != null && Items.IndexOf(Selected) > 0);
        MoveDown = new Command(() => MoveBy(1), () => Selected != null && Items.IndexOf(Selected) < Items.Count - 1);
        Update();
    }

    public ObservableCollection<LoadOrderItem> Items { get; } = [];

    public LoadOrderItem? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                MoveUp.RaiseCanExecuteChanged();
                MoveDown.RaiseCanExecuteChanged();
            }
        }
    }

    // Why the last move put mods elsewhere than where they went
    public string Reasons
    {
        get => _reasons;
        private set => Set(ref _reasons, value);
    }

    public Command MoveUp { get; }

    public Command MoveDown { get; }

    // The mod moved to the place (an index of the list), dependencies kept first
    public void Move(string id, int index)
    {
        var move = _model.Move(id, index);
        Reasons = string.Join("\n", move.Reasons);
        Selected = Items.FirstOrDefault(item => item.Id == id);
    }

    internal void Update()
    {
        var selected = Selected?.Id;
        var items = _model.Plan.Mods.Select(mod => new LoadOrderItem(mod.Id, mod.Manifest.Name, mod.Version.ToString(), mod.Pulled)).ToList();
        if (!items.SequenceEqual(Items))
        {
            Items.Clear();
            foreach (var item in items)
            {
                Items.Add(item);
            }
        }

        Selected = Items.FirstOrDefault(item => item.Id == selected);
        MoveUp.RaiseCanExecuteChanged();
        MoveDown.RaiseCanExecuteChanged();
    }

    private void MoveBy(int step)
    {
        if (Selected == null)
        {
            return;
        }

        var index = Items.IndexOf(Selected);
        Move(Selected.Id, index + step);
    }
}
