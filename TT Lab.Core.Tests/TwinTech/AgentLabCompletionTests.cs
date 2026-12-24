using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.Tests.TwinTech;

public class AgentLabCompletionTests
{
    private const string ActionDefinitions = "ActionDefinitionsPs2.lab";

    private const string Behaviour =
        "[StartFrom(State_0)]\n" +
        "behaviour TEST {\n" +
        "   const Speed = 2;\n" +
        "   packet Packet_0 {\n" +
        "      settings {\n" +
        "         Space = WORLD_SPACE;\n" +
        "         <settings>\n" +
        "      }\n" +
        "      data {\n" +
        "         <data>\n" +
        "      }\n" +
        "   }\n" +
        "   starter {\n" +
        "      assigner = {\n" +
        "         <assigner>\n" +
        "      }\n" +
        "   }\n" +
        "   [Interrupting]\n" +
        "   <attribute>\n" +
        "   state State_0() {\n" +
        "      <state>\n" +
        "      if Else() > 0.5 {\n" +
        "         window = 0;\n" +
        "         <body>\n" +
        "      }\n" +
        "   }\n" +
        "   state State_1() {\n" +
        "   }\n" +
        "   <behaviour>\n" +
        "}\n";

    // Places the code at the marker, the caret goes where the code has a '|'
    private static (string Script, int Offset) At(string marker, string code)
    {
        var script = Behaviour;
        foreach (var other in new[] { "<settings>", "<data>", "<assigner>", "<attribute>", "<state>", "<body>", "<behaviour>" })
        {
            script = script.Replace(other, other == marker ? code : string.Empty);
        }

        var offset = script.IndexOf('|');
        return (script.Remove(offset, 1), offset);
    }

    private static List<AgentLabCompletionItem> Complete(string marker, string code)
    {
        var (script, offset) = At(marker, code);
        return AgentLabCompletion.GetCompletions(script, offset, ActionDefinitions).Items.ToList();
    }

    private static List<string> Texts(IEnumerable<AgentLabCompletionItem> items) => items.Select(item => item.Text).ToList();

    [Fact]
    public void StateBodySuggestsActionsAndExecute()
    {
        var items = Complete("<body>", "Des|");

        Assert.Contains(items, item => item is { Text: "DestroyMe", Kind: AgentLabCompletionKind.Action });
        Assert.Contains("execute", Texts(items));
        Assert.Contains("restart", Texts(items));
        Assert.Contains("weight", Texts(items));
        // The window was already set in this body
        Assert.DoesNotContain("window", Texts(items));
        Assert.DoesNotContain(items, item => item.Kind == AgentLabCompletionKind.Condition);
    }

    [Fact]
    public void ActionsDescribeTheirParameters()
    {
        var doAnimation = Complete("<body>", "|").Single(item => item.Text == "DoAnimation");

        Assert.Equal("action DoAnimation(flags {slotCount, joint, loops, blendTimeGiven, speedGiven, speedIsDuration, speedRandomGiven, startsPartWay, continues, backward, queuedAlways, shadowGiven, shadowSlot}, tfloat blendTime, tfloat speed, tfloat speedRandom, float startPosition, slots {slots0, slots1, slots2, slots3})", doAnimation.Description);
    }

    // Inside the braces of a packed argument the parameter's fields are suggested, the ones already given left out
    [Fact]
    public void FieldsAreSuggestedInsidePackedArguments()
    {
        Assert.Equal(["slotCount", "joint", "loops", "blendTimeGiven", "speedGiven", "speedIsDuration", "speedRandomGiven", "startsPartWay", "continues", "backward", "queuedAlways", "shadowGiven", "shadowSlot"],
            Texts(Complete("<body>", "DoAnimation({|")));
        Assert.DoesNotContain("slotCount", Texts(Complete("<body>", "DoAnimation({slotCount = 1, |")));
        Assert.Contains("joint", Texts(Complete("<body>", "DoAnimation({slotCount = 1, |")));
        Assert.All(Complete("<body>", "DoAnimation({|"), item => Assert.Equal(AgentLabCompletionKind.Field, item.Kind));
        Assert.Equal(["slots0", "slots1", "slots2", "slots3"], Texts(Complete("<body>", "DoAnimation({slotCount = 1}, 1, 1, 1, 1, {|")));
    }

    // Inside a call the literal helpers of tagged arguments are offered next to the constants
    [Fact]
    public void LiteralHelpersAreSuggestedInsideCalls()
    {
        var texts = Texts(Complete("<body>", "DoAnimation({slotCount = 1}, |"));

        Assert.Contains("Prop", texts);
        Assert.Contains("Raw", texts);
        Assert.Equal(AgentLabCompletionKind.Literal, Complete("<body>", "DoAnimation({slotCount = 1}, |").Single(item => item.Text == "Prop").Kind);
        Assert.DoesNotContain("Prop", Texts(Complete("<body>", "|")));
    }

    private static AgentLabHover? Hover(string marker, string code)
    {
        var (script, offset) = At(marker, code);
        return AgentLabCompletion.GetHover(script, offset, ActionDefinitions);
    }

    [Fact]
    public void HoverDescribesWhatIsUnderThePointer()
    {
        Assert.StartsWith("action DoAnimation(", Hover("<body>", "DoAni|mation(1, 2, 3, 4, 5, 6);")!.Title);
        Assert.StartsWith("condition Else(", Hover("<state>", "if El|se() > 0.5 { }")!.Title);
        Assert.Equal("int slotCount : 4", Hover("<body>", "DoAnimation({slotCo|unt = 1}, 2, 3, 4, 5, 6);")!.Title);
        Assert.Contains("parameter 1 of DoAnimation", Hover("<body>", "DoAnimation({slotCo|unt = 1}, 2, 3, 4, 5, 6);")!.Description);
        Assert.Equal("int slots0 : 8", Hover("<body>", "DoAnimation({slotCount = 1}, 2, 3, 4, 5, {slots0| = 8});")!.Title);
        Assert.Contains("Prop(n)", Hover("<body>", "DoAnimation({slotCount = 1}, Pr|op(3), 3, 4, 5, 6);")!.Description);
        Assert.Contains("switches", Hover("<body>", "exec|ute State_1;")!.Description.ToLower().Replace("jumps", "switches"));
        Assert.Contains("state the behaviour starts", Hover("<attribute>", "[StartFr|om(State_0)]")!.Description);
        Assert.Equal("state State_1", Hover("<body>", "execute State_|1;")!.Title);
        Assert.Equal("Value of Space", Hover("<settings>", "Space = WORLD_S|PACE;")!.Description);
        Assert.StartsWith("Motion = ", Hover("<settings>", "Mot|ion = NO_MOTION;")!.Title);
        Assert.Null(Hover("<body>", "// DoAni|mation"));
        Assert.Null(Hover("<body>", "DoAnimation(1|2, 2, 3, 4, 5, 6);"));
    }

    [Fact]
    public void CompletionReplacesTheWordBeingTyped()
    {
        var (script, offset) = At("<body>", "Des|");

        var result = AgentLabCompletion.GetCompletions(script, offset, ActionDefinitions);

        Assert.Equal(offset - 3, result.StartOffset);
    }

    [Fact]
    public void ExecuteSuggestsTheBehavioursStates()
    {
        var items = Complete("<body>", "execute |");

        Assert.Equal(["State_0", "State_1"], Texts(items));
        Assert.All(items, item => Assert.Equal(AgentLabCompletionKind.State, item.Kind));
    }

    [Fact]
    public void IfSuggestsConditions()
    {
        var items = Complete("<state>", "if |");

        Assert.Contains(items, item => item is { Text: "Else", Kind: AgentLabCompletionKind.Condition, Description: "condition Else()" });
        Assert.Contains(items, item => item is { Text: "HeadLookingAtFocus", Description: "condition HeadLookingAtFocus(int headExitPoint)" });
        // Old names and what the game has no class for aren't offered
        Assert.DoesNotContain(items, item => item.Text is "TouchingTerrain" or "HitUnloadedZone");
        Assert.DoesNotContain(items, item => item.Kind == AgentLabCompletionKind.Action);
    }

    [Fact]
    public void StateSuggestsIf()
    {
        Assert.Equal(["if", "else", "completion"], Texts(Complete("<state>", "|")));
    }

    [Fact]
    public void BehaviourSuggestsItsBlocks()
    {
        Assert.Equal(["state", "packet", "const", "starter"], Texts(Complete("<behaviour>", "|")));
    }

    [Fact]
    public void AttributesDependOnWhatTheyAreFor()
    {
        Assert.Equal(["Interrupting", "UseObjectSlot", "ControlPacket"], Texts(Complete("<attribute>", "[|")));

        var topLevel = AgentLabCompletion.GetCompletions("[", 1, ActionDefinitions).Items;
        Assert.Equal(["StartFrom", "Priority", "GraphPriority", "GlobalIndex", "InstanceType"], Texts(topLevel));
    }

    [Fact]
    public void AttributeValuesAreSuggested()
    {
        Assert.Equal(["Packet_0"], Texts(Complete("<attribute>", "[ControlPacket(|")));
        Assert.Contains("State_1", Texts(Complete("<attribute>", "[StartFrom(|")));
        Assert.All(Complete("<attribute>", "[UseObjectSlot(|"), item => Assert.Equal(AgentLabCompletionKind.EnumValue, item.Kind));
        Assert.NotEmpty(Complete("<attribute>", "[UseObjectSlot(|"));
    }

    // An object slot's name says what starts the slot, an old name which slot it is now; completion offers the slots' own names
    [Fact]
    public void ObjectSlotNamesSayWhatStartsTheSlot()
    {
        Assert.StartsWith("Object slot 3: walked into by a playable character", Hover("<attribute>", "[UseObjectSlot(OnTou|ch)]")!.Description);
        Assert.StartsWith("The old name of Slot_9, which scripts write now, object slot 9: nothing", Hover("<attribute>", "[UseObjectSlot(OnPhysics|Collision)]")!.Description);
        Assert.StartsWith("Object slot 12: the type's own event", Hover("<attribute>", "[UseObjectSlot(Slot_|12)]")!.Description);

        var slots = Texts(Complete("<attribute>", "[UseObjectSlot(|"));
        Assert.Contains("Slot_9", slots);
        Assert.Contains("OnGettingThrownAttacked", slots);
        Assert.DoesNotContain("OnUnknownCollision", slots);
    }

    // Slot_93 was missing, so every slot past it went by the number after its own
    [Fact]
    public void ASlotsNumberIsTheOneInItsName()
    {
        var numbered = Enum.GetValues<ITwinBehaviourState.ObjectBehaviourSlots>().Where(slot => slot.ToString().StartsWith("Slot_")).ToList();

        Assert.All(numbered, slot => Assert.Equal($"Slot_{(int)slot}", slot.ToString()));
        Assert.Equal(110, (int)numbered[^1]);
    }

    // execute and [StartFrom] name states, [ControlPacket] names packets: such a name leads to its declaration
    [Fact]
    public void NamedStatesAndPacketsLeadToTheirDeclarations()
    {
        var script = Behaviour.Replace("<attribute>", "[ControlPacket(Packet_0)]").Replace("<body>", "execute State_1;");
        foreach (var marker in new[] { "<settings>", "<data>", "<assigner>", "<state>", "<behaviour>" })
        {
            script = script.Replace(marker, string.Empty);
        }

        AgentLabDeclaration? At(string text, int into = 2) => AgentLabCompletion.GetDeclaration(script, script.IndexOf(text, StringComparison.Ordinal) + into);

        var executed = At("State_1;")!;
        Assert.Equal(("state", "State_1"), (executed.Keyword, executed.Name));
        Assert.Equal(script.IndexOf("state State_1", StringComparison.Ordinal) + "state ".Length, executed.Start);
        Assert.Equal("State_1", script[executed.Start..executed.End]);
        Assert.Equal(script.IndexOf("state State_0", StringComparison.Ordinal) + "state ".Length, At("State_0)]")!.Start);
        var packet = At("Packet_0)]")!;
        Assert.Equal(("packet", script.IndexOf("packet Packet_0", StringComparison.Ordinal) + "packet ".Length), (packet.Keyword, packet.Start));

        // The declarations themselves, other words and names nothing declares lead nowhere
        Assert.Null(At("State_1()"));
        Assert.Null(At("Packet_0 {"));
        Assert.Null(At("Else(0)"));
        Assert.Null(At("execute", 3));
        var undeclared = script.Replace("execute State_1;", "execute Nowhere;");
        Assert.Null(AgentLabCompletion.GetDeclaration(undeclared, undeclared.IndexOf("Nowhere", StringComparison.Ordinal) + 1));
        var commented = script.Replace("execute State_1;", "// execute State_1;");
        Assert.Null(AgentLabCompletion.GetDeclaration(commented, commented.IndexOf("State_1;", StringComparison.Ordinal) + 1));
    }

    [Fact]
    public void AttributeAfterItsClosingBracketIsDone()
    {
        Assert.Equal(["state", "packet", "const", "starter"], Texts(Complete("<attribute>", "[UseObjectSlot(OnSpawn)] |")));
    }

    [Fact]
    public void SettingsSuggestNamesAndTheirValues()
    {
        var names = Texts(Complete("<settings>", "|"));
        Assert.Contains("Motion", names);
        Assert.Contains("Translates", names);
        Assert.DoesNotContain("Delay", names);
        Assert.DoesNotContain("AssignType", names);

        Assert.Contains("NO_MOTION", Texts(Complete("<settings>", "Motion = |")));
        Assert.Equal(["true", "false"], Texts(Complete("<settings>", "Translates = |")));
    }

    [Fact]
    public void DataSuggestsNamesAndInstanceFloats()
    {
        var names = Texts(Complete("<data>", "|"));
        Assert.Contains("Delay", names);
        Assert.DoesNotContain("Translates", names);

        var values = Texts(Complete("<data>", "Delay = |"));
        Assert.Contains("InstanceFloat", values);
        Assert.Contains("Speed", values);
    }

    [Fact]
    public void AssignerSuggestsStarterSettings()
    {
        var names = Texts(Complete("<assigner>", "|"));
        Assert.Contains("AssignType", names);
        Assert.Contains("RefListIndex", names);
        Assert.DoesNotContain("GlobalObjectId", names);

        Assert.Contains("ME", Texts(Complete("<assigner>", "AssignType = |")));
    }

    [Fact]
    public void CallParametersSuggestConstants()
    {
        var items = Texts(Complete("<body>", "DestroyMe(|"));

        Assert.Contains("Speed", items);
        Assert.DoesNotContain("DestroyMe", items);
    }

    [Theory]
    [InlineData("// DestroyMe|")]
    [InlineData("DoSound(\"Des|")]
    [InlineData("DestroyMe(12|")]
    [InlineData("SetAgent(InstanceFloat[|")]
    public void NothingIsSuggestedInCommentsStringsAndNumbers(string code)
    {
        Assert.Empty(Complete("<body>", code));
    }

    [Fact]
    public void TopLevelSuggestsBehaviourAndLibrary()
    {
        Assert.Equal(["behaviour", "library"], Texts(AgentLabCompletion.GetCompletions("", 0, ActionDefinitions).Items));
    }

    // Objects' command packs are only commands
    [Fact]
    public void CommandListsSuggestCommands()
    {
        var script = "SetSurface(0x01FF0008);\n";
        var texts = Texts(AgentLabCompletion.GetCompletions(script, script.Length, ActionDefinitions, commandsOnly: true).Items);

        Assert.Contains("SetShadow", texts);
        Assert.DoesNotContain("behaviour", texts);
        Assert.DoesNotContain("library", texts);
    }

    [Fact]
    public void SignatureTracksTheCurrentParameter()
    {
        var (script, offset) = At("<body>", "DoAnimation(1, (2 + 3), |");

        var signature = AgentLabCompletion.GetSignature(script, offset, ActionDefinitions);

        Assert.NotNull(signature);
        Assert.Equal("DoAnimation", signature.Name);
        Assert.Equal(AgentLabCompletionKind.Action, signature.Kind);
        Assert.Equal(6, signature.Parameters.Count);
        Assert.Equal(2, signature.CurrentParameter);
    }

    [Fact]
    public void ConditionsHaveSignatures()
    {
        var (script, offset) = At("<state>", "if HeadLookingAtFocus(|");

        var signature = AgentLabCompletion.GetSignature(script, offset, ActionDefinitions);

        Assert.Equal(("HeadLookingAtFocus", AgentLabCompletionKind.Condition, 0), (signature!.Name, signature.Kind, signature.CurrentParameter));
        Assert.Equal(["int headExitPoint"], signature.Parameters);
        // A condition that never reads its parameter has none
        var (elseScript, elseOffset) = At("<state>", "if Else(|");
        Assert.Empty(AgentLabCompletion.GetSignature(elseScript, elseOffset, ActionDefinitions)!.Parameters);
    }

    // Signatures leave out what the game never reads, like scripts do
    [Fact]
    public void SignaturesHaveTheParametersTheGameReads()
    {
        var (script, offset) = At("<body>", "DoSound({}, {}, {}, {}, {}, 1, |");

        var signature = AgentLabCompletion.GetSignature(script, offset, ActionDefinitions)!;

        Assert.Equal(13, signature.Parameters.Count);
        Assert.Equal("float pitch", signature.Parameters[signature.CurrentParameter]);
        Assert.DoesNotContain(signature.Parameters, parameter => parameter.Contains("unused"));
    }

    // Hovering a command says what it does as the decompilation has it, an old name what it's called now
    [Fact]
    public void HoverSaysWhatCommandsDo()
    {
        Assert.Contains("The surface of the instance's hulls", Hover("<body>", "SetSurf|ace({surface = 1});")!.Description);
        Assert.Contains("The old name of AttachFocusObject3", Hover("<body>", "AttachLinked|Object({}, 0, 0, 0, 0, 0, 0, 0);")!.Description);
        Assert.Contains("The game has no such command", Hover("<body>", "MakeIn|ert();")!.Description);
    }

    [Fact]
    public void NoSignatureOutsideOfCalls()
    {
        var (script, offset) = At("<body>", "DestroyMe(2); |");

        Assert.Null(AgentLabCompletion.GetSignature(script, offset, ActionDefinitions));
    }

    // A state's parentheses take the behaviour it runs, which only the editor knows
    [Fact]
    public void StatesSuggestTheBehavioursTheyCanRun()
    {
        var behaviours = new[]
        {
            new AgentLabCompletionItem("COM_A", AgentLabCompletionKind.Behaviour, "behaviour COM_A"),
            new AgentLabCompletionItem("COM_B", AgentLabCompletionKind.Behaviour, "behaviour COM_B")
        };
        IEnumerable<AgentLabCompletionItem> References(AgentLabReferenceKind kind) => kind == AgentLabReferenceKind.Behaviour ? behaviours : [];
        var (script, offset) = At("<behaviour>", "state State_2(|");
        Assert.Equal(["COM_A", "COM_B"], Texts(AgentLabCompletion.GetCompletions(script, offset, ActionDefinitions, false, References).Items));
        (script, offset) = At("<behaviour>", "state State_2(COM|");
        Assert.Equal(["COM_A", "COM_B"], Texts(AgentLabCompletion.GetCompletions(script, offset, ActionDefinitions, false, References).Items));
        Assert.Empty(Complete("<behaviour>", "state State_2(|"));
        var body = At("<body>", "DestroyMe(|");
        Assert.DoesNotContain("COM_A", Texts(AgentLabCompletion.GetCompletions(body.Script, body.Offset, ActionDefinitions, false, References).Items));
    }

    [Fact]
    public void StatesBehaviourIsFoundUnderThePointer()
    {
        var (script, offset) = At("<behaviour>", "state State_2(COM_|A) {\n   }");
        var reference = AgentLabCompletion.GetReference(script, offset, ActionDefinitions)!;
        Assert.Equal((AgentLabReferenceKind.Behaviour, "COM_A"), (reference.Kind, reference.Reference));
        Assert.True(reference.IsName);
        Assert.Equal("COM_A", script.Substring(reference.Start, reference.End - reference.Start));
        var hover = AgentLabCompletion.GetHover(script, offset, ActionDefinitions)!;
        Assert.Equal("behaviour COM_A", hover.Title);
        Assert.Equal(AgentLabReferenceKind.Behaviour, hover.Reference!.Kind);

        (script, offset) = At("<behaviour>", "state State_2(\"res://Global PS2/Beha|viourGraph/COM_A\") {\n   }");
        reference = AgentLabCompletion.GetReference(script, offset, ActionDefinitions)!;
        Assert.Equal("res://Global PS2/BehaviourGraph/COM_A", reference.Reference);
        Assert.False(reference.IsName);
        Assert.Equal(reference.Reference, script.Substring(reference.Start, reference.End - reference.Start));
        Assert.Equal(reference.Reference, AgentLabCompletion.GetHover(script, offset, ActionDefinitions)!.Title);

        var execute = At("<body>", "execute Sta|te_1;");
        Assert.Null(AgentLabCompletion.GetReference(execute.Script, execute.Offset, ActionDefinitions));
        var name = At("<behaviour>", "state Sta|te_2(COM_A) {\n   }");
        Assert.Null(AgentLabCompletion.GetReference(name.Script, name.Offset, ActionDefinitions));
        Assert.Null(AgentLabCompletion.GetHover(name.Script, name.Offset, ActionDefinitions)!.Reference);
    }

    // What the references design's places take (R4): the editor's references of the place's kind, then none and any where it has them
    private static (List<AgentLabCompletionItem> Items, List<AgentLabReferenceKind> Asked) CompleteReferences(string marker, string code)
    {
        var (script, offset) = At(marker, code);
        var asked = new List<AgentLabReferenceKind>();
        var items = AgentLabCompletion.GetCompletions(script, offset, ActionDefinitions, false, kind =>
        {
            asked.Add(kind);
            return [new AgentLabCompletionItem($"REF_{kind}", AgentLabCompletion.CompletionKindOf(kind), $"a {kind}")];
        }).Items.ToList();
        return (items, asked);
    }

    // A field, a whole word and a condition's parameter of each kind, and a state's child
    [Theory]
    [InlineData("<body>", "SendUserMessage({}, {object = |", AgentLabReferenceKind.Object, "none")]
    [InlineData("<body>", "SendUserMessage({}, {byIndex = true, object = O|", AgentLabReferenceKind.Object, "none")]
    [InlineData("<body>", "BroadcastUserMessage({}, 1.0, 0, 0, 0, 0, {id = |", AgentLabReferenceKind.Object, "any")]
    [InlineData("<body>", "BecomeSticky(0, 1.0, {object = |", AgentLabReferenceKind.Object, "any")]
    [InlineData("<body>", "SpawnResidentAgent(0, 0, 0, 0, 0, {id = |", AgentLabReferenceKind.Object, "")]
    [InlineData("<body>", "AddTrail({}, {}, |", AgentLabReferenceKind.CollisionSurface, "any")]
    [InlineData("<body>", "SetSurface({surface = |", AgentLabReferenceKind.CollisionSurface, "")]
    [InlineData("<body>", "AddTrail({}, {}, any, {system = |", AgentLabReferenceKind.ParticleSystem, "none")]
    [InlineData("<body>", "DoParticle({fromFrame = true, system = |", AgentLabReferenceKind.ParticleSystem, "")]
    [InlineData("<state>", "if FocusActorEquals(|", AgentLabReferenceKind.Object, "")]
    [InlineData("<state>", "if AgentRef2ActorEquals(CR|", AgentLabReferenceKind.Object, "")]
    [InlineData("<behaviour>", "state State_2(|", AgentLabReferenceKind.Behaviour, "")]
    public void ReferencePlacesSuggestTheReferencesOfTheirKind(string marker, string code, AgentLabReferenceKind kind, string specials)
    {
        var (items, asked) = CompleteReferences(marker, code);

        Assert.Equal([kind], asked);
        Assert.Equal([$"REF_{kind}", .. specials.Split(' ', StringSplitOptions.RemoveEmptyEntries)], Texts(items));
        Assert.Equal(AgentLabCompletion.CompletionKindOf(kind), items[0].Kind);
        Assert.All(items.Skip(1), item => Assert.Equal(AgentLabCompletionKind.Keyword, item.Kind));
    }

    [Fact]
    public void NoneAndAnySayWhatTheGameReadsThemAs()
    {
        var (message, _) = CompleteReferences("<body>", "SendUserMessage({}, {object = |");
        Assert.Equal("none = 0xFF, which SendUserMessage reads as nothing", message.Single(item => item.Text == "none").Description);
        var (trail, _) = CompleteReferences("<body>", "AddTrail({}, {}, |");
        Assert.Equal("any = -1, which AddTrail reads as every one", trail.Single(item => item.Text == "any").Description);
        var (sticky, _) = CompleteReferences("<body>", "BecomeSticky(0, 1.0, {object = |");
        Assert.Equal("any = 0, which BecomeSticky reads as every one", sticky.Single(item => item.Text == "any").Description);
        // the same items every time, the editor keeps its rows by them
        Assert.Same(message.Single(item => item.Text == "none"), CompleteReferences("<body>", "SendUserMessage({}, {object = |").Items.Single(item => item.Text == "none"));
    }

    // A reference in parentheses is one, what's after the start of a value is the value's: an expression isn't a reference
    [Fact]
    public void OnlyWhereAValueStartsAreReferencesSuggested()
    {
        Assert.Equal([AgentLabReferenceKind.Object], CompleteReferences("<body>", "SendUserMessage({}, {object = (|").Asked);
        Assert.Equal([AgentLabReferenceKind.CollisionSurface], CompleteReferences("<body>", "AddTrail({}, {}, ((|").Asked);
        Assert.Empty(CompleteReferences("<body>", "SendUserMessage({}, {object = 1 + |").Asked);
        // a state's child is written without parentheses
        Assert.Empty(CompleteReferences("<behaviour>", "state State_2((|").Asked);
        // a field's name, the rest of a packed argument, the whole of a packed parameter
        Assert.Empty(CompleteReferences("<body>", "SendUserMessage({}, {|").Asked);
        Assert.Empty(CompleteReferences("<body>", "SendUserMessage({}, {object = CRATE, |").Asked);
        Assert.Empty(CompleteReferences("<body>", "SendUserMessage({}, |").Asked);
        Assert.Empty(CompleteReferences("<body>", "SendUserMessage({message = |").Asked);
        // what the compiler doesn't bind: a command's old name, an argument past a command's parameters, a condition called as a command
        Assert.Empty(CompleteReferences("<body>", "MessageLinkedObject({}, {object = |").Asked);
        Assert.Empty(CompleteReferences("<body>", "DestroyMe(|").Asked);
        Assert.Empty(CompleteReferences("<body>", "FocusActorEquals(|").Asked);
        Assert.Empty(CompleteReferences("<body>", "// SendUserMessage({}, {object = |").Asked);
    }

    // The field whose value the caret is in decides what's suggested there: a bool's true and false, a number's consts
    [Fact]
    public void AFieldsValueIsSuggestedByTheField()
    {
        Assert.Equal(["true", "false"], Texts(Complete("<body>", "SendUserMessage({}, {byIndex = |")));
        Assert.Equal(["Speed"], Texts(Complete("<body>", "SendUserMessage({message = |")));
        Assert.Equal(["Speed"], Texts(Complete("<body>", "SendUserMessage({message = 1, recipient = |")));
        // a field's name after a comma, the ones given left out
        var names = Texts(Complete("<body>", "SendUserMessage({}, {object = CRATE, |"));
        Assert.Contains("byIndex", names);
        Assert.DoesNotContain("object", names);
        // the behaviours-only completion offers none where an object is referred to
        Assert.Equal(["none"], Texts(Complete("<body>", "SendUserMessage({}, {object = |")));
    }

    [Fact]
    public void SignaturesShowWhatTheParametersReferTo()
    {
        var (spawn, spawnAt) = At("<body>", "SpawnResidentAgent(0, 0, 0, 0, 0, {designator = 1, id = |");
        var signature = AgentLabCompletion.GetSignature(spawn, spawnAt, ActionDefinitions)!;
        Assert.Equal("object {int<object, spawns> id, designator, nearDistance}", signature.Parameters[5]);
        Assert.Equal((5, "id", "int<object, spawns> id"), (signature.CurrentParameter, signature.CurrentField, signature.CurrentFieldText));
        Assert.Equal("<object, spawns>", signature.CurrentReference!.ToString());

        var (message, messageAt) = At("<body>", "SendUserMessage({}, {byIndex = |");
        var messageSignature = AgentLabCompletion.GetSignature(message, messageAt, ActionDefinitions)!;
        Assert.Equal(("byIndex", "bool byIndex", (AgentLabReferenceSpec?)null), (messageSignature.CurrentField, messageSignature.CurrentFieldText, messageSignature.CurrentReference));
        Assert.StartsWith("flags {int<object, none = 0xFF> object, byIndex, ", messageSignature.Parameters[1]);
        // at a field's name, and outside braces, there's no field
        var (name, nameAt) = At("<body>", "SendUserMessage({}, {by|");
        Assert.Null(AgentLabCompletion.GetSignature(name, nameAt, ActionDefinitions)!.CurrentField);
        var (plain, plainAt) = At("<body>", "AddTrail({}, {}, |");
        var trail = AgentLabCompletion.GetSignature(plain, plainAt, ActionDefinitions)!;
        Assert.Equal(("int<surface, any = -1> surface", (string?)null, "<surface, any = -1>"), (trail.Parameters[2], trail.CurrentField, trail.CurrentReference?.ToString()));

        var (condition, conditionAt) = At("<state>", "if FocusActorEquals(|");
        Assert.Equal(["int<object> objectId"], AgentLabCompletion.GetSignature(condition, conditionAt, ActionDefinitions)!.Parameters);
        Assert.Equal(AgentLabReferenceKind.Object, AgentLabCompletion.GetSignature(condition, conditionAt, ActionDefinitions)!.CurrentReference!.Kind);
        // a packed parameter's braces before a field refer to nothing themselves
        var (packed, packedAt) = At("<body>", "SendUserMessage({}, {|");
        Assert.Null(AgentLabCompletion.GetSignature(packed, packedAt, ActionDefinitions)!.CurrentReference);
        Assert.Contains(Complete("<state>", "if |"), item => item is { Text: "FocusActorEquals", Description: "condition FocusActorEquals(int<object> objectId)" });
    }

    private static AgentLabReference? Reference(string marker, string code, string? definitions = ActionDefinitions)
    {
        var (script, offset) = At(marker, code);
        return AgentLabCompletion.GetReference(script, offset, definitions);
    }

    // The reference under the caret, whatever it's written as, and the place it's in: the text before is scanned, what's after only
    // has to end the value
    [Fact]
    public void ReferencesAreFoundWhereverTheyAreWritten()
    {
        var (script, offset) = At("<body>", "SendUserMessage({message = 3}, {byIndex = true, object = CRA|TE}, 0, 0);");
        var name = AgentLabCompletion.GetReference(script, offset, ActionDefinitions)!;
        Assert.Equal((AgentLabReferenceKind.Object, AgentLabReferenceForm.Name, "CRATE", true, false, (long?)null),
            (name.Kind, name.Form, name.Reference, name.IsName, name.IsUri, name.Value));
        Assert.Equal(("SendUserMessage", "flags", "object", "field object of flags of SendUserMessage"), (name.Owner, name.Parameter, name.Field, name.Place));
        Assert.Equal(("CRATE", "CRATE"), (script[name.Start..name.End], script.Substring(name.Span.Start, name.Span.Length)));
        Assert.Equal(0xFF, name.Spec.None);
        // right after it is still it, like a caret after it
        Assert.Equal("CRATE", AgentLabCompletion.GetReference(script, script.IndexOf("CRATE", StringComparison.Ordinal) + 5, ActionDefinitions)!.Reference);

        var quoted = Reference("<body>", "SendUserMessage({}, {object = 'a cr|ate'}, 0, 0);")!;
        Assert.Equal((AgentLabReferenceForm.String, "a crate", true, false), (quoted.Form, quoted.Reference, quoted.IsName, quoted.IsUri));
        var uri = Reference("<body>", "SendUserMessage({}, {object = \"res://PS2/Game|Object/CRATE\"}, 0, 0);")!;
        Assert.Equal((AgentLabReferenceForm.String, "res://PS2/GameObject/CRATE", false, true), (uri.Form, uri.Reference, uri.IsName, uri.IsUri));
        var hex = Reference("<body>", "SendUserMessage({}, {object = 0x1|2f}, 0, 0);")!;
        Assert.Equal((AgentLabReferenceForm.Number, "0x12F", (long?)0x12F), (hex.Form, hex.Reference, hex.Value));
        var none = Reference("<body>", "SendUserMessage({}, {object = no|ne}, 0, 0);")!;
        Assert.Equal((AgentLabReferenceForm.None, (long?)0xFF), (none.Form, none.Value));
        // a place without any has no value of it
        var any = Reference("<body>", "SpawnResidentAgent(0, 0, 0, 0, 0, {id = an|y}, {}, {});")!;
        Assert.Equal((AgentLabReferenceForm.Any, (long?)null), (any.Form, any.Value));

        // a whole word's number with its sign, in parentheses: the reference covers what the compiler's errors cover
        var (trail, trailAt) = At("<body>", "AddTrail({}, {}, (-|1), {system = (SPARKS)}, {}, {}, {}, {}, {}, 0, 0, 0);");
        var signed = AgentLabCompletion.GetReference(trail, trailAt, ActionDefinitions)!;
        Assert.Equal((AgentLabReferenceKind.CollisionSurface, AgentLabReferenceForm.Number, "-1", (long?)-1, "surface", (string?)null),
            (signed.Kind, signed.Form, signed.Reference, signed.Value, signed.Parameter, signed.Field));
        Assert.Equal(("(-1)", "-1"), (trail.Substring(signed.Span.Start, signed.Span.Length), trail[signed.Start..signed.End]));
        var system = AgentLabCompletion.GetReference(trail, trail.IndexOf("SPARKS", StringComparison.Ordinal), ActionDefinitions)!;
        Assert.Equal((AgentLabReferenceKind.ParticleSystem, "systemAndSounds", "system", "(SPARKS)"),
            (system.Kind, system.Parameter, system.Field, trail.Substring(system.Span.Start, system.Span.Length)));

        var condition = Reference("<state>", "if FocusActorEquals(CRA|TE) > 0.5 {\n      }")!;
        Assert.Equal((AgentLabReferenceKind.Object, "FocusActorEquals", "objectId", (string?)null, "parameter objectId of FocusActorEquals"),
            (condition.Kind, condition.Owner, condition.Parameter, condition.Field, condition.Place));

        var child = Reference("<behaviour>", "state State_2('my gr|aph') {\n   }")!;
        Assert.Equal((AgentLabReferenceKind.Behaviour, AgentLabReferenceForm.String, "my graph", true, "State_2", (string?)null),
            (child.Kind, child.Form, child.Reference, child.IsName, child.Owner, child.Parameter));
        var number = Reference("<behaviour>", "state State_2(1|23) {\n   }")!;
        Assert.Equal((AgentLabReferenceForm.Number, "123", (long?)123), (number.Form, number.Reference, number.Value));
    }

    [Theory]
    [InlineData("<body>", "SendUserMessage({}, {object = CRA|TE + 1}, 0, 0);")]
    [InlineData("<body>", "SendUserMessage({}, {object = 1|.5}, 0, 0);")]
    [InlineData("<body>", "SendUserMessage({}, {object = tr|ue}, 0, 0);")]
    [InlineData("<body>", "SendUserMessage({}, {object = Pr|op(3)}, 0, 0);")]
    [InlineData("<body>", "SendUserMessage({}, {object = \"CRA|")]
    [InlineData("<body>", "SendUserMessage({}, {obj|ect = CRATE}, 0, 0);")]
    [InlineData("<body>", "SendUserMessage({message = CRA|TE}, {}, 0, 0);")]
    [InlineData("<body>", "SendUserMessage({}, CRA|TE, 0, 0);")]
    [InlineData("<body>", "MessageLinkedObject({}, {object = CRA|TE}, 0, 0);")]
    [InlineData("<body>", "// SendUserMessage({}, {object = CRA|TE}, 0, 0);")]
    [InlineData("<body>", "DestroyMe(CRA|TE);")]
    [InlineData("<state>", "if Random(CRA|TE) > 0.5 {\n      }")]
    [InlineData("<behaviour>", "state State_2((COM|_A)) {\n   }")]
    [InlineData("<behaviour>", "state Sta|te_2(COM_A) {\n   }")]
    [InlineData("<behaviour>", "const X = CRA|TE;")]
    public void WhatTheCompilerDoesntTakeForAReferenceIsNone(string marker, string code)
    {
        Assert.Null(Reference(marker, code));
    }

    // Without definitions only a state's child is known to refer to something
    [Fact]
    public void WithoutDefinitionsOnlyChildrenAreReferences()
    {
        Assert.Null(Reference("<body>", "SendUserMessage({}, {object = CRA|TE}, 0, 0);", null));
        Assert.Equal("COM_A", Reference("<behaviour>", "state State_2(COM_|A) {\n   }", null)!.Reference);
        Assert.Null(AgentLabCompletion.GetReference("", 0, null));
    }

    // A state's child of any form, a string in either quotes: right after its closing quote is still the string, past its parenthesis
    // there's none
    [Fact]
    public void AStatesChildIsAReferenceOfEveryForm()
    {
        var (number, numberAt) = At("<behaviour>", "state State_2(1|23) {\n   }");
        Assert.Equal((AgentLabReferenceKind.Behaviour, AgentLabReferenceForm.Number), (AgentLabCompletion.GetReference(number, numberAt, null)!.Kind, AgentLabCompletion.GetReference(number, numberAt, null)!.Form));
        var (single, singleAt) = At("<behaviour>", "state State_2('COM|_A') {\n   }");
        Assert.Equal(("COM_A", true), (AgentLabCompletion.GetReference(single, singleAt, null)!.Reference, AgentLabCompletion.GetReference(single, singleAt, null)!.IsName));
        var (field, fieldAt) = At("<body>", "SendUserMessage({}, {object = CRA|TE}, 0, 0);");
        Assert.Equal(AgentLabReferenceKind.Object, AgentLabCompletion.GetReference(field, fieldAt, ActionDefinitions)!.Kind);
        var (quote, quoteAt) = At("<behaviour>", "state State_2(\"COM_A\"|) {\n   }");
        Assert.Equal("COM_A", AgentLabCompletion.GetReference(quote, quoteAt, null)!.Reference);
        var (after, afterAt) = At("<behaviour>", "state State_2(\"COM_A\")| {\n   }");
        Assert.Null(AgentLabCompletion.GetReference(after, afterAt, null));
    }

    [Fact]
    public void HoverTellsWhatAReferenceIs()
    {
        var name = Hover("<body>", "SendUserMessage({}, {object = CRA|TE}, 0, 0);")!;
        Assert.Equal("object CRATE", name.Title);
        Assert.Equal("Field object of flags of SendUserMessage takes an object's name, a string, a number or none\nnone is 0xFF, which SendUserMessage reads as nothing",
            name.Description);
        Assert.Equal(("CRATE", AgentLabReferenceKind.Object), (name.Reference!.Reference, name.Reference.Kind));

        var none = Hover("<body>", "SendUserMessage({}, {object = no|ne}, 0, 0);")!;
        Assert.Equal(("none", "Field object of flags of SendUserMessage takes none as 0xFF, which SendUserMessage reads as nothing"), (none.Title, none.Description));
        Assert.Equal("Field id of object of SpawnResidentAgent takes no none, it takes an object's name, a string or a number",
            Hover("<body>", "SpawnResidentAgent(0, 0, 0, 0, 0, {id = no|ne}, {}, {});")!.Description);
        Assert.Equal("The child behaviour of state State_2 takes no any, a state without one has empty parentheses",
            Hover("<behaviour>", "state State_2(an|y) {\n   }")!.Description);
        Assert.Equal("collision surface 0x10", Hover("<body>", "SetSurface({surface = 0x1|0});")!.Title);
        Assert.Equal("Parameter surface of AddTrail takes a collision surface's name, a string, a number or any\nany is -1, which AddTrail reads as every one",
            Hover("<body>", "AddTrail({}, {}, SURF|_ICE, {}, {}, {}, {}, {}, {}, 0);")!.Description);
        Assert.Equal("res://PS2/GameObject/CRATE", Hover("<state>", "if FocusActorEquals(\"res://PS2/Game|Object/CRATE\") > 0.5 {\n      }")!.Title);
        Assert.Equal("particle system my sparks", Hover("<body>", "DoParticle({system = 'my spa|rks'}, {}, 0, 0, 0, 0);")!.Title);
        Assert.EndsWith("A slot of a list target.objectCount counts: RequestFocus reads it while its place in the list is below the count",
            Hover("<body>", "RequestFocus(0, 0, 0, 0, {listedObjects0 = CRA|TE}, {}, {}, {objectCount = 1}, {}, 0, 0.0);")!.Description);
        Assert.EndsWith("A slot of the hanging list choice.hangingCount counts too: read while its place there is below that count and target.objectCount isn't 0",
            Hover("<body>", "RequestFocus(0, 0, 0, 0, {}, {}, {listedObjects5 = CRA|TE}, {objectCount = 1}, {hangingCount = 2}, 0, 0.0);")!.Description);

        var child = Hover("<behaviour>", "state State_2(1|2) {\n   }")!;
        Assert.Equal(("behaviour 12", AgentLabReferenceKind.Behaviour, AgentLabReferenceForm.Number), (child.Title, child.Reference!.Kind, child.Reference.Form));
        // a field's name is still the field's
        Assert.StartsWith("int<object, none = 0xFF> object : 16", Hover("<body>", "SendUserMessage({}, {obj|ect = CRATE}, 0, 0);")!.Title);
    }

    // The reference at every offset of a script is the one Find finds there: in what it's written as (its parentheses, sign and quotes,
    // whitespace between them) or right after it, a word spelled like a keyword the lexer reads as an identifier a name; nothing anywhere
    // else (R4 review)
    [Fact]
    public void TheReferenceAtAnOffsetIsTheOneFindFindsThere()
    {
        var script = "behaviour REFS {\n" +
                     "   state S(threshold) {\n" +
                     "      if FocusActorEquals( (GlobalObjectId) ) > 0.5 {\n" +
                     "         SendUserMessage({message = 3}, {object = eof, byIndex = true}, 0, 0);\n" +
                     "         AddTrail({}, {}, ( - 1 ), {system = ((SPARKS))}, {}, {}, {}, {}, {}, " + string.Join(", ", Enumerable.Repeat("0", 17)) + ");\n" +
                     "         SetSurface({surface = 'ice'});\n" +
                     "         SetSurface({surface = \"res://Global PS2/CollisionSurface/SURF_ICE\"});\n" +
                     "         SendUserMessage({}, {object = none}, 0, 0);\n" +
                     "         BroadcastUserMessage({}, 1.0, 0, 0, 0, 0, {id = any});\n" +
                     "         SendUserMessage({}, {object = 0x1f}, 0, 0);\n" +
                     "         SendUserMessage({}, {object = EOF}, 0, 0);\n" +
                     "         SendUserMessage({}, {object = string}, 0, 0);\n" +
                     "      }\n" +
                     "   }\n" +
                     "   state T('my graph') {\n" +
                     "   }\n" +
                     "   state U(12) {\n" +
                     "   }\n" +
                     "}\n";
        var sites = AgentLabReferences.Find(script, ActionDefinitions);
        Assert.Equal(["Behaviour Name threshold", "Object Name GlobalObjectId", "Object Name eof", "CollisionSurface Number -1", "ParticleSystem Name SPARKS",
            "CollisionSurface String ice", "CollisionSurface String res://Global PS2/CollisionSurface/SURF_ICE", "Object None none", "Object Any any",
            "Object Number 0x1F", "Object Name EOF", "Object String string", "Behaviour String my graph", "Behaviour Number 12"],
            sites.Select(site => $"{site.Kind} {site.Form} {site.Text}"));

        for (var offset = 0; offset <= script.Length; offset++)
        {
            var site = sites.FirstOrDefault(site => site.Span.Contains(offset)) ?? sites.FirstOrDefault(site => site.Span.End == offset);
            var reference = AgentLabCompletion.GetReference(script, offset, ActionDefinitions);
            var around = script[Math.Max(0, offset - 12)..offset] + "|" + script[offset..Math.Min(script.Length, offset + 12)];
            Assert.True(site == null ? reference == null : reference != null &&
                (site.Kind, site.Form, site.Text, site.Span, site.Owner, site.Parameter, site.Field) ==
                (reference.Kind, reference.Form, reference.Reference, reference.Span, reference.Owner, reference.Parameter, reference.Field),
                $"At {around}: {site} and {reference}");
        }
    }

    // A reference written in parentheses or with its sign is found on them too, like its span has them: Start, where the sign is, finds it
    [Fact]
    public void AReferencesParenthesesAndSignAreItsOwn()
    {
        var (script, _) = At("<body>", "AddTrail({}, {}, (-1), {system = (SPARKS)}, {}, {}, {}, {}, {}, 0, 0, 0);|");
        var signed = script.IndexOf("(-1)", StringComparison.Ordinal);
        for (var offset = signed; offset <= signed + 4; offset++)
        {
            var reference = AgentLabCompletion.GetReference(script, offset, ActionDefinitions)!;
            Assert.Equal(("-1", "(-1)", "-1"), (reference.Reference, script.Substring(reference.Span.Start, reference.Span.Length), script[reference.Start..reference.End]));
        }

        var system = script.IndexOf("(SPARKS)", StringComparison.Ordinal);
        Assert.Equal(["SPARKS", "SPARKS", "SPARKS", "SPARKS"],
            new[] { system, system + 1, system + 7, system + 8 }.Select(offset => AgentLabCompletion.GetReference(script, offset, ActionDefinitions)?.Reference));
        // past them, and a call's parenthesis, are none of its
        Assert.Null(AgentLabCompletion.GetReference(script, signed - 1, ActionDefinitions));
        Assert.Null(AgentLabCompletion.GetReference(script, signed + 5, ActionDefinitions));
        Assert.Null(AgentLabCompletion.GetReference(script, script.IndexOf("AddTrail(", StringComparison.Ordinal) + 8, ActionDefinitions));
        // a child's parentheses are its state's
        var (child, childAt) = At("<behaviour>", "state State_2|(COM_A) {\n   }");
        Assert.Null(AgentLabCompletion.GetReference(child, childAt, ActionDefinitions));
        Assert.Equal("COM_A", AgentLabCompletion.GetReference(child, childAt + 1, ActionDefinitions)!.Reference);
        Assert.Equal("COM_A", AgentLabCompletion.GetReference(child, childAt + 6, ActionDefinitions)!.Reference);
        Assert.Null(AgentLabCompletion.GetReference(child, childAt + 7, ActionDefinitions));
    }

    // The parser and the binder take a word spelled like a keyword the lexer reads as an identifier for a name, what it reads as a keyword
    // or a token type isn't one (R4 review)
    [Fact]
    public void KeywordsTheLexerReadsAsIdentifiersAreNames()
    {
        var (script, offset) = At("<behaviour>", "state State_2(thres|hold) {\n   }");
        var child = AgentLabCompletion.GetReference(script, offset, ActionDefinitions)!;
        Assert.Equal((AgentLabReferenceKind.Behaviour, AgentLabReferenceForm.Name, "threshold"), (child.Kind, child.Form, child.Reference));
        var hover = AgentLabCompletion.GetHover(script, offset, ActionDefinitions)!;
        Assert.Equal(("behaviour threshold", AgentLabReferenceKind.Behaviour), (hover.Title, hover.Reference!.Kind));

        foreach (var word in new[] { "threshold", "GlobalObjectId", "eof", "EOF", "Eof" })
        {
            var name = Reference("<body>", $"SendUserMessage({{}}, {{object = {word}|}}, 0, 0);")!;
            Assert.Equal((AgentLabReferenceForm.Name, word, true), (name.Form, name.Reference, name.IsName));
        }

        foreach (var word in new[] { "if", "State", "true", "int", "data", "interval" })
        {
            Assert.Null(Reference("<body>", $"SendUserMessage({{}}, {{object = {word}|}}, 0, 0);"));
        }

        // the word string is the lexer's token of strings, the string of its letters to the parser
        var (text, textAt) = At("<body>", "SendUserMessage({}, {object = str|ing}, 0, 0);");
        var quoted = AgentLabCompletion.GetReference(text, textAt, ActionDefinitions)!;
        Assert.Equal((AgentLabReferenceForm.String, "string", true, "string"), (quoted.Form, quoted.Reference, quoted.IsName, text[quoted.Start..quoted.End]));
    }

    // none and any are shown as the definitions write them, in the signature, the suggestions and the hover alike (R4 review)
    [Fact]
    public void NoneAndAnyAreShownAsTheDefinitionsWriteThem()
    {
        var actions = AgentLabDefinitionFiles.ReadText(ActionDefinitions);
        Assert.Contains("int<object, none = 0xFF> object : 16", actions);
        var definitions = AgentLabDefinitionFiles.Register(actions.Replace("int<object, none = 0xFF> object : 16", "int<object, none = 255> object : 16"),
            AgentLabDefinitionFiles.ReadText("ConditionDefinitions.lab"));
        var (script, offset) = At("<body>", "SendUserMessage({}, {object = |none}, 0, 0);");

        Assert.StartsWith("flags {int<object, none = 255> object, ", AgentLabCompletion.GetSignature(script, offset, definitions)!.Parameters[1]);
        var none = AgentLabCompletion.GetCompletions(script, offset, definitions, false, _ => []).Items.Single(item => item.Text == "none");
        Assert.Equal("none = 255, which SendUserMessage reads as nothing", none.Description);
        Assert.Equal("Field object of flags of SendUserMessage takes none as 255, which SendUserMessage reads as nothing",
            AgentLabCompletion.GetHover(script, offset, definitions)!.Description);
        var (name, nameAt) = At("<body>", "SendUserMessage({}, {object = CRA|TE}, 0, 0);");
        Assert.EndsWith("\nnone is 255, which SendUserMessage reads as nothing", AgentLabCompletion.GetHover(name, nameAt, definitions)!.Description);
        // the embedded definitions write it in hex
        Assert.Equal("none = 0xFF, which SendUserMessage reads as nothing",
            AgentLabCompletion.GetCompletions(script, offset, ActionDefinitions, false, _ => []).Items.Single(item => item.Text == "none").Description);
    }

    [Fact]
    public void SuggestionsInsertTheirTextUnlessTheyHaveTheirOwn()
    {
        Assert.Equal("CRATE", new AgentLabCompletionItem("CRATE", AgentLabCompletionKind.Object, "object CRATE").InsertText);
        var quoted = new AgentLabCompletionItem("a crate", AgentLabCompletionKind.Object, "object a crate", AgentLabFormat.Reference("a crate"));
        Assert.Equal(("a crate", "\"a crate\""), (quoted.Text, quoted.InsertText));
        Assert.Equal("none", new AgentLabCompletionItem("none", AgentLabCompletionKind.Keyword, "none", null).InsertText);
        Assert.Equal([AgentLabCompletionKind.Behaviour, AgentLabCompletionKind.Object, AgentLabCompletionKind.CollisionSurface, AgentLabCompletionKind.ParticleSystem,
            AgentLabCompletionKind.Cutscene],
            Enum.GetValues<AgentLabReferenceKind>().Select(AgentLabCompletion.CompletionKindOf));
    }
}
