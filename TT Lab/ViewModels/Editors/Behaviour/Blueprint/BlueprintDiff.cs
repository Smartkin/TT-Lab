using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// How a blueprint's view models follow each new model of the script: states by name (a rename the session tells keeps its card), bodies
/// by their text (a row and the editor open on it go with their body, StateCardViewModel.ShowRows) and a row's command lines by index, a
/// state whose text is the same only taking the new model's spans; connections made again only for rows whose target changed, and what's
/// wrong with the script put on the card, row or command it's in
/// </summary>
internal static class BlueprintDiff
{
    // A card per name, the first state of the name (the one the layout keeps a place for; the compiler reports the second), in the
    // script's order
    public static void Apply(BlueprintViewModel canvas, AgentLabScript script, IReadOnlyDictionary<string, string> renames)
    {
        var cards = new Dictionary<string, StateCardViewModel>(StringComparer.Ordinal);
        foreach (var card in canvas.Cards)
        {
            cards[card.Name] = card;
        }

        foreach (var (from, to) in renames)
        {
            if (cards.Remove(from, out var renamed))
            {
                cards[to] = renamed;
            }
        }

        var shown = new List<StateCardViewModel>();
        if (script.Behaviour is { } behaviour)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var state in behaviour.States)
            {
                if (!names.Add(state.Name))
                {
                    continue;
                }

                if (!cards.Remove(state.Name, out var card))
                {
                    card = new StateCardViewModel(canvas, state.Name);
                    canvas.AddCard(card);
                }

                card.Show(script, state, behaviour);
                shown.Add(card);
            }
        }

        foreach (var gone in cards.Values)
        {
            canvas.RemoveCard(gone);
        }

        canvas.SetCards(shown);
        Connect(canvas);
    }

    // Every row's wire to the card its execute goes to, none to its own card (a loop on the row) or to a state the script hasn't got
    public static void Connect(BlueprintViewModel canvas)
    {
        foreach (var card in canvas.Cards)
        {
            foreach (var row in card.Rows)
            {
                var target = row.Target == null || row.IsSelfLoop ? null : canvas.CardOf(row.Target);
                if (row.Connection?.Target == target)
                {
                    continue;
                }

                if (row.Connection != null)
                {
                    canvas.Connections.Remove(row.Connection);
                    row.Connection = null;
                }

                if (target != null)
                {
                    row.Connection = new ConnectionViewModel(row, target);
                    canvas.Connections.Add(row.Connection);
                }
            }
        }

        // A row no card shows took its wire with it (BlueprintViewModel.ForgetRow)
        Debug.Assert(canvas.Connections.All(connection => connection.Source.Connection == connection && connection.Source.Card.Rows.Contains(connection.Source) &&
            canvas.CardOf(connection.Source.Card.Name) == connection.Source.Card), "A wire of a row no card shows");
    }

    // What's wrong with the script on the cards, rows and commands showing the places of the diagnostics, all of them; what's in no state
    // is the canvas's
    public static IReadOnlyList<string> Mark(BlueprintViewModel canvas, AgentLabScript script, AgentLabDiagnostics diagnostics)
    {
        var cards = new Dictionary<StateCardViewModel, List<(string, bool)>>();
        var rows = new Dictionary<BodyRowViewModel, List<(string, bool)>>();
        var commands = new Dictionary<CommandLineViewModel, List<(string, bool)>>();
        var elsewhere = new List<string>();
        foreach (var (diagnostic, isError) in diagnostics.Errors.Select(error => (error, true)).Concat(diagnostics.Warnings.Select(warning => (warning, false))))
        {
            var problem = (diagnostic.Message, isError);
            var (state, body, command) = diagnostic.Offset >= 0 ? script.ElementAt(diagnostic.Offset) : default;
            var card = state == null ? null : canvas.CardOf(state.Name);
            if (card == null)
            {
                elsewhere.Add(diagnostic.Line > 0 ? $"Line {diagnostic.Line}: {diagnostic.Message}" : diagnostic.Message);
                continue;
            }

            // Of a second state of the card's name, its card has it
            var row = body != null && card.Syntax == state && body.Index < card.Rows.Count ? card.Rows[body.Index] : null;
            var line = row != null && command != null ? row.Commands.FirstOrDefault(shown => shown.Syntax == command) : null;
            if (line != null)
            {
                Add(commands, line, problem);
            }
            else if (row != null)
            {
                Add(rows, row, problem);
            }
            else
            {
                Add(cards, card, problem);
            }
        }

        foreach (var card in canvas.Cards)
        {
            card.ShowProblems(cards.GetValueOrDefault(card));
            foreach (var row in card.Rows)
            {
                row.ShowProblems(rows.GetValueOrDefault(row));
                foreach (var line in row.Commands)
                {
                    line.ShowProblems(commands.GetValueOrDefault(line));
                }
            }
        }

        return elsewhere;
    }

    public static void Unmark(BlueprintViewModel canvas)
    {
        foreach (var card in canvas.Cards)
        {
            card.ShowProblems(null);
            foreach (var row in card.Rows)
            {
                row.ShowProblems(null);
                foreach (var line in row.Commands)
                {
                    line.ShowProblems(null);
                }
            }
        }
    }

    private static void Add<T>(Dictionary<T, List<(string, bool)>> marks, T element, (string, bool) problem) where T : notnull
    {
        if (!marks.TryGetValue(element, out var list))
        {
            marks[element] = list = [];
        }

        list.Add(problem);
    }
}
