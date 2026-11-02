using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Twinsanity.AgentLab.Syntax;

// The edits of what a blueprint has as nodes of their own: the starter and its assigners, control packets on their own, commands going from
// a body to another, and the text an element keeps while it's no part of the script
public static partial class BehaviourEdits
{
    /// <summary>
    /// The text of an element of the script (a command, a condition's call, an assigner) as it's kept outside of it: from its first character
    /// to its last, the lines after the first as far past the first line's indent as they are in the script, ends of lines \n. What
    /// <see cref="InsertCommands"/> and <see cref="InsertAssigner"/> put back at any indent
    /// </summary>
    public static string ElementText(AgentLabScript script, TextSpan span)
    {
        if (script == null)
        {
            throw new ArgumentNullException(nameof(script));
        }

        var text = script.Text;
        var lineStart = span.Start == 0 ? 0 : text.LastIndexOf('\n', span.Start - 1) + 1;
        var indentEnd = lineStart;
        while (indentEnd < span.Start && Lines.IsIndent(text[indentEnd]))
        {
            indentEnd++;
        }

        var indent = text[lineStart..indentEnd];
        var lines = text.Substring(span.Start, span.Length).Split('\n');
        var result = new StringBuilder(lines[0].TrimEnd('\r'));
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            result.Append('\n').Append(line.StartsWith(indent, StringComparison.Ordinal) ? line[indent.Length..] : line.TrimStart());
        }

        return result.ToString();
    }

    /// <summary>
    /// The text of an element of the script with its lines as it's kept outside of it, like <see cref="ElementText"/>: the comment lines
    /// right above it and its trailing comment with it, what moving it takes along (<see cref="InsertCommands"/> and
    /// <see cref="InsertAssigner"/> put them back). An element sharing a line with another is its own text
    /// </summary>
    public static string ElementLines(AgentLabScript script, TextSpan span)
    {
        if (script == null)
        {
            throw new ArgumentNullException(nameof(script));
        }

        var lines = new Lines(script);
        var item = ItemOf(lines, span);
        if (!item.IsLineBased)
        {
            return ElementText(script, span);
        }

        var indent = lines.Indent(lines.Of(span.Start));
        var result = new StringBuilder();
        foreach (var line in lines.TextOf(item.First, item.Last).Replace("\r\n", "\n").TrimEnd('\n').Split('\n'))
        {
            if (result.Length > 0)
            {
                result.Append('\n');
            }

            result.Append(line.StartsWith(indent, StringComparison.Ordinal) ? line[indent.Length..] : line.TrimStart());
        }

        return result.ToString().TrimEnd();
    }

    /// <summary>
    /// Moves a command with its lines to another body (of the same state or another), before the target body's command of the index (after
    /// its last for the number of commands); within its body it's <see cref="MoveCommand(AgentLabScript, string, int, int, int)"/>
    /// </summary>
    public static ScriptChange MoveCommand(AgentLabScript script, string state, int body, int index, string toState, int toBody, int toIndex)
    {
        if (state == toState && body == toBody)
        {
            var target = new Editing(script).Body(state, body);
            return MoveCommand(script, state, body, index, Math.Min(toIndex > index ? toIndex - 1 : toIndex, target.Commands.Count - 1));
        }

        var editing = new Editing(script);
        var source = editing.Body(state, body);
        var command = CommandAt(source, state, index);
        var destination = editing.Body(toState, toBody);
        if (toIndex < 0 || toIndex > destination.Commands.Count)
        {
            throw new AgentLabEditException($"Body {toBody} of {toState} has {destination.Commands.Count} commands, none go in at {toIndex}");
        }

        var lines = editing.Lines;
        var statements = StatementsOf(source);
        var item = ItemOf(lines, command.Span);
        // Its comment lines above it go with it
        var text = item.IsLineBased ? lines.TextOf(item.First, item.Last) : command.Text;
        var removal = editing.NewEdits();
        Remove(removal, lines, ItemsOf(lines, statements.Select(statement => statement.Span)), statements.FindIndex(statement => statement.Command == index));
        editing.Apply(removal);
        var inserted = InsertCommands(editing.Script, toState, toBody, toIndex, text);
        var change = editing.Finish(string.Empty).Then(inserted);
        return change.WithDescription($"Moved command {index} of body {body} of {state} to body {toBody} of {toState}");
    }

    /// <summary>
    /// Gives the behaviour a starter of one assigner, the object itself (<see cref="AgentLabFormat.NewStarter"/>), as its first member
    /// </summary>
    /// <exception cref="AgentLabEditException">The behaviour has a starter</exception>
    public static ScriptChange AddStarter(AgentLabScript script)
    {
        var editing = new Editing(script);
        if (editing.Behaviour.Starter != null)
        {
            throw new AgentLabEditException("The behaviour has a starter already");
        }

        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour));
        var edits = editing.NewEdits();
        InsertMember(edits, editing.Lines, editing.Behaviour, _ => true, AgentLabFormat.NewStarter());
        editing.Apply(edits);
        return editing.Finish("Made the behaviour start on its own");
    }

    /// <summary>
    /// Takes the behaviour's starter out with its assigners
    /// </summary>
    /// <exception cref="AgentLabEditException">The behaviour has no starter</exception>
    public static ScriptChange RemoveStarter(AgentLabScript script)
    {
        var editing = new Editing(script);
        var starter = editing.Behaviour.Starter ?? throw new AgentLabEditException("The behaviour has no starter");
        var members = BehaviourBlock(editing.Behaviour).Members;
        var lines = editing.Lines;
        var edits = editing.NewEdits();
        Remove(edits, lines, ItemsOf(lines, members), members.ToList().IndexOf(starter.Span));
        editing.Apply(edits);
        return editing.Finish("Made the behaviour start only when it's run");
    }

    /// <summary>
    /// Puts an assigner into the starter before its assigner of the index (after its last for the number of assigners): the one given as
    /// it's written (<c>assigner = { ... }</c>, kept as <see cref="ElementText"/> keeps it) or a new one, the object itself
    /// </summary>
    /// <exception cref="AgentLabEditException">The behaviour has no starter, or the text isn't an assigner</exception>
    public static ScriptChange InsertAssigner(AgentLabScript script, int index, string assigner = null)
    {
        var editing = new Editing(script);
        var starter = editing.Behaviour.Starter ?? throw new AgentLabEditException("The behaviour has no starter");
        if (index < 0 || index > starter.Assigners.Count)
        {
            throw new AgentLabEditException($"The starter has {starter.Assigners.Count} assigners, none go in at {index}");
        }

        var written = assigner == null ? AgentLabFormat.Text(AgentLabFormat.NewAssigner(), string.Empty, script.IndentUnit, "\n") : CheckAssigner(assigner);
        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => StarterBlock(e.Behaviour.Starter));
        starter = editing.Behaviour.Starter;
        var lines = editing.Lines;
        var items = ItemsOf(lines, starter.Assigners.Select(element => element.Span));
        var edits = editing.NewEdits();
        Insert(edits, lines, items, index, Reindented(written, IndentFor(lines, items, index, starter.OpenBrace), lines), NoSeparators, lines.Of(starter.CloseBrace.Start));
        editing.Apply(edits);
        return editing.Finish($"Added an assigner to the starter at {index}");
    }

    /// <summary>
    /// Takes the starter's assigner of the index out
    /// </summary>
    /// <exception cref="AgentLabEditException">It's the starter's only assigner: the game reads every starter's first, a starter without
    /// one is taken out (<see cref="RemoveStarter"/>)</exception>
    public static ScriptChange RemoveAssigner(AgentLabScript script, int index)
    {
        var editing = new Editing(script);
        AssignerAt(editing.Behaviour, index);
        if (editing.Behaviour.Starter.Assigners.Count == 1)
        {
            throw new AgentLabEditException("The starter's only assigner stays: the game reads every starter's first, take the starter out instead");
        }

        var lines = editing.Lines;
        var edits = editing.NewEdits();
        Remove(edits, lines, ItemsOf(lines, editing.Behaviour.Starter.Assigners.Select(element => element.Span)), index);
        editing.Apply(edits);
        return editing.Finish($"Removed assigner {index} of the starter");
    }

    /// <summary>
    /// Moves the starter's assigner with its lines to the place it's to have among the assigners
    /// </summary>
    public static ScriptChange MoveAssigner(AgentLabScript script, int index, int to)
    {
        var editing = new Editing(script);
        AssignerAt(editing.Behaviour, index);
        AssignerAt(editing.Behaviour, to);
        var description = $"Moved assigner {index} of the starter to {to}";
        if (index == to)
        {
            return editing.Finish(description);
        }

        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => StarterBlock(e.Behaviour.Starter));
        Move(editing, e => e.Behaviour.Starter.Assigners.Select(element => element.Span).ToList(), index, to, e => e.Behaviour.Starter.CloseBrace);
        return editing.Finish(description);
    }

    /// <summary>
    /// Declares a control packet no state uses yet (<see cref="AgentLabFormat.NewControlPacket"/>) before the behaviour's first packet or state,
    /// <see cref="NewControlPacketName(AgentLabScript)"/> when no name is given
    /// </summary>
    /// <exception cref="AgentLabEditException">The name can't be a packet's</exception>
    public static ScriptChange AddPacket(AgentLabScript script, string name = null)
    {
        var editing = new Editing(script);
        name ??= NewControlPacketName(script);
        CheckPacketName(editing.Script, name);
        return AddPacketMember(editing, AgentLabFormat.NewControlPacket(name), $"Added control packet {name}");
    }

    /// <summary>
    /// Declares a copy of the control packet no state uses yet under a new name (<see cref="NewControlPacketName(AgentLabScript)"/> when none
    /// is given), before the behaviour's first packet or state
    /// </summary>
    /// <exception cref="AgentLabEditException">The packet isn't declared once, or the name can't be a packet's</exception>
    public static ScriptChange CopyPacket(AgentLabScript script, string packet, string name = null)
    {
        var editing = new Editing(script);
        var original = PacketNamed(editing.Behaviour, packet);
        name ??= NewControlPacketName(script);
        CheckPacketName(editing.Script, name);
        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => PacketContainer(e.Lines, PacketNamed(e.Behaviour, packet)));
        original = PacketNamed(editing.Behaviour, packet);
        var lines = editing.Lines;
        var copy = CopyOfPacket(lines, original, name, string.Empty).Replace("\r\n", "\n");
        var block = copy.TrimEnd('\n').Split('\n').Select(line => new FormattedLine(0, line)).ToList();
        return AddPacketMember(editing, block, $"Copied control packet {packet} as {name}");
    }

    /// <summary>
    /// Renames the control packet where it's declared and wherever a state's <c>[ControlPacket]</c> names it
    /// </summary>
    /// <exception cref="AgentLabEditException">The packet isn't declared once, or the new name can't be a packet's</exception>
    public static ScriptChange RenamePacket(AgentLabScript script, string packet, string newName)
    {
        var editing = new Editing(script);
        var declaration = PacketNamed(editing.Behaviour, packet);
        var description = $"Renamed control packet {packet} to {newName}";
        if (newName == packet)
        {
            return editing.Finish(description);
        }

        CheckPacketName(editing.Script, newName, packet);
        var edits = editing.NewEdits();
        edits.Replace(declaration.NameSpan, newName);
        foreach (var attribute in PacketAttributes(editing.Behaviour, packet))
        {
            edits.Replace(attribute.ValueSpan.Value, newName);
        }

        editing.Apply(edits);
        return editing.Finish(description);
    }

    /// <summary>
    /// Takes the control packet out: its declaration and every state's <c>[ControlPacket]</c> naming it
    /// </summary>
    /// <exception cref="AgentLabEditException">The packet isn't declared once</exception>
    public static ScriptChange RemovePacket(AgentLabScript script, string packet)
    {
        var editing = new Editing(script);
        PacketNamed(editing.Behaviour, packet);
        var attributes = editing.NewEdits();
        foreach (var attribute in PacketAttributes(editing.Behaviour, packet))
        {
            RemoveAttribute(attributes, editing.Lines, attribute);
        }

        editing.Apply(attributes);
        var members = BehaviourBlock(editing.Behaviour).Members;
        var lines = editing.Lines;
        var edits = editing.NewEdits();
        Remove(edits, lines, ItemsOf(lines, members), members.ToList().IndexOf(PacketNamed(editing.Behaviour, packet).Span));
        editing.Apply(edits);
        return editing.Finish($"Removed control packet {packet}");
    }

    /// <summary>
    /// Makes the state use the control packet: its <c>[ControlPacket]</c>'s packet replaced or the attribute put in where the decompiler writes
    /// it; null takes its attributes off, the packet staying declared
    /// </summary>
    /// <exception cref="AgentLabEditException">The packet isn't declared once</exception>
    public static ScriptChange SetStatePacket(AgentLabScript script, string state, string packet)
    {
        var editing = new Editing(script);
        var owner = editing.State(state);
        if (packet != null)
        {
            PacketNamed(editing.Behaviour, packet);
        }

        var present = owner.Attributes.Where(attribute => attribute.Kind == AttributeKind.ControlPacket).ToList();
        var edits = editing.NewEdits();
        if (packet == null)
        {
            foreach (var attribute in present)
            {
                RemoveAttribute(edits, editing.Lines, attribute);
            }
        }
        else if (present.Count > 0)
        {
            edits.Replace(present[^1].ValueSpan.Value, packet);
        }
        else
        {
            InsertStateAttribute(edits, editing.Lines, owner, AttributeKind.ControlPacket, AgentLabFormat.ControlPacketAttribute(packet));
        }

        editing.Apply(edits);
        return editing.Finish(packet == null ? $"Took the control packet off {state}" : $"Made {state} use control packet {packet}");
    }

    private static ScriptChange AddPacketMember(Editing editing, IReadOnlyList<FormattedLine> packet, string description)
    {
        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour));
        var behaviour = editing.Behaviour;
        var firstOfThem = new HashSet<TextSpan>(behaviour.ControlPackets.Select(element => element.Span).Concat(behaviour.States.Select(element => element.Span)));
        var edits = editing.NewEdits();
        InsertMember(edits, editing.Lines, behaviour, member => firstOfThem.Contains(member), packet);
        editing.Apply(edits);
        return editing.Finish(description);
    }

    private static IEnumerable<AttributeSyntax> PacketAttributes(BehaviourSyntax behaviour, string packet)
    {
        return behaviour.States.SelectMany(state => state.Attributes).Where(attribute => attribute.Kind == AttributeKind.ControlPacket && attribute.Value == packet);
    }

    // An assigner's text as it's kept, checked to be one assigner
    private static string CheckAssigner(string assigner)
    {
        var script = AgentLabScript.Parse($"behaviour B {{\nstarter {{\n{assigner}\n}}\n}}\n");
        if (script.Error != null || script.Behaviour?.Starter?.Assigners.Count != 1)
        {
            throw new AgentLabEditException($"{assigner} isn't an assigner{(script.Error == null ? string.Empty : $", {script.Error}")}");
        }

        return assigner;
    }

    // A text kept as ElementText keeps it at an indent: its first line there, the others as far past it as they were past the first, each
    // with the script's end of line
    private static string Reindented(string text, string indent, Lines lines)
    {
        var result = new StringBuilder();
        foreach (var line in text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n'))
        {
            if (line.Trim().Length > 0)
            {
                result.Append(indent).Append(line);
            }

            result.Append(lines.NewLine);
        }

        return result.ToString();
    }
}
