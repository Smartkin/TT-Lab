using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// What an edit of a script (<see cref="BehaviourEdits"/>) changes: the text before and after, the edits that make one of the other,
/// what the change is called and the states it renamed
/// </summary>
public sealed class ScriptChange
{
    private static readonly IReadOnlyDictionary<string, string> NoRenames = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());

    internal ScriptChange(string oldText, AgentLabScript newScript, IReadOnlyList<TextEdit> edits, string description, IReadOnlyDictionary<string, string> renames)
    {
        OldText = oldText ?? throw new ArgumentNullException(nameof(oldText));
        NewScript = newScript ?? throw new ArgumentNullException(nameof(newScript));
        Edits = edits ?? Array.Empty<TextEdit>();
        Description = description ?? string.Empty;
        Renames = renames ?? NoRenames;
    }

    /// <summary>
    /// The script's text before the change
    /// </summary>
    public string OldText { get; }

    /// <summary>
    /// The script's text after the change
    /// </summary>
    public string NewText => NewScript.Text;

    /// <summary>
    /// The script after the change, read (a change never leaves a script that doesn't read) with the definitions the script was read with
    /// (<see cref="AgentLabScript.ActionDefinitionsFile"/>), so its references are bound like the script's
    /// </summary>
    public AgentLabScript NewScript { get; }

    /// <summary>
    /// The edits of <see cref="OldText"/> that make <see cref="NewText"/>, in the order of where they start, none taking characters
    /// another one takes (<see cref="TextEdit.Apply"/>); none when nothing changed. The text around them stays as it was
    /// </summary>
    public IReadOnlyList<TextEdit> Edits { get; }

    /// <summary>
    /// What the change does, for an undo step's name
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// The states renamed, their old names to their new ones; none for a change renaming nothing
    /// </summary>
    public IReadOnlyDictionary<string, string> Renames { get; }

    /// <summary>
    /// Whether the change leaves the text as it was
    /// </summary>
    public bool IsEmpty => Edits.Count == 0;

    /// <summary>
    /// The description and how many edits it takes, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Description}: {Edits.Count} edits";
    }
}
