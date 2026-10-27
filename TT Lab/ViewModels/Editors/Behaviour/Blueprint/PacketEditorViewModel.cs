using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A card's control packet as settings and data to edit, made once the packet's line is expanded: the settings the compiler takes (the
/// packet's properties, which the definitions declare: an enum's choices, a bool's check box), what a packet made anew has for those it
/// doesn't write, and its data by the names the compiler takes, a number or <c>InstanceFloat[n]</c> each. Every change is one step through
/// the card's state's packet, the other states using it changing too (it says so)
/// </summary>
internal sealed partial class PacketEditorViewModel : ReactiveObject
{
    private static readonly IReadOnlyList<(string Name, string Default, string[]? Choices, bool IsBool)> PacketSettings = SettingsOfPackets();

    public PacketEditorViewModel(StateCardViewModel card, ControlPacketSyntax packet, string? sharedWith)
    {
        Card = card;
        Name = packet.Name;
        Settings = PacketSettings.Select(setting => new PacketSettingViewModel(this, setting.Name, setting.Default, setting.Choices, setting.IsBool)).ToList();
        Show(packet, sharedWith);
    }

    public StateCardViewModel Card { get; }

    public string Name { get; }

    public IReadOnlyList<PacketSettingViewModel> Settings { get; }

    public ObservableCollection<PacketDataViewModel> Data { get; } = [];

    private IReadOnlyList<string> _newDataNames = [];

    // The data the packet doesn't give yet
    public IReadOnlyList<string> NewDataNames
    {
        get => _newDataNames;
        private set
        {
            this.RaiseAndSetIfChanged(ref _newDataNames, value);
            this.RaisePropertyChanged(nameof(HasNewData));
        }
    }

    public bool HasNewData => _newDataNames.Count > 0;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _sharedWith;

    internal void Show(ControlPacketSyntax packet, string? sharedWith)
    {
        SharedWith = sharedWith;
        foreach (var setting in Settings)
        {
            setting.Show(packet.Settings.LastOrDefault(value => value.Name == setting.Name)?.ValueText ?? setting.Default);
        }

        var data = Data.ToDictionary(value => value.Name, StringComparer.Ordinal);
        var shown = new List<PacketDataViewModel>();
        foreach (var value in packet.Data)
        {
            if (!data.Remove(value.Name, out var entry))
            {
                entry = new PacketDataViewModel(this, value.Name);
            }

            entry.Show(value.ValueText);
            if (!shown.Contains(entry))
            {
                shown.Add(entry);
            }
        }

        if (!Data.SequenceEqual(shown))
        {
            Data.Clear();
            foreach (var entry in shown)
            {
                Data.Add(entry);
            }
        }

        NewDataNames = Enum.GetNames<TwinBehaviourControlPacket.ControlPacketData>().Where(name => packet.Data.All(value => value.Name != name)).ToList();
    }

    // A data value of the packet's, 0 to start with
    public void AddData(string name)
    {
        var integer = Enum.TryParse<TwinBehaviourControlPacket.ControlPacketData>(name, out var data) && TwinBehaviourControlPacket.IsIntegerPacket(data);
        Card.SetPacketValue(PacketBlock.Data, name, integer ? "0" : "0.0");
    }

    public void CopyForThisState() => Card.CopyPacket();

    private static IReadOnlyList<(string, string, string[]?, bool)> SettingsOfPackets()
    {
        var settings = new List<(string, string, string[]?, bool)>();
        foreach (var (name, value) in AgentLabFormat.PacketSettings(new TwinBehaviourControlPacket()))
        {
            var type = typeof(TwinBehaviourControlPacket).GetProperty(name)?.PropertyType;
            settings.Add((name, value, type is { IsEnum: true } ? Enum.GetNames(type) : null, type == typeof(bool)));
        }

        return settings;
    }
}

/// <summary>
/// A setting of a control packet: one of its enum's values, or true or false
/// </summary>
internal sealed class PacketSettingViewModel : ReactiveObject
{
    private string _value;

    public PacketSettingViewModel(PacketEditorViewModel editor, string name, string value, string[]? choices, bool isBool)
    {
        Editor = editor;
        Name = name;
        Default = value;
        _value = value;
        Choices = choices ?? [];
        IsBool = isBool;
    }

    public PacketEditorViewModel Editor { get; }

    public string Name { get; }

    // What a packet made anew has
    public string Default { get; }

    public IReadOnlyList<string> Choices { get; }

    public bool IsBool { get; }

    public bool IsChoice => !IsBool;

    public string Value
    {
        get => _value;
        set
        {
            // The packet's editor shows the value once the script has it (Show)
            if (!string.IsNullOrEmpty(value) && value != _value)
            {
                Editor.Card.SetPacketValue(PacketBlock.Settings, Name, value);
            }
        }
    }

    public bool BoolValue
    {
        get => _value == "true";
        set => Value = value ? "true" : "false";
    }

    internal void Show(string value)
    {
        if (_value == value)
        {
            return;
        }

        _value = value;
        this.RaisePropertyChanged(nameof(Value));
        this.RaisePropertyChanged(nameof(BoolValue));
    }
}

/// <summary>
/// A data value of a control packet as it's written: a number, or <c>InstanceFloat[n]</c> for the instance's float n
/// </summary>
internal sealed class PacketDataViewModel : ReactiveObject
{
    private string _value = string.Empty;

    public PacketDataViewModel(PacketEditorViewModel editor, string name)
    {
        Editor = editor;
        Name = name;
    }

    public PacketEditorViewModel Editor { get; }

    public string Name { get; }

    public string Value => _value;

    // What's typed, once it's committed: the view shows the value the packet has after it, what's refused goes back
    public void Commit(string? text)
    {
        text = text?.Trim();
        if (!string.IsNullOrEmpty(text) && text != _value)
        {
            Editor.Card.SetPacketValue(PacketBlock.Data, Name, text);
        }
    }

    public void Remove() => Editor.Card.SetPacketValue(PacketBlock.Data, Name, null);

    internal void Show(string value)
    {
        if (_value == value)
        {
            return;
        }

        _value = value;
        this.RaisePropertyChanged(nameof(Value));
    }
}
