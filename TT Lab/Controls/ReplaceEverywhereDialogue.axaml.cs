using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TT_Lab.Assets;
using TT_Lab.Assets.Replace;
using TT_Lab.Project.Links;
using TT_Lab.Util;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Usages;
using TT_Lab.Views;

namespace TT_Lab.Controls;

// What Replace everywhere replaces: the plan made for the replacement picked and the links ticked
internal sealed record ReplaceEverywhereChoice(ReplacePlan Plan, IReadOnlyList<ReplaceUsage> Ticked);

// Asks what replaces an asset everywhere and in which of the links to it: a picker of what can replace it (ReplacePlan.Candidates: its kind,
// its version's for what only its version uses, a command sequence with its packs), then every link to it in a tree of their holders, the
// ones that can take the replacement ticked and the others with why not. Shift and a click on a link ticks every link written the same way
// (through the same pack alias). None when cancelled
internal partial class ReplaceEverywhereDialogue : Window
{
    private readonly LabURI _target = LabURI.Empty;
    private readonly Button? _replace;
    private CancellationTokenSource? _planning;
    private ReplacePlan? _plan;

    public ReplaceEverywhereDialogue()
    {
        InitializeComponent();
    }

    public ReplaceEverywhereDialogue(LabURI target) : this()
    {
        _target = target;
        Candidates = ReplacePlan.Candidates(target);
        var name = UsageCaptions.NameOf(target);
        Title = $"Replace {name} everywhere";
        // Before the link's check box or the tree's selection take the click
        Links.AddHandler(PointerPressedEvent, LinkChoice.TickTheSameOnShiftClick, RoutingStrategies.Tunnel);
        if (Candidates.Count == 0)
        {
            Message.Text = $"Nothing can replace {name}: the project has no other asset of its kind it could be.";
            Pick.IsEnabled = false;
            AddButton("Close", true, true, Close);
            return;
        }

        Message.Text = $"Pick what replaces {name}, then tick the links to it that get it, Shift and a click on a link ticks every link written the same way. " +
                       "The files change right away, the game's assets in your overrides of them; Edit > Undo Replace takes the last replace back while nothing " +
                       "changed what it wrote. Links the replacement can't go into say why, save editors with unsaved changes first.";
        _replace = AddButton("Replace", true, false, Answer);
        AddButton("Cancel", false, true, Close);
        Follow();
    }

    // What the picker offers
    internal IReadOnlyList<LabURI> Candidates { get; } = [];

    // The links of the plan made for the replacement picked last, none before it's made
    internal LinkChoice? Tree { get; private set; }

    // What got picked and ticked once Replace was pressed
    internal ReplaceEverywhereChoice? Answered { get; private set; }

    public static async Task<ReplaceEverywhereChoice?> Ask(LabURI target)
    {
        var dialogue = new ReplaceEverywhereDialogue(target);
        await dialogue.ShowDialog(UiUtils.GetMainWindow());
        return dialogue.Answered;
    }

    private async void Pick_OnClick(object? sender, RoutedEventArgs e)
    {
        var browser = new ResourceBrowserViewModel(Candidates, _plan?.Replacement is { } picked && Candidates.Contains(picked) ? picked : Candidates[0]);
        var picker = new ResourceBrowserView { DataContext = browser };
        if (await picker.ShowDialog<bool?>(this) == true)
        {
            await PickAsync(browser.SelectedLink);
        }
    }

    // Makes the plan for the replacement, what every link to the asset gets of it, and shows its links
    internal async Task PickAsync(LabURI replacement)
    {
        _planning?.Cancel();
        var planning = new CancellationTokenSource();
        _planning = planning;
        _plan = null;
        Tree = null;
        Links.ItemsSource = null;
        Picked.Text = UsageCaptions.NameOf(replacement);
        Problem.Text = "Looking for the links to it...";
        Follow();
        try
        {
            var plan = await ReplacePlan.MakeAsync(_target, replacement, planning.Token);
            if (_planning != planning)
            {
                return;
            }

            _plan = plan;
            Tree = TreeOf(plan);
            Tree.Ticked += Follow;
            Links.ItemsSource = new[] { Tree };
            Problem.Text = plan.Usages.Count == 0 ? $"Nothing links to {UsageCaptions.NameOf(_target)}." : string.Empty;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            if (_planning == planning)
            {
                Problem.Text = exception.Message;
            }
        }

        Follow();
    }

    // A holder of links a part, its links under it with what they get or why they can't, every link that can ticked
    private static LinkChoice TreeOf(ReplacePlan plan)
    {
        var root = new LinkChoice { Caption = $"Links to {UsageCaptions.NameOf(plan.Target)}" };
        foreach (var holder in plan.Usages.GroupBy(usage => usage.Holder))
        {
            var asset = LinkHolder.AssetOf(holder.Key);
            var (caption, detail) = UsageCaptions.HolderOf(holder.Key, asset);
            var branch = new LinkChoice { Caption = caption, Target = detail, Parent = root };
            branch.Children.AddRange(holder.Select(usage => new LinkChoice
            {
                Caption = UsageCaptions.Of(usage.Usage, asset),
                Target = usage.IsAllowed ? $"→ {Shown(usage.Written!)}" : UsageCaptions.DetailOf(usage.Usage),
                Usage = usage,
                Reason = usage.IsAllowed ? null : usage.Reason ?? usage.Skip.ToString(),
                Parent = branch,
            }));
            root.Children.Add(branch);
        }

        root.IsChecked = true;
        return root;
    }

    // A URI by its asset's name, a name as it is
    private static string Shown(string written) => written.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal) ? UsageCaptions.NameOf(new LabURI(written)) : written;

    private List<ReplaceUsage> Ticked() => Tree?.Descendants.Where(choice => choice is { Usage: not null, IsChecked: true }).Select(choice => choice.Usage!).ToList() ?? [];

    private void Follow()
    {
        if (_replace != null)
        {
            _replace.IsEnabled = _plan != null && Ticked().Count > 0;
        }
    }

    private void Answer()
    {
        if (_plan == null)
        {
            return;
        }

        Answered = new ReplaceEverywhereChoice(_plan, Ticked());
        Close();
    }

    private Button AddButton(string text, bool isDefault, bool isCancel, Action click) => ReplaceLinksDialogue.AddAnswer(Answers, text, isDefault, isCancel, click);

    protected override void OnClosed(EventArgs e)
    {
        _planning?.Cancel();
        base.OnClosed(e);
    }
}
