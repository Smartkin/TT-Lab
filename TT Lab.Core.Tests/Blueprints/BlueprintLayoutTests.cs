using System.Diagnostics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets.Overrides;
using TT_Lab.Attributes;
using TT_Lab.Blueprints;
using Twinsanity.AgentLab.Syntax;
using Xunit.Abstractions;

namespace TT_Lab.Tests.Blueprints;

public sealed class BlueprintLayoutTests(ITestOutputHelper output)
{
    // What the layout engine gave the made-up graphs in the process that wrote this test (and in three more, the JIT tiered and not, on
    // one CPU): unpacking a disc twice has to give the same .blab files, so every run in every process has to lay them out alike
    private static readonly IReadOnlyDictionary<string, string> GoldenLayouts = new Dictionary<string, string>
    {
        ["chain"] = Layout(("State_0", 0, 0), ("State_1", 422, -32), ("State_2", 843, 15), ("State_3", 1265, 73)),
        ["branches"] = Layout(("A", 420, 81), ("B", 420, 222), ("C", 420, -61), ("D", 840, 31), ("E", 840, -100), ("Start", 0, 0)),
        ["unreached"] = Layout(("State_0", 0, 0), ("State_1", 420, 76), ("State_2", 840, 76), ("State_3", 1260, 76), ("State_4", 1680, 0)),
        ["unlinked"] = Layout(("A", 0, 0), ("B", 0, 184), ("C", 0, 353), ("D", 0, 458)),
        ["script"] = Layout(("Attack", 843, 49), ("Chase", 421, -8), ("Done", 0, 378), ("Idle", 0, 0))
    };

    public static TheoryData<string> GoldenShapes() => new(BlueprintShapes.Golden.Keys);

    [Theory]
    [MemberData(nameof(GoldenShapes))]
    public void LayoutsAreTheGoldenOnes(string shape)
    {
        Assert.Equal(GoldenLayouts[shape], BlueprintLayoutFile.ToText(BlueprintAutoLayout.Layout(BlueprintShapes.Golden[shape])));
    }

    // MSAGL keeps dictionaries of its objects, whose hash codes come from a sequence of the thread: the layouts mustn't depend on what was
    // laid out before, on which thread, or on other layouts running meanwhile (creation lays graphs out in parallel)
    [Fact]
    public void LayoutsDontDependOnWhatRanBeforeOrWhere()
    {
        var random = new Random(42);
        var shapes = Enumerable.Range(0, 150).Select(_ => BlueprintShapes.Random(random)).ToList();
        var serial = shapes.Select(Text).ToList();

        var churn = new List<object>();
        for (var round = 1; round <= 2; round++)
        {
            for (var i = 0; i < 1000 * round; i++)
            {
                var item = new object();
                item.GetHashCode();
                churn.Add(item);
            }

            Assert.Equal(serial, shapes.Select(Text).ToList());
        }

        var parallel = new string[shapes.Count];
        Parallel.For(0, shapes.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            for (var k = 0; k < i % 13; k++)
            {
                new object().GetHashCode();
            }

            parallel[i] = Text(shapes[i]);
        });
        Assert.Equal(serial, parallel);

        var onAnotherThread = new string[shapes.Count];
        var thread = new Thread(() =>
        {
            for (var i = shapes.Count - 1; i >= 0; i--)
            {
                onAnotherThread[i] = Text(shapes[i]);
            }
        });
        thread.Start();
        thread.Join();
        Assert.Equal(serial, onAnotherThread);
        GC.KeepAlive(churn);

        static string Text(BlueprintGraphShape shape) => BlueprintLayoutFile.ToText(BlueprintAutoLayout.Layout(shape));
    }

    // The layout goes right from the start, which no state is left of (some may share its column: states nothing reaches), the states no
    // jump connects to it below
    [Fact]
    public void TheStartStateIsAtTheOriginAndLeftmost()
    {
        var random = new Random(7);
        for (var i = 0; i < 200; i++)
        {
            var shape = BlueprintShapes.Random(random);
            var layout = BlueprintAutoLayout.Layout(shape);
            Assert.Equal(new BlueprintPoint(0, 0), layout.PositionOf(shape.StartState!));
            Assert.All(layout.States.Values, position => Assert.True(position.X >= 0, $"{position} is left of the start"));
            Assert.Equal(shape.States.Select(state => state.Name).Order(StringComparer.Ordinal), layout.States.Keys.Order(StringComparer.Ordinal));
        }

        var chain = BlueprintShapes.Golden["chain"];
        var xs = chain.States.Select(state => BlueprintAutoLayout.Layout(chain).PositionOf(state.Name)!.Value.X).ToList();
        Assert.Equal(xs.Order(), xs);
        Assert.Equal(xs.Count, xs.Distinct().Count());
    }

    // MSAGL lines what isn't connected up by its last layers, which put a start state jumping nowhere right of everything
    [Fact]
    public void StatesUnconnectedToTheStartGoBelowIt()
    {
        var shape = BlueprintShapes.Shape("Start", [("A", 100), ("B", 100), ("C", 100), ("Start", 80), ("Lone", 50)], ("A", "B"), ("B", "C"), ("Start", "Start"));

        var layout = BlueprintAutoLayout.Layout(shape);

        Assert.Equal(new BlueprintPoint(0, 0), layout.PositionOf("Start"));
        var below = new[] { "A", "B", "C", "Lone" }.Select(name => layout.PositionOf(name)!.Value).ToList();
        Assert.Equal(0, below.Min(position => position.X));
        Assert.Equal(80 + BlueprintMetrics.LayerSeparation, below.Min(position => position.Y));
        Assert.True(layout.PositionOf("A")!.Value.X < layout.PositionOf("B")!.Value.X && layout.PositionOf("B")!.Value.X < layout.PositionOf("C")!.Value.X);
    }

    [Fact]
    public void CardsDontOverlap()
    {
        var random = new Random(11);
        for (var i = 0; i < 200; i++)
        {
            var shape = BlueprintShapes.Random(random);
            var layout = BlueprintAutoLayout.Layout(shape);
            var cards = shape.States.Select(state => (state.Name, Position: layout.PositionOf(state.Name)!.Value, state.Width, state.Height)).ToList();
            for (var a = 0; a < cards.Count; a++)
            {
                for (var b = a + 1; b < cards.Count; b++)
                {
                    Assert.False(Overlap(cards[a], cards[b]), $"{cards[a].Name} and {cards[b].Name} overlap in shape {i}");
                }
            }
        }
    }

    // A jump to its own state and several from a state to another move nothing
    [Fact]
    public void LoopsAndRepeatedJumpsDontMoveCards()
    {
        var plain = BlueprintShapes.Shape("A", [("A", 100), ("B", 100), ("C", 100)], ("A", "B"), ("B", "C"));
        var repeated = BlueprintShapes.Shape("A", [("A", 100), ("B", 100), ("C", 100)], ("A", "A"), ("A", "B"), ("A", "B"), ("B", "B"), ("B", "C"), ("C", "C"));

        Assert.Equal(BlueprintAutoLayout.Layout(plain), BlueprintAutoLayout.Layout(repeated));
        Assert.Equal(new BlueprintPoint(0, 0), BlueprintAutoLayout.Layout(BlueprintShapes.Shape(null, [("Only", 50)])).PositionOf("Only"));
        Assert.Empty(BlueprintAutoLayout.Layout(BlueprintGraphShape.Empty).States);
    }

    // The columns below are only for what MSAGL can't lay out, which none of these is: loops, repeated jumps, a start in a cycle or jumping
    // nowhere, parts unconnected to it
    [Fact]
    public void MsaglLaysOutEveryShape()
    {
        var random = new Random(13);
        for (var i = 0; i < 300; i++)
        {
            var shape = BlueprintShapes.Random(random);
            var positions = BlueprintAutoLayout.Layered(shape.States, shape.Links, shape.StartState!);
            Assert.Equal(shape.States.Count, positions.Count);
        }
    }

    // What lays out when MSAGL can't: columns by the jumps from the start, the unreached after them
    [Fact]
    public void TheColumnsFallBackGoByJumpsFromTheStart()
    {
        var shape = BlueprintShapes.Golden["unreached"];

        var columns = BlueprintAutoLayout.Columns(shape.States, shape.Links, shape.StartState!);

        const int column = BlueprintMetrics.CardWidth + BlueprintMetrics.LayerSeparation;
        Assert.Equal(new BlueprintPoint(0, 0), columns["State_0"]);
        Assert.Equal(new BlueprintPoint(column, 0), columns["State_4"]);
        Assert.Equal(new BlueprintPoint(2 * column, 0), columns["State_1"]);
        Assert.Equal(new BlueprintPoint(2 * column, 70 + BlueprintMetrics.NodeSeparation), columns["State_2"]);
        Assert.Equal(new BlueprintPoint(2 * column, 2 * (70 + BlueprintMetrics.NodeSeparation)), columns["State_3"]);
    }

    [Fact]
    public void ScriptsAreShapedByTheirStatesAndExecutes()
    {
        var shape = BlueprintShapes.Golden["script"];

        Assert.Equal(["Idle", "Chase", "Attack", "Done"], shape.States.Select(state => state.Name));
        Assert.All(shape.States, state => Assert.Equal(BlueprintMetrics.CardWidth, state.Width));
        // An execute to a state there isn't goes nowhere, a jump to its own state is kept
        Assert.Equal([new BlueprintLink("Idle", "Chase"), new BlueprintLink("Idle", "Idle"), new BlueprintLink("Chase", "Idle"), new BlueprintLink("Chase", "Attack"),
            new BlueprintLink("Attack", "Chase")], shape.Links);
        Assert.Equal("Idle", shape.StartState);

        // Two states of a name are one card, its bodies' jumps both's; a [StartFrom] of no state starts from the first
        var twice = BlueprintGraphShape.Of(AgentLabScript.Parse("""
                                                                [StartFrom(Missing)]
                                                                behaviour B {
                                                                   state A() {
                                                                      else {
                                                                         execute C;
                                                                      }
                                                                   }
                                                                   state C() {
                                                                   }
                                                                   state A() {
                                                                      else {
                                                                         execute A;
                                                                      }
                                                                   }
                                                                }
                                                                """));
        Assert.Equal(["A", "C"], twice.States.Select(state => state.Name));
        Assert.Equal([new BlueprintLink("A", "C"), new BlueprintLink("A", "A")], twice.Links);
        Assert.Equal("A", twice.StartState);

        // Nothing of a script that doesn't parse or isn't a behaviour graph
        Assert.Same(BlueprintGraphShape.Empty, BlueprintGraphShape.Of(AgentLabScript.Parse("behaviour B { state A() {")));
        Assert.Same(BlueprintGraphShape.Empty, BlueprintGraphShape.Of(AgentLabScript.Parse("DestroyMe();")));
        Assert.Same(BlueprintGraphShape.Empty, BlueprintGraphShape.Of(AgentLabScript.Parse("behaviour B {\n}\n")));
    }

    [Fact]
    public void ShapesRefuseWhatTheyCantLayOut()
    {
        Assert.Throws<ArgumentException>(() => BlueprintShapes.Shape(null, [("A", 50), ("A", 60)]));
        Assert.Throws<ArgumentException>(() => BlueprintShapes.Shape(null, [("A", 50)], ("A", "B")));
        Assert.Throws<ArgumentException>(() => BlueprintShapes.Shape("B", [("A", 50)]));
        Assert.Throws<ArgumentException>(() => BlueprintShapes.Shape(null, [("A", 0)]));
        Assert.Equal("A", BlueprintShapes.Shape(null, [("A", 50), ("B", 50)]).StartState);
        Assert.Null(BlueprintGraphShape.Empty.StartState);
    }

    // The cards are as tall as what they show: the header, a chip line, the packet, at most 3 lines of comments, and a row per body of its
    // head, chips and at most 4 command lines and a "+N more"; a state without bodies says it ends the behaviour
    [Fact]
    public void CardsAreAsTallAsWhatTheyShow()
    {
        var script = AgentLabScript.Parse("""
                                          behaviour B {
                                             // One
                                             // Two
                                             // Three
                                             // Four
                                             [ControlPacket(P)]
                                             state Full(COM_X) {
                                                if IsCollidable() > 0.5 {
                                                   DestroyMe();
                                                   DestroyMe();
                                                   DestroyMe();
                                                   DestroyMe();
                                                   DestroyMe();
                                                }
                                                else {
                                                   DestroyMe();
                                                }
                                             }
                                             state Plain() {
                                             }
                                          }
                                          """);
        var full = script.Behaviour!.FindState("Full")!;
        var plain = script.Behaviour!.FindState("Plain")!;

        const int row = BlueprintMetrics.RowHeadHeight + BlueprintMetrics.RowChipsHeight + BlueprintMetrics.RowPadding;
        Assert.Equal(row + 5 * BlueprintMetrics.CommandLineHeight, BlueprintMetrics.RowHeight(full.Bodies[0]));
        Assert.Equal(row + BlueprintMetrics.CommandLineHeight, BlueprintMetrics.RowHeight(full.Bodies[1]));
        // Where the rows start, which a card not made yet puts its pins by
        Assert.Equal(BlueprintMetrics.CardPadding + BlueprintMetrics.HeaderHeight + BlueprintMetrics.ChipLineHeight + BlueprintMetrics.PacketLineHeight +
                     3 * BlueprintMetrics.DescriptionLineHeight, BlueprintMetrics.RowsTop(full));
        Assert.Equal(BlueprintMetrics.CardPadding + BlueprintMetrics.HeaderHeight + BlueprintMetrics.EndsLineHeight, BlueprintMetrics.RowsTop(plain));
        Assert.Equal(2 * BlueprintMetrics.CardPadding + BlueprintMetrics.HeaderHeight + BlueprintMetrics.ChipLineHeight + BlueprintMetrics.PacketLineHeight +
                     3 * BlueprintMetrics.DescriptionLineHeight + 2 * row + 6 * BlueprintMetrics.CommandLineHeight + BlueprintMetrics.RowSpacing,
            BlueprintMetrics.CardHeight(full));
        Assert.Equal(2 * BlueprintMetrics.CardPadding + BlueprintMetrics.HeaderHeight + BlueprintMetrics.EndsLineHeight, BlueprintMetrics.CardHeight(plain));
        Assert.Equal([0, 1, 4, 5, 5], new[] { 0, 1, 4, 5, 300 }.Select(BlueprintMetrics.CommandLines));
        Assert.All(BlueprintShapes.Golden["script"].States, state => Assert.Equal(0, state.Height % 2));
    }

    [Fact]
    public void MissingStatesGoNextToTheirNeighbours()
    {
        var shape = BlueprintShapes.Shape("A", [("A", 100), ("B", 100), ("C", 100), ("D", 60), ("E", 80), ("F", 40)],
            ("A", "B"), ("B", "C"), ("D", "A"), ("C", "C"), ("C", "A"));
        var layout = new BlueprintLayout
        {
            States = new Dictionary<string, BlueprintPoint> { ["A"] = new(0, 0), ["C"] = new(840, 0), ["Gone"] = new(0, 140), ["F"] = new(-300, -300) }
        };

        var placed = BlueprintPlacement.PlaceMissing(shape, layout);

        // The layout's own places stay, what it has of states there aren't is no obstacle
        Assert.Equal(new BlueprintPoint(0, 0), placed.PositionOf("A"));
        Assert.Equal(new BlueprintPoint(840, 0), placed.PositionOf("C"));
        Assert.Equal(new BlueprintPoint(0, 140), placed.PositionOf("Gone"));
        // Right of the first placed state jumping to it
        Assert.Equal(new BlueprintPoint(BlueprintMetrics.CardWidth + BlueprintMetrics.LayerSeparation, 0), placed.PositionOf("B"));
        // Left of the first placed state it jumps to
        Assert.Equal(new BlueprintPoint(-BlueprintMetrics.CardWidth - BlueprintMetrics.LayerSeparation, 0), placed.PositionOf("D"));
        // Linked to nothing placed: below everything, at the left of what's placed (by then D too)
        Assert.Equal(new BlueprintPoint(-BlueprintMetrics.CardWidth - BlueprintMetrics.LayerSeparation, 100 + BlueprintMetrics.LayerSeparation), placed.PositionOf("E"));

        // The same again: nothing of it is kept
        Assert.Equal(placed, BlueprintPlacement.PlaceMissing(shape, layout));
        Assert.Same(placed, BlueprintPlacement.PlaceMissing(shape, placed));
    }

    // A card that would be closer to another than the cards of a column goes down past it, and past the ones below it
    [Fact]
    public void MissingStatesAreNudgedDownPastCardsInTheirWay()
    {
        var shape = BlueprintShapes.Shape("A", [("A", 100), ("B", 100), ("C", 100), ("D", 50)], ("A", "B"), ("A", "D"));
        var column = BlueprintMetrics.CardWidth + BlueprintMetrics.LayerSeparation;
        var layout = new BlueprintLayout
        {
            States = new Dictionary<string, BlueprintPoint> { ["A"] = new(0, 0), ["B"] = new(column, 10), ["C"] = new(column + 50, 160) }
        };

        var placed = BlueprintPlacement.PlaceMissing(shape, layout);

        Assert.Equal(new BlueprintPoint(column, 160 + 100 + BlueprintMetrics.NodeSeparation), placed.PositionOf("D"));
    }

    [Fact]
    public void MoreThanHalfMissingAreLaidOutTogetherBelow()
    {
        var shape = BlueprintShapes.Golden["chain"];
        var layout = new BlueprintLayout { States = new Dictionary<string, BlueprintPoint> { ["State_3"] = new(500, 500) } };

        var placed = BlueprintPlacement.PlaceMissing(shape, layout);

        // The missing ones as the engine lays them out from the start, their top left corner under the placed card
        var alone = BlueprintAutoLayout.Positions(shape.States.Take(3).ToList(), shape.Links.Where(link => link.To != "State_3").ToList(), "State_0");
        var left = alone.Values.Min(position => position.X);
        var top = alone.Values.Min(position => position.Y);
        Assert.Equal(new BlueprintPoint(500, 500), placed.PositionOf("State_3"));
        foreach (var (name, position) in alone)
        {
            Assert.Equal(new BlueprintPoint(position.X - left + 500, position.Y - top + 500 + 64 + BlueprintMetrics.LayerSeparation), placed.PositionOf(name));
        }

        // Every state missing: the layout from nothing
        Assert.Equal(BlueprintAutoLayout.Layout(shape), BlueprintPlacement.PlaceMissing(shape, BlueprintLayout.Empty));
        // Exactly half missing go one by one
        var half = new BlueprintLayout { States = new Dictionary<string, BlueprintPoint> { ["State_0"] = new(0, 0), ["State_1"] = new(420, 0) } };
        Assert.Equal(new BlueprintPoint(840, 0), BlueprintPlacement.PlaceMissing(shape, half).PositionOf("State_2"));
    }

    [Fact]
    public void PlacedCardsDontOverlap()
    {
        var random = new Random(5);
        for (var i = 0; i < 100; i++)
        {
            var shape = BlueprintShapes.Random(random, random.Next(4, 30));
            var full = BlueprintAutoLayout.Layout(shape);
            // Some states placed, some missing
            var kept = full.States.Where(_ => random.NextDouble() < 0.7).ToDictionary();
            var placed = BlueprintPlacement.PlaceMissing(shape, new BlueprintLayout { States = kept });

            var cards = shape.States.Select(state => (state.Name, Position: placed.PositionOf(state.Name)!.Value, state.Width, state.Height)).ToList();
            for (var a = 0; a < cards.Count; a++)
            {
                for (var b = a + 1; b < cards.Count; b++)
                {
                    Assert.False(Overlap(cards[a], cards[b]), $"{cards[a].Name} and {cards[b].Name} overlap in shape {i}");
                }
            }
        }
    }

    [Fact]
    public void ARenameTypedInTheCodeKeepsItsCard()
    {
        var before = AgentLabScript.Parse(Graph("State_0", "State_1", "State_2"));
        var layout = new BlueprintLayout
        {
            States = new Dictionary<string, BlueprintPoint> { ["State_0"] = new(0, 0), ["State_1"] = new(420, 0), ["State_2"] = new(840, 0) }
        };

        var renamed = BlueprintContinuity.Carry(before, AgentLabScript.Parse(Graph("State_0", "Chasing", "State_2")), layout);
        Assert.Equal(new BlueprintPoint(420, 0), renamed.PositionOf("Chasing"));
        Assert.Null(renamed.PositionOf("State_1"));

        // Several at their places
        var two = BlueprintContinuity.Carry(before, AgentLabScript.Parse(Graph("First", "State_1", "Last")), layout);
        Assert.Equal(new BlueprintPoint(0, 0), two.PositionOf("First"));
        Assert.Equal(new BlueprintPoint(840, 0), two.PositionOf("Last"));

        // One taken out and another added elsewhere is a rename too (a state cut and pasted under another name)
        Assert.Equal(new BlueprintPoint(0, 0), BlueprintContinuity.Carry(before, AgentLabScript.Parse(Graph("State_1", "State_2", "New")), layout).PositionOf("New"));
    }

    [Fact]
    public void WhatIsntARenameKeepsTheLayout()
    {
        var before = AgentLabScript.Parse(Graph("A", "B", "C"));
        var layout = new BlueprintLayout { States = new Dictionary<string, BlueprintPoint> { ["A"] = new(0, 0), ["B"] = new(420, 0), ["C"] = new(840, 0), ["X"] = new(0, 500) } };

        // Moved states, a state added or taken out, two renamed at once while another moved, nothing changed
        Assert.Same(layout, BlueprintContinuity.Carry(before, AgentLabScript.Parse(Graph("B", "A", "C")), layout));
        Assert.Same(layout, BlueprintContinuity.Carry(before, AgentLabScript.Parse(Graph("A", "B", "C", "D")), layout));
        Assert.Same(layout, BlueprintContinuity.Carry(before, AgentLabScript.Parse(Graph("A", "B")), layout));
        Assert.Same(layout, BlueprintContinuity.Carry(before, AgentLabScript.Parse(Graph("D", "E", "A")), layout));
        Assert.Same(layout, BlueprintContinuity.Carry(before, before, layout));
        // A new name that has a place keeps it
        Assert.Same(layout, BlueprintContinuity.Carry(before, AgentLabScript.Parse(Graph("A", "X", "C")), layout));
        // A script that doesn't parse can't say
        Assert.Same(layout, BlueprintContinuity.Carry(before, AgentLabScript.Parse("behaviour B { state Q("), layout));
    }

    [Fact]
    public void PruningDropsTheStatesAScriptHasntGot()
    {
        var layout = new BlueprintLayout { States = new Dictionary<string, BlueprintPoint> { ["A"] = new(0, 0), ["Gone"] = new(420, 0) } };

        var pruned = BlueprintContinuity.Prune(AgentLabScript.Parse(Graph("A", "B")), layout);

        Assert.Equal(["A"], pruned.States.Keys);
        Assert.Same(pruned, BlueprintContinuity.Prune(AgentLabScript.Parse(Graph("A", "B")), pruned));
        Assert.Same(layout, BlueprintContinuity.Prune(AgentLabScript.Parse("behaviour B { state A("), layout));
    }

    [Fact]
    public void TheFileIsWrittenTheSameWayEveryTime()
    {
        var layout = new BlueprintLayout
        {
            States = new Dictionary<string, BlueprintPoint> { ["State_10"] = new(10, -20), ["State_2"] = new(-5, 7), ["Idle"] = new(0, 0) },
            Nodes = new Dictionary<string, BlueprintPoint> { ["command:Idle/0/10"] = new(-400, 16), ["command:Idle/0/2"] = new(-400, 0), ["behaviour"] = new(-800, 0) },
            Loose = [new BlueprintLooseNode("0b", BlueprintNodeKind.Command, "NextKey();", 32, 48), new BlueprintLooseNode("0c", BlueprintNodeKind.Assigner, "assigner = {\n}", 0, 0, true)],
            Unfolded = ["state:Idle", "command:Idle/0/2"],
            Groups = [new BlueprintGroup("1f3a9c20", "Combat", -24, -56, 820, 420)],
            Comments = [new BlueprintComment("e5f6a7b8", "Waits for the player\nthen \"runs\"", 0, -120, 260), new BlueprintComment("0a", "", 1, 2, 0)]
        };

        var text = BlueprintLayoutFile.ToText(layout);

        Assert.Equal("""
                     {
                       "Format": 2,
                       "States": {
                         "Idle": {
                           "X": 0,
                           "Y": 0
                         },
                         "State_2": {
                           "X": -5,
                           "Y": 7
                         },
                         "State_10": {
                           "X": 10,
                           "Y": -20
                         }
                       },
                       "Nodes": {
                         "behaviour": {
                           "X": -800,
                           "Y": 0
                         },
                         "command:Idle/0/2": {
                           "X": -400,
                           "Y": 0
                         },
                         "command:Idle/0/10": {
                           "X": -400,
                           "Y": 16
                         }
                       },
                       "Loose": [
                         {
                           "Id": "0b",
                           "Kind": "Command",
                           "Text": "NextKey();",
                           "X": 32,
                           "Y": 48,
                           "Unfolded": false
                         },
                         {
                           "Id": "0c",
                           "Kind": "Assigner",
                           "Text": "assigner = {\n}",
                           "X": 0,
                           "Y": 0,
                           "Unfolded": true
                         }
                       ],
                       "Unfolded": {
                         "command:Idle/0/2": true,
                         "state:Idle": true
                       },
                       "Groups": [
                         {
                           "Id": "1f3a9c20",
                           "Title": "Combat",
                           "X": -24,
                           "Y": -56,
                           "Width": 820,
                           "Height": 420
                         }
                       ],
                       "Comments": [
                         {
                           "Id": "e5f6a7b8",
                           "Text": "Waits for the player\nthen \"runs\"",
                           "X": 0,
                           "Y": -120,
                           "Width": 260
                         },
                         {
                           "Id": "0a",
                           "Text": "",
                           "X": 1,
                           "Y": 2,
                           "Width": 0
                         }
                       ]
                     }

                     """.ReplaceLineEndings("\n"), text);
        var read = BlueprintLayoutFile.Parse(text);
        Assert.Equal(layout, read);
        Assert.Equal(text, BlueprintLayoutFile.ToText(read));
        Assert.Equal(layout.GetHashCode(), read.GetHashCode());

        var folder = Directory.CreateTempSubdirectory("blab");
        try
        {
            var path = Path.Combine(folder.FullName, "COM_X" + BlueprintLayoutFile.Extension);
            BlueprintLayoutFile.Write(path, layout);
            Assert.Equal(System.Text.Encoding.UTF8.GetBytes(text), File.ReadAllBytes(path));
            Assert.Equal(layout, BlueprintLayoutFile.Read(path));
            Assert.Single(folder.GetFiles());
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Theory]
    [InlineData("""{ "States": {} }""", "no format")]
    [InlineData("""{ "Format": 3 }""", "newer TT Lab")]
    [InlineData("""{ "Format": 2, "Nodes": { "state:A": { "X": 0, "Y": 0 } } }""", "isn't a key")]
    [InlineData("""{ "Format": 2, "Nodes": { "command:A/x/0": { "X": 0, "Y": 0 } } }""", "isn't a key")]
    [InlineData("""{ "Format": 2, "Nodes": [] }""", "Nodes")]
    [InlineData("""{ "Format": 2, "Loose": [ { "Id": "a", "Kind": "State", "Text": "", "X": 0, "Y": 0 } ] }""", "no kind a loose node is")]
    [InlineData("""{ "Format": 2, "Loose": [ { "Id": "a", "Kind": "Command", "X": 0, "Y": 0 } ] }""", "no Text")]
    [InlineData("""{ "Format": 2, "Unfolded": [] }""", "Unfolded")]
    [InlineData("""{ "Format": 0 }""", "no TT Lab writes")]
    [InlineData("""{ "Format": "1" }""", "no format")]
    [InlineData("""{ "Format": 1, "States": [] }""", "States")]
    [InlineData("""{ "Format": 1, "States": { "A": { "X": 1.5, "Y": 0 } } }""", "state A")]
    [InlineData("""{ "Format": 1, "States": { "A": { "X": 3000000000, "Y": 0 } } }""", "state A")]
    [InlineData("""{ "Format": 1, "States": { "A": 4 } }""", "state A")]
    [InlineData("""{ "Format": 1, "Groups": {} }""", "Groups")]
    [InlineData("""{ "Format": 1, "Groups": [ 1 ] }""", "Groups")]
    [InlineData("""{ "Format": 1, "Groups": [ { "Title": "T", "X": 0, "Y": 0, "Width": 1, "Height": 1 } ] }""", "no ID")]
    [InlineData("""{ "Format": 1, "Groups": [ { "Id": "a", "X": 0, "Y": 0, "Width": 1, "Height": 1 } ] }""", "frame a")]
    [InlineData("""{ "Format": 1, "Groups": [ { "Id": "a", "Title": "", "X": 0, "Y": 0, "Width": -1, "Height": 1 } ] }""", "below 0")]
    [InlineData("""{ "Format": 1, "Comments": [ { "Id": "a", "Text": "", "X": 0, "Y": 0, "Width": 1 }, { "Id": "a", "Text": "", "X": 0, "Y": 0, "Width": 1 } ] }""", "two notes")]
    public void WhatIsntALayoutIsRefused(string text, string reason)
    {
        var error = Assert.Throws<InvalidDataException>(() => BlueprintLayoutFile.Parse(text));
        Assert.Contains(reason, error.Message);
    }

    // The cards' format had the states' places, frames and notes: read, it has no other node's place
    [Fact]
    public void ALayoutOfTheCardsFormatReadsIntoItsStates()
    {
        var read = BlueprintLayoutFile.Parse("""
                                             { "Format": 1, "States": { "Idle": { "X": 4, "Y": 8 } },
                                               "Groups": [ { "Id": "g", "Title": "T", "X": 0, "Y": 0, "Width": 5, "Height": 5 } ], "Comments": [] }
                                             """);

        Assert.Equal(new BlueprintPoint(4, 8), read.PositionOf(BlueprintNodeKey.State("Idle")));
        Assert.Empty(read.Nodes);
        Assert.Empty(read.Loose);
        Assert.Empty(read.Unfolded);
        Assert.Single(read.Groups);
        Assert.Contains("\"Format\": 2", BlueprintLayoutFile.ToText(read));
    }

    [Fact]
    public void ALayoutReadsWhatALaterFormatOneAdds()
    {
        Assert.Throws<JsonReaderException>(() => BlueprintLayoutFile.Parse("{ \"Format\": 1, "));
        Assert.Throws<JsonReaderException>(() => BlueprintLayoutFile.Parse("""{ "Format": 1, "Format": 1 }"""));
        Assert.Throws<JsonReaderException>(() => BlueprintLayoutFile.Parse("""{ "Format": 1 } []"""));

        var read = BlueprintLayoutFile.Parse("""
                                             // A comment is no layout's
                                             { "Format": 1, "Zoom": 2, "States": { "A": { "X": 1, "Y": 2, "Collapsed": true } },
                                               "Groups": [ { "Id": "g", "Title": "2026-10-20", "X": 0, "Y": 0, "Width": 5, "Height": 5, "Color": "red" } ] }
                                             // Nor is one after it
                                             """);

        Assert.Equal(new BlueprintPoint(1, 2), read.PositionOf("A"));
        // Text that looks like a date stays text
        Assert.Equal("2026-10-20", read.Groups[0].Title);
        Assert.Empty(read.Comments);
    }

    // The override engine goes through the layout's properties for the file's lists (BP0's sidecars): frames and notes are kept by their IDs,
    // so layers add to them, and states by their names
    [Fact]
    public void LayersOfALayoutAreKeptByWhatTheyChange()
    {
        var rules = ListRules.For(typeof(BlueprintLayout));
        var below = new BlueprintLayout
        {
            States = new Dictionary<string, BlueprintPoint> { ["A"] = new(0, 0), ["B"] = new(420, 0), ["Gone"] = new(0, 300) },
            Groups = [new BlueprintGroup("g1", "Old", 0, 0, 10, 10)],
            Comments = [new BlueprintComment("c1", "Note", 0, 0, 100)]
        };
        var current = below.WithState("B", new BlueprintPoint(420, 60)).WithState("C", new BlueprintPoint(840, 0)).WithoutState("Gone") with
        {
            Groups = [new BlueprintGroup("g1", "Renamed", 0, 0, 10, 10), new BlueprintGroup("g2", "New", 5, 5, 20, 20)],
            Comments = []
        };
        var empty = new JObject();

        var groups = rules.RuleOf(empty, "Groups");
        var comments = rules.RuleOf(empty, "Comments");
        Assert.Equal((ListOverride.ByKey, "Id"), (groups!.Kind, groups.KeyProperty));
        Assert.Equal((ListOverride.ByKey, "Id"), (comments!.Kind, comments.KeyProperty));

        var delta = LayerDiff.Of(BlueprintLayoutFile.ToJson(below), BlueprintLayoutFile.ToJson(current), rules);
        Assert.Equal(["States.B.Y", "States.C"], delta.Set.Keys);
        Assert.Equal(["States.Gone"], delta.Unset);
        Assert.Equal(["c1"], delta.Lists["Comments"].Remove);
        Assert.Equal("g2", (string?)delta.Lists["Groups"].Add.Single()["Id"]);
        Assert.Equal(["g1"], delta.Lists["Groups"].Change.Keys);

        var applied = BlueprintLayoutFile.ToJson(below);
        LayerApply.Apply(applied, delta, rules);
        Assert.Equal(current, BlueprintLayoutFile.FromJson(applied));
    }

    [Fact]
    public void LayoutsChangeByTheirStatesNames()
    {
        var layout = new BlueprintLayout { States = new Dictionary<string, BlueprintPoint> { ["A"] = new(0, 0), ["B"] = new(1, 1) } };

        Assert.Same(layout, layout.WithState("A", new BlueprintPoint(0, 0)));
        Assert.Same(layout, layout.WithStates([KeyValuePair.Create("B", new BlueprintPoint(1, 1))]));
        Assert.Same(layout, layout.WithoutState("Q"));
        Assert.Same(layout, layout.WithRenamedState("Q", "R"));
        Assert.Same(layout, layout.WithStatesOnly(["A", "B", "C"]));
        Assert.Equal(new BlueprintPoint(0, 0), layout.WithRenamedState("A", "B").PositionOf("B"));
        Assert.Equal(["B"], layout.WithRenamedState("A", "B").States.Keys);
        Assert.Equal(["A"], layout.WithoutState("B").States.Keys);
        Assert.Equal("Blueprint layout (2 states)", layout.ToString());
        Assert.NotEqual(layout, layout.WithState("A", new BlueprintPoint(0, 1)));
        // The file's order whatever the order they're given in
        Assert.Equal(["A", "a", "S2", "S10"], new BlueprintLayout
        {
            States = new Dictionary<string, BlueprintPoint> { ["S10"] = new(0, 0), ["a"] = new(0, 0), ["S2"] = new(0, 0), ["A"] = new(0, 0) }
        }.States.Keys);

        var withFrame = layout with { Groups = [new BlueprintGroup(layout.NewId(), "F", 0, 0, 1, 1)] };
        Assert.Matches("^[0-9a-f]{8}$", withFrame.Groups[0].Id);
        Assert.NotEqual(withFrame.Groups[0].Id, withFrame.NewId());
    }

    // The nodes' places by their keys, the loose nodes by their IDs and the nodes shown unfolded; layers keep the loose nodes by their IDs
    [Fact]
    public void NodesLooseNodesAndUnfoldingAreTheLayouts()
    {
        var command = BlueprintNodeKey.Command("Idle", 0, 1);
        var layout = BlueprintLayout.Empty.WithPosition(command, new BlueprintPoint(16, 32)).WithPosition(BlueprintNodeKey.State("Idle"), new BlueprintPoint(64, 0))
            .WithLoose(new BlueprintLooseNode("l1", BlueprintNodeKind.Condition, "IsCollidable()", 5, 6)).WithUnfolded(command, true)
            .WithUnfolded(BlueprintNodeKey.Loose("l1"), true);

        Assert.Equal(new BlueprintPoint(16, 32), layout.PositionOf(command));
        Assert.Equal(new BlueprintPoint(64, 0), layout.PositionOf("Idle"));
        Assert.Equal(new BlueprintPoint(5, 6), layout.PositionOf(BlueprintNodeKey.Loose("l1")));
        Assert.True(layout.IsUnfolded(command) && layout.IsUnfolded(BlueprintNodeKey.Loose("l1")) && !layout.IsUnfolded(BlueprintNodeKey.Behaviour));
        Assert.Equal(["command:Idle/0/1"], layout.Unfolded);
        Assert.Same(layout, layout.WithPosition(command, new BlueprintPoint(16, 32)));
        Assert.Same(layout, layout.WithUnfolded(command, true));
        Assert.Same(layout, layout.WithLoose(layout.Loose[0]));
        Assert.Equal(new BlueprintPoint(7, 8), layout.WithPosition(BlueprintNodeKey.Loose("l1"), new BlueprintPoint(7, 8)).FindLoose("l1")!.Place);
        Assert.Null(layout.WithoutPosition(command).PositionOf(command));
        Assert.Empty(layout.WithoutPosition(BlueprintNodeKey.Loose("l1")).Loose);
        Assert.NotEqual(layout, layout.WithUnfolded(command, false));
        Assert.Equal(layout, BlueprintLayoutFile.Parse(BlueprintLayoutFile.ToText(layout)));
        Assert.Equal(layout.GetHashCode(), BlueprintLayoutFile.Parse(BlueprintLayoutFile.ToText(layout)).GetHashCode());
        var kept = layout.WithNodesOnly(key => key.Name != "Idle");
        Assert.Null(kept.PositionOf(command));
        Assert.Empty(kept.Unfolded);
        Assert.Same(kept, kept.WithNodesOnly(_ => true));
        Assert.DoesNotContain(layout.NewId(), new[] { "l1" });

        var rules = ListRules.For(typeof(BlueprintLayout));
        var loose = rules.RuleOf(new JObject(), "Loose");
        Assert.Equal((ListOverride.ByKey, "Id"), (loose!.Kind, loose.KeyProperty));
        var below = layout;
        var current = layout.WithLoose(new BlueprintLooseNode("l2", BlueprintNodeKind.Command, "NextKey();", 0, 0)).WithPosition(command, new BlueprintPoint(0, 0))
            .WithUnfolded(BlueprintNodeKey.Behaviour, true);
        var delta = LayerDiff.Of(BlueprintLayoutFile.ToJson(below), BlueprintLayoutFile.ToJson(current), rules);
        Assert.Equal("l2", (string?)delta.Lists["Loose"].Add.Single()["Id"]);
        var applied = BlueprintLayoutFile.ToJson(below);
        LayerApply.Apply(applied, delta, rules);
        Assert.Equal(current, BlueprintLayoutFile.FromJson(applied));
    }

    // A PAL disc has 1,841 graphs, laid out in parallel while it's unpacked (10 s at most more than without, section 6 of the plan), and
    // Auto-arrange lays out the largest one, 59 states, while the user waits
    [Fact]
    public void GraphsOfRetailSizesAreLaidOutQuickly()
    {
        var random = new Random(3);
        var shapes = Enumerable.Range(0, 1841).Select(_ => BlueprintShapes.Random(random)).ToList();
        var largest = BlueprintShapes.Random(new Random(4), 59);
        BlueprintAutoLayout.Layout(largest);

        var watch = Stopwatch.StartNew();
        BlueprintAutoLayout.Layout(largest);
        var largestTime = watch.Elapsed;
        watch.Restart();
        foreach (var shape in shapes)
        {
            BlueprintAutoLayout.Layout(shape);
        }

        var allTime = watch.Elapsed;
        output.WriteLine($"{shapes.Count} graphs of {shapes.Sum(shape => shape.States.Count)} states in {allTime.TotalMilliseconds:F0} ms on one thread, " +
                         $"59 states in {largestTime.TotalMilliseconds:F1} ms");
        Assert.True(largestTime < TimeSpan.FromSeconds(1), $"59 states took {largestTime}");
        Assert.True(allTime < TimeSpan.FromSeconds(30), $"{shapes.Count} graphs took {allTime}");
    }

    private static bool Overlap((string Name, BlueprintPoint Position, int Width, int Height) a, (string Name, BlueprintPoint Position, int Width, int Height) b)
    {
        return a.Position.X < b.Position.X + b.Width && b.Position.X < a.Position.X + a.Width && a.Position.Y < b.Position.Y + b.Height &&
               b.Position.Y < a.Position.Y + a.Height;
    }

    // A graph of the states, each going to the next
    private static string Graph(params string[] states)
    {
        var text = new System.Text.StringBuilder("behaviour B {\n");
        for (var i = 0; i < states.Length; i++)
        {
            text.Append($"   state {states[i]}() {{\n");
            if (i + 1 < states.Length)
            {
                text.Append($"      else {{\n         execute {states[i + 1]};\n      }}\n");
            }

            text.Append("   }\n");
        }

        return text.Append("}\n").ToString();
    }

    private static string Layout(params (string Name, int X, int Y)[] states)
    {
        return BlueprintLayoutFile.ToText(new BlueprintLayout { States = states.ToDictionary(state => state.Name, state => new BlueprintPoint(state.X, state.Y)) });
    }
}
