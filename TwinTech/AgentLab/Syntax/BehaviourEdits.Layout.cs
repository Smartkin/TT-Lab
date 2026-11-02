using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Twinsanity.AgentLab.Syntax;

// How the edits lay their text out: an element is its own lines with the comment lines right above it and its trailing comment, a
// state also its own packet declared right above it; new elements get the blank lines their neighbours have between them, a list in a
// block that shares its lines with other things is first spread onto lines of its own
public static partial class BehaviourEdits
{
    // The decompiler's: a state has a blank line of its own on either side (its packet before the one before it), so two between states
    // and one before the first and after the last; bodies, statements, a packet's blocks and its values have none between them
    private static readonly Separators StateSeparators = new(2, 1, 1);
    private static readonly Separators NoSeparators = new(0, 0, 0);
    // A block among the behaviour's members has a blank line of its own on either side
    private static readonly Separators MemberSeparators = new(1, 1, 1);

    // How many blank lines a list's elements have between them where no neighbour says: between two, before the first and after the last
    private readonly struct Separators
    {
        public Separators(int between, int leading, int trailing)
        {
            Between = between;
            Leading = leading;
            Trailing = trailing;
        }

        public int Between { get; }
        public int Leading { get; }
        public int Trailing { get; }
    }

    // The text's lines: which hold a token, which only a comment and which nothing. The lexer reads every character as whitespace, a
    // comment's (the script's comments) or a token's, so a line holds a token where it has anything else; a line inside a string that
    // has only whitespace passes for blank, which no layout reaches (the lines of the string's quotes are between it and any element)
    private sealed class Lines
    {
        private readonly int[] _starts;
        private readonly bool[] _code;
        private readonly bool[] _comment;
        private readonly int[] _commentStarts;
        // Read only for the keywords, the end of the script last
        private IReadOnlyList<AgentLabToken> _tokens;

        public Lines(AgentLabScript script)
        {
            Text = script.Text;
            NewLine = script.NewLine;
            IndentUnit = script.IndentUnit;
            _starts = AgentLabScript.LineStarts(Text);
            _code = new bool[_starts.Length];
            _comment = new bool[_starts.Length];
            var comments = script.Comments;
            _commentStarts = new int[comments.Count];
            var next = 0;
            var line = 0;
            for (var i = 0; i < Text.Length; i++)
            {
                if (next < comments.Count && comments[next].Span.Start == i)
                {
                    _commentStarts[next] = i;
                    _comment[line] = true;
                    i = comments[next++].Span.End - 1;
                }
                else if (Text[i] == '\n')
                {
                    line++;
                }
                else if (!char.IsWhiteSpace(Text[i]))
                {
                    _code[line] = true;
                }
            }
        }

        public string Text { get; }
        public string NewLine { get; }
        public string IndentUnit { get; }

        public int Of(int offset)
        {
            var index = Array.BinarySearch(_starts, offset);
            return index >= 0 ? index : ~index - 1;
        }

        public int Start(int line) => _starts[line];

        // Where the line after it starts, past its end of line
        public int Next(int line) => line + 1 < _starts.Length ? _starts[line + 1] : Text.Length;

        // The line after the text's last end of line is no line
        public bool IsBlank(int line) => line >= 0 && line < _starts.Length && !_code[line] && !_comment[line] && _starts[line] < Text.Length;

        public bool IsComment(int line) => line >= 0 && line < _starts.Length && !_code[line] && _comment[line];

        public string Indent(int line)
        {
            var start = _starts[line];
            var end = start;
            while (end < Text.Length && IsIndent(Text[end]))
            {
                end++;
            }

            return Text.Substring(start, end - start);
        }

        // Only whitespace is before the token starting there on its line (a comment runs to its line's end, none is before a token)
        public bool StartsLine(int offset)
        {
            for (var i = _starts[Of(offset)]; i < offset; i++)
            {
                if (!IsSpace(Text[i]))
                {
                    return false;
                }
            }

            return true;
        }

        // Only whitespace and a comment are after the token ending there on its line
        public bool EndsLine(int end)
        {
            var i = end;
            while (i < Text.Length && IsSpace(Text[i]))
            {
                i++;
            }

            return i == Text.Length || Text[i] == '\n' || Array.BinarySearch(_commentStarts, i) >= 0;
        }

        // Where the token before the one starting there starts when it's the keyword, whatever comments are between them; -1 otherwise
        public int KeywordBefore(int offset, AgentLabToken.TokenType keyword)
        {
            _tokens ??= AgentLabLexer.Tokenize(Text).Tokens;
            var index = TokenFrom(offset);
            return index > 0 && _tokens[index - 1].Type == keyword ? _tokens[index - 1].Start : -1;
        }

        // The first token starting there or after it
        private int TokenFrom(int offset)
        {
            var low = 0;
            var high = _tokens.Count - 1;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                if (_tokens[middle].Start < offset)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            return low;
        }

        public int BlankAbove(int line)
        {
            var count = 0;
            while (IsBlank(line - count - 1))
            {
                count++;
            }

            return count;
        }

        public int BlankBelow(int line)
        {
            var count = 0;
            while (IsBlank(line + count + 1))
            {
                count++;
            }

            return count;
        }

        // The text of the lines, their ends of line included
        public string TextOf(int first, int last) => last < first ? string.Empty : Text.Substring(_starts[first], Next(last) - _starts[first]);

        public string Blank(int count)
        {
            var text = new StringBuilder();
            for (var i = 0; i < count; i++)
            {
                text.Append(NewLine);
            }

            return text.ToString();
        }

        // Up to the count of the blank lines from first to last as they are, as many new ones as they're short of
        public string Kept(int first, int last, int count)
        {
            var kept = Math.Min(count, Math.Max(0, last - first + 1));
            return TextOf(first, first + kept - 1) + Blank(count - kept);
        }

        // Whitespace on a line, a \r on its own included like the lexer takes it
        public static bool IsSpace(char character) => character != '\n' && char.IsWhiteSpace(character);

        public static bool IsIndent(char character) => character is not ('\n' or '\r') && char.IsWhiteSpace(character);
    }

    // An element of a list: where it is, and when it starts and ends its lines the lines it takes (the comment lines right above it and
    // its trailing comment included) and what's attached above it (a state's own packet, the blank lines between them)
    private sealed class Item
    {
        public Item(TextSpan span)
        {
            Span = span;
        }

        public TextSpan Span { get; }
        public bool IsLineBased { get; set; }
        public int First { get; set; }
        public int Last { get; set; }
        public int Top { get; set; }
        public int Mid { get; set; }
    }

    private static Item ItemOf(Lines lines, TextSpan span)
    {
        var item = new Item(span);
        if (span.Length == 0 || !lines.StartsLine(span.Start) || !lines.EndsLine(span.End))
        {
            return item;
        }

        var first = lines.Of(span.Start);
        while (lines.IsComment(first - 1))
        {
            first--;
        }

        item.IsLineBased = true;
        item.First = first;
        item.Top = first;
        item.Last = lines.Of(span.End - 1);
        return item;
    }

    private static List<Item> ItemsOf(Lines lines, IEnumerable<TextSpan> spans) => spans.Select(span => ItemOf(lines, span)).ToList();

    // The states, each with its control packet when the packet is its alone and declared right above it with only blank lines between,
    // the decompiler's layout
    private static List<Item> StateItems(Lines lines, BehaviourSyntax behaviour)
    {
        var items = new List<Item>(behaviour.States.Count);
        foreach (var state in behaviour.States)
        {
            var item = ItemOf(lines, state.Span);
            if (item.IsLineBased && state.ControlPacket?.Value is { } name && behaviour.FindPacket(name) is { UsedBy.Count: 1 } packet && packet.Span.End <= state.Span.Start)
            {
                var own = ItemOf(lines, packet.Span);
                if (own.IsLineBased && own.Last < item.First && AllBlank(lines, own.Last + 1, item.First - 1))
                {
                    item.Top = own.First;
                    item.Mid = item.First - own.Last - 1;
                }
            }

            items.Add(item);
        }

        return items;
    }

    private static bool AllBlank(Lines lines, int first, int last)
    {
        for (var line = first; line <= last; line++)
        {
            if (!lines.IsBlank(line))
            {
                return false;
            }
        }

        return true;
    }

    // The blank lines from one element to the next's own lines, what's attached above it counted in
    private static int Gap(Lines lines, Item next) => lines.BlankAbove(next.Top) + next.Mid;

    // Takes the element out of its list with the lines it takes, leaving the blank lines its neighbours had between them: the longer of
    // its two runs between two elements, the run before the first and after the last, none for the only one (the decompiler's layout
    // comes back). One that doesn't take lines of its own goes with the whitespace after it on its line, or before it at its line's end
    private static void Remove(EditList edits, Lines lines, IReadOnlyList<Item> items, int index)
    {
        var item = items[index];
        if (!item.IsLineBased)
        {
            RemoveInline(edits, lines, item.Span);
            return;
        }

        var above = lines.BlankAbove(item.Top);
        var below = lines.BlankBelow(item.Last);
        var next = index + 1 < items.Count ? items[index + 1] : null;
        var nextMid = next?.Mid ?? 0;
        var before = above + item.Mid;
        var after = below + nextMid;
        var hasPrevious = index > 0;
        var gap = hasPrevious && next != null ? Math.Max(before, after) : next != null ? before : hasPrevious ? after : 0;
        var top = item.Top - above;
        var bottom = item.Last + below;
        // The blank lines between the next element's packet and itself stay where they are
        var kept = Math.Max(0, gap - nextMid);
        var fromAbove = Math.Min(kept, above);
        edits.Replace(lines.Start(top), lines.Next(bottom), lines.Kept(top, item.Top - 1, fromAbove) + lines.Kept(item.Last + 1, bottom, kept - fromAbove));
    }

    private static void RemoveInline(EditList edits, Lines lines, TextSpan span)
    {
        var text = lines.Text;
        var after = span.End;
        while (after < text.Length && Lines.IsSpace(text[after]))
        {
            after++;
        }

        if (!lines.EndsLine(span.End))
        {
            edits.Replace(span.Start, after, string.Empty);
            return;
        }

        var before = span.Start;
        while (before > 0 && Lines.IsSpace(text[before - 1]))
        {
            before--;
        }

        edits.Replace(before, span.End, string.Empty);
    }

    // Puts the element's text (whole lines, indented, each with its end of line) into the list at the index, with the blank lines its
    // neighbours have between them: between two the run they had, after the last the run between the last two, before the first the
    // one between the first two; the separators where there are no neighbours. Into an empty list before the line given
    private static void Insert(EditList edits, Lines lines, IReadOnlyList<Item> items, int index, string text, Separators separators, int emptyListLine)
    {
        if (items.Count == 0)
        {
            var run = lines.BlankAbove(emptyListLine);
            var top = emptyListLine - run;
            edits.Replace(lines.Start(top), lines.Start(emptyListLine), lines.Blank(separators.Leading) + text + lines.Kept(top, emptyListLine - 1, Math.Max(run, separators.Trailing)));
            return;
        }

        if (index == items.Count)
        {
            var last = items[^1];
            var below = lines.BlankBelow(last.Last);
            var gap = items.Count >= 2 ? Gap(lines, last) : separators.Between;
            edits.Replace(lines.Next(last.Last), lines.Next(last.Last + below), lines.Blank(gap) + text + lines.Kept(last.Last + 1, last.Last + below, below));
            return;
        }

        var next = items[index];
        var above = lines.BlankAbove(next.Top);
        var before = above + next.Mid;
        var after = index > 0 ? before : index + 1 < items.Count ? Gap(lines, items[index + 1]) : separators.Between;
        var first = next.Top - above;
        edits.Replace(lines.Start(first), lines.Start(next.Top), lines.Kept(first, next.Top - 1, before) + text + lines.Blank(Math.Max(0, after - next.Mid)));
    }

    // Lines put above an element as an element of their own: of the blank lines above it one goes between them, the rest stays above,
    // the decompiler's layout of a state's control packet. A comment of nothing's above them keeps its blank line, or the lines would
    // take it for theirs
    private static void InsertAbove(EditList edits, Lines lines, Item item, string text)
    {
        var run = lines.BlankAbove(item.First);
        var top = item.First - run;
        var between = run == 1 && lines.IsComment(top - 1) ? 0 : Math.Min(1, run);
        edits.Replace(lines.Start(top), lines.Start(item.First), lines.Kept(top, item.First - 1, run - between) + text + lines.Blank(between));
    }

    // A block put among the behaviour's members before the first the test takes, the blank lines before that member staying before it and
    // one between them; after the last member without one, into an empty behaviour with the decompiler's blank lines. The behaviour takes
    // lines of its own
    private static void InsertMember(EditList edits, Lines lines, BehaviourSyntax behaviour, Func<TextSpan, bool> isBefore, IReadOnlyList<FormattedLine> block)
    {
        var members = BehaviourBlock(behaviour).Members;
        var items = ItemsOf(lines, members);
        var index = members.ToList().FindIndex(member => isBefore(member));
        var text = AgentLabFormat.Text(block, IndentFor(lines, items, index < 0 ? items.Count : index, behaviour.OpenBrace), lines.IndentUnit, lines.NewLine);
        if (index < 0 || items.Count == 0)
        {
            Insert(edits, lines, items, items.Count, text, MemberSeparators, lines.Of(behaviour.CloseBrace.Start));
            return;
        }

        var next = items[index];
        var run = lines.BlankAbove(next.Top);
        var top = next.Top - run;
        edits.Replace(lines.Start(top), lines.Start(next.Top), lines.Kept(top, next.Top - 1, Math.Max(run, 1)) + text + lines.Blank(1));
    }

    // The indent of a new element: its neighbour's before it, else after it, else a unit past the block's
    private static string IndentFor(Lines lines, IReadOnlyList<Item> items, int index, TextSpan openBrace)
    {
        if (items.Count == 0)
        {
            return lines.Indent(lines.Of(openBrace.Start)) + lines.IndentUnit;
        }

        var sibling = index > 0 ? items[index - 1] : items[0];
        return lines.Indent(lines.Of(sibling.Span.Start));
    }

    // An attribute put before what's at the place: on a line of its own when that starts its line, else before it on its line
    private static void InsertAttribute(EditList edits, Lines lines, int before, string attribute)
    {
        if (lines.StartsLine(before))
        {
            var line = lines.Of(before);
            edits.Insert(lines.Start(line), lines.Indent(line) + attribute + lines.NewLine);
            return;
        }

        edits.Insert(before, attribute + " ");
    }

    // An attribute on its own line goes with its line, its trailing comment too; the comments above it stay with what it's part of
    private static void RemoveAttribute(EditList edits, Lines lines, AttributeSyntax attribute)
    {
        if (lines.StartsLine(attribute.Span.Start) && lines.EndsLine(attribute.Span.End))
        {
            edits.Replace(lines.Start(lines.Of(attribute.Span.Start)), lines.Next(lines.Of(attribute.Span.End - 1)), string.Empty);
            return;
        }

        RemoveInline(edits, lines, attribute.Span);
    }

    // What's between a block's braces, in its order
    private sealed class Container
    {
        public Container(TextSpan openBrace, TextSpan closeBrace, IReadOnlyList<TextSpan> members)
        {
            OpenBrace = openBrace;
            CloseBrace = closeBrace;
            Members = members;
        }

        public TextSpan OpenBrace { get; }
        public TextSpan CloseBrace { get; }
        public IReadOnlyList<TextSpan> Members { get; }

        // Its brace ends its line, its closing brace starts one, and every member takes lines of its own
        public bool IsLineBased(Lines lines)
        {
            return lines.EndsLine(OpenBrace.End) && lines.StartsLine(CloseBrace.Start) && Members.All(member => lines.StartsLine(member.Start) && lines.EndsLine(member.End));
        }

        // Spreads the block onto lines: what shares a line with its brace, another member or its closing brace goes onto a line of its own
        // at a member's indent (a sibling's on a line of its own, else a unit past the block's), the closing brace at the block's
        public void Expand(EditList edits, Lines lines)
        {
            var outer = lines.Indent(lines.Of(OpenBrace.Start));
            var inner = outer + lines.IndentUnit;
            foreach (var member in Members)
            {
                if (lines.StartsLine(member.Start))
                {
                    inner = lines.Indent(lines.Of(member.Start));
                    break;
                }
            }

            if (Members.Count == 0)
            {
                if (!lines.StartsLine(CloseBrace.Start))
                {
                    edits.Replace(OpenBrace.End, CloseBrace.Start, lines.NewLine + outer);
                }

                return;
            }

            if (!lines.EndsLine(OpenBrace.End))
            {
                edits.Replace(OpenBrace.End, Members[0].Start, lines.NewLine + inner);
            }

            for (var i = 1; i < Members.Count; i++)
            {
                if (!lines.EndsLine(Members[i - 1].End))
                {
                    edits.Replace(Members[i - 1].End, Members[i].Start, lines.NewLine + inner);
                }
            }

            if (!lines.StartsLine(CloseBrace.Start))
            {
                edits.Replace(Members[^1].End, CloseBrace.Start, lines.NewLine + outer);
            }
        }
    }

    private static Container BehaviourBlock(BehaviourSyntax behaviour)
    {
        var members = new List<TextSpan>();
        if (behaviour.Starter is { } starter)
        {
            members.Add(starter.Span);
        }

        members.AddRange(behaviour.Consts.Select(constant => constant.Span));
        members.AddRange(behaviour.ControlPackets.Select(packet => packet.Span));
        members.AddRange(behaviour.States.Select(state => state.Span));
        members.Sort((a, b) => a.Start.CompareTo(b.Start));
        return new Container(behaviour.OpenBrace, behaviour.CloseBrace, members);
    }

    private static Container StateBlock(StateSyntax state) => new(state.OpenBrace, state.CloseBrace, state.Bodies.Select(body => body.Span).ToList());

    private static Container StarterBlock(StarterSyntax starter) => new(starter.OpenBrace, starter.CloseBrace, starter.Assigners.Select(assigner => assigner.Span).ToList());

    private static Container AssignerBlock(AssignerSyntax assigner) => new(assigner.OpenBrace, assigner.CloseBrace, assigner.Fields.Select(field => field.Span).ToList());

    private static Container BodyBlock(BodySyntax body) => new(body.OpenBrace, body.CloseBrace, StatementsOf(body).Select(statement => statement.Span).ToList());

    private static Container PacketContainer(Lines lines, ControlPacketSyntax packet) => new(packet.OpenBrace, packet.CloseBrace, BlocksOf(lines, packet));

    private static Container ValuesContainer(ControlPacketSyntax packet, PacketBlock block)
    {
        var braces = (block == PacketBlock.Settings ? packet.SettingsBraces : packet.DataBraces).Value;
        var values = block == PacketBlock.Settings ? packet.Settings : packet.Data;
        return new Container(new TextSpan(braces.Start, 1), new TextSpan(braces.End - 1, 1), values.Select(value => value.Span).ToList());
    }

    // A packet's blocks, from their keyword to their closing brace
    private static List<TextSpan> BlocksOf(Lines lines, ControlPacketSyntax packet)
    {
        var blocks = new List<TextSpan>(2);
        if (packet.SettingsBraces is { } settings)
        {
            blocks.Add(BlockSpan(lines, settings, AgentLabToken.TokenType.Settings));
        }

        if (packet.DataBraces is { } data)
        {
            blocks.Add(BlockSpan(lines, data, AgentLabToken.TokenType.Data));
        }

        return blocks;
    }

    private static TextSpan BlockSpan(Lines lines, TextSpan braces, AgentLabToken.TokenType keyword)
    {
        var start = lines.KeywordBefore(braces.Start, keyword);
        return start < 0 ? braces : TextSpan.FromBounds(start, braces.End);
    }

    private enum StatementKind
    {
        Threshold,
        Window,
        Weight,
        Restart,
        Command,
        Execute
    }

    // A body's statements in their order: its values written as statements (an if's threshold is in its head), its commands, its execute
    private static List<(StatementKind Kind, TextSpan Span, int Command)> StatementsOf(BodySyntax body)
    {
        var statements = new List<(StatementKind Kind, TextSpan Span, int Command)>();
        AddValue(StatementKind.Threshold, body.Threshold);
        AddValue(StatementKind.Window, body.Window);
        AddValue(StatementKind.Weight, body.Weight);
        AddValue(StatementKind.Restart, body.Restart);
        for (var i = 0; i < body.Commands.Count; i++)
        {
            statements.Add((StatementKind.Command, body.Commands[i].Span, i));
        }

        if (body.Execute != null)
        {
            statements.Add((StatementKind.Execute, body.Execute.Span, -1));
        }

        statements.Sort((a, b) => a.Span.Start.CompareTo(b.Span.Start));
        return statements;

        void AddValue(StatementKind kind, ValueSyntax value)
        {
            if (value?.StatementSpan is { } statement)
            {
                statements.Add((kind, statement, -1));
            }
        }
    }

    private static void RemoveStatement(EditList edits, Lines lines, BodySyntax body, TextSpan statement)
    {
        var statements = StatementsOf(body);
        Remove(edits, lines, ItemsOf(lines, statements.Select(s => s.Span)), statements.FindIndex(s => s.Span == statement));
    }

    // A value, a command or the execute put into the body where the decompiler writes it: values in its order (threshold, window, weight,
    // restart) before the commands, an execute last. The body takes lines of its own
    private static void InsertStatement(EditList edits, Lines lines, BodySyntax body, StatementKind kind, string statement)
    {
        var statements = StatementsOf(body);
        int index;
        if (kind == StatementKind.Execute)
        {
            index = statements.Count;
        }
        else
        {
            index = statements.FindIndex(s => s.Kind < StatementKind.Command && s.Kind > kind);
            if (index < 0)
            {
                index = statements.FindLastIndex(s => s.Kind < StatementKind.Command) + 1;
            }
        }

        var items = ItemsOf(lines, statements.Select(s => s.Span));
        Insert(edits, lines, items, index, IndentFor(lines, items, index, body.OpenBrace) + statement + lines.NewLine, NoSeparators, lines.Of(body.CloseBrace.Start));
    }

    // Edits made of one script's text, put in order for TextEdit.Apply: what's at one place goes in the order it was given
    private sealed class EditList
    {
        private readonly string _text;
        private readonly List<TextEdit> _edits = new();

        public EditList(string text)
        {
            _text = text;
        }

        public void Replace(int start, int end, string text)
        {
            _edits.Add(new TextEdit(start, end - start, text));
        }

        public void Replace(TextSpan span, string text) => Replace(span.Start, span.End, text);

        public void Insert(int at, string text) => Replace(at, at, text);

        public IReadOnlyList<TextEdit> Build()
        {
            var edits = new List<(TextEdit Edit, int Order)>(_edits.Count);
            for (var i = 0; i < _edits.Count; i++)
            {
                var edit = _edits[i].Minimized(_text);
                if (edit.Length > 0 || edit.NewText.Length > 0)
                {
                    edits.Add((edit, i));
                }
            }

            // Insertions before what replaces characters from the same place, both in their order
            edits.Sort((a, b) =>
            {
                var order = a.Edit.Start.CompareTo(b.Edit.Start);
                if (order == 0)
                {
                    order = (a.Edit.Length > 0).CompareTo(b.Edit.Length > 0);
                }

                return order == 0 ? a.Order.CompareTo(b.Order) : order;
            });
            var result = new List<TextEdit>(edits.Count);
            foreach (var (edit, _) in edits)
            {
                if (result.Count > 0)
                {
                    var previous = result[^1];
                    if (previous.Length == 0 && previous.Start == edit.Start)
                    {
                        result[^1] = new TextEdit(edit.Start, edit.Length, previous.NewText + edit.NewText);
                        continue;
                    }

                    if (edit.Start < previous.End)
                    {
                        throw new InvalidOperationException($"The edits {previous} and {edit} overlap");
                    }
                }

                result.Add(edit);
            }

            return result;
        }
    }

    // A script being edited: each step's edits are made and the script read again before the next, the change is all of them made of
    // the script's text
    private sealed class Editing
    {
        private readonly AgentLabScript _original;
        private readonly List<(string Text, IReadOnlyList<TextEdit> Edits)> _steps = new();
        private Lines _lines;

        public Editing(AgentLabScript script)
        {
            if (script == null)
            {
                throw new ArgumentNullException(nameof(script));
            }

            if (script.Error != null)
            {
                throw new AgentLabEditException($"The script doesn't read, {script.Error}");
            }

            if (script.Behaviour == null)
            {
                throw new AgentLabEditException("The script isn't a behaviour graph's");
            }

            _original = script;
            Script = script;
        }

        public AgentLabScript Script { get; private set; }

        public BehaviourSyntax Behaviour => Script.Behaviour;

        public Lines Lines => _lines ??= new Lines(Script);

        public EditList NewEdits() => new(Script.Text);

        public StateSyntax State(string name) => StateNamed(Behaviour, name);

        public BodySyntax Body(string state, int body) => BodyAt(State(state), body);

        public void Apply(EditList list)
        {
            var edits = list.Build();
            if (edits.Count == 0)
            {
                return;
            }

            var text = TextEdit.Apply(Script.Text, edits);
            // With the script's definitions, so the change's script has its references bound like the script had
            var script = AgentLabScript.Parse(text, Script.ActionDefinitionsFile);
            if (script.Error != null)
            {
                throw new AgentLabEditException($"The script wouldn't read after the edit, {script.Error}");
            }

            if (script.Behaviour == null)
            {
                throw new AgentLabEditException("The edit would leave the script without its behaviour");
            }

            _steps.Add((Script.Text, edits));
            Script = script;
            _lines = null;
        }

        // The blocks from the outermost in, each found again in the script as it is once the ones around it take lines of their own
        public void EnsureLineBased(params Func<Editing, Container>[] path)
        {
            foreach (var find in path)
            {
                var container = find(this);
                if (container.IsLineBased(Lines))
                {
                    continue;
                }

                var edits = NewEdits();
                container.Expand(edits, Lines);
                Apply(edits);
            }
        }

        public ScriptChange Finish(string description, IReadOnlyDictionary<string, string> renames = null)
        {
            IReadOnlyList<TextEdit> edits = Array.Empty<TextEdit>();
            foreach (var step in _steps)
            {
                edits = edits.Count == 0 ? step.Edits : TextEdit.Compose(_original.Text, edits, step.Edits);
            }

            return new ScriptChange(_original.Text, Script, edits, description, renames);
        }
    }
}
