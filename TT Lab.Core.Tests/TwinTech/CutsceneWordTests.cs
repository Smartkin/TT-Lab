using Twinsanity.AgentLab;
using Twinsanity.AgentLab.AgentLabObjectDescs.PS2;
using Twinsanity.AgentLab.AgentLabObjectDescs.Xbox;
using Twinsanity.AgentLab.Resolvers.Compiler;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.Xbox.Items.RMX.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using CompilerGraphResolver = Twinsanity.AgentLab.Resolvers.Compiler.DefaultGraphResolver;

namespace TT_Lab.Tests.TwinTech;

// QueueObjectVideo's word (the shared contract of 2026-11-27): the cutscene's number and its music packed with bit 24, the game TT Lab
// patches reading it, a word without bit 24 the retail game's number. Scripts name the cutscene, the `cutscene` reference
public class CutsceneWordTests
{
    [Fact]
    public void TheWordHoldsTheNumberAndTheMusicWhereThePatchReadsThem()
    {
        var word = new TwinCutsceneWord { Number = 7, Track = 33, Loops = true, PausesLevelMusic = true }.Pack();

        Assert.Equal(7 | 33 << 10 | 1 << 21 | 1 << 23 | 1 << 24, word);
        Assert.Equal(999 | 1 << 20 | 1 << 22 | 1 << 24, new TwinCutsceneWord { Number = 999, Track = null, PlaysOn = true }.Pack());
        Assert.Equal(1 << 24 | 0x3FF << 10, new TwinCutsceneWord { Number = 0, Track = 0x3FF }.Pack());
        Assert.Throws<InvalidOperationException>(() => new TwinCutsceneWord { Number = 1000 }.Pack());
        Assert.Throws<InvalidOperationException>(() => new TwinCutsceneWord { Number = 1, Track = 0x400 }.Pack());
        // The retail game's word is its number
        Assert.Equal(12, new TwinCutsceneWord { Number = 12, IsTtLabs = false }.Pack());
    }

    [Theory]
    [InlineData(0, 0, false, false, false)]
    [InlineData(999, 1023, true, true, true)]
    [InlineData(5, null, false, true, false)]
    [InlineData(5, 1, true, false, true)]
    public void AWordDecodesToWhatItWasPackedOf(int number, int? track, bool loops, bool playsOn, bool paused)
    {
        var packed = new TwinCutsceneWord { Number = number, Track = track, Loops = loops, PlaysOn = playsOn, PausesLevelMusic = paused }.Pack();

        var word = TwinCutsceneWord.Decode(packed);

        Assert.Equal((number, track, loops, playsOn, paused, true, 0), (word.Number, word.Track, word.Loops, word.PlaysOn, word.PausesLevelMusic, word.IsTtLabs, word.UnknownBits));
        Assert.Equal(packed, word.Pack());
        Assert.Equal(number, TwinCutsceneWord.NumberOf(packed));
    }

    [Fact]
    public void AWordWithoutBit24IsTheRetailGamesNumber()
    {
        var retail = TwinCutsceneWord.Decode(0x123456);

        Assert.Equal((0x123456, (int?)1, false, false, false, false), (retail.Number, retail.Track, retail.Loops, retail.PlaysOn, retail.PausesLevelMusic, retail.IsTtLabs));
        Assert.Equal(0x123456, retail.Pack());
        Assert.Equal(12, TwinCutsceneWord.NumberOf(12));
        // Bits past 24 of a TT Lab word come back as they were
        var odd = TwinCutsceneWord.Decode(unchecked((int)0x81000005));
        Assert.Equal((5, unchecked((int)0x80000000)), (odd.Number, odd.UnknownBits));
        Assert.Equal(unchecked((int)0x81000005), odd.Pack());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScriptsNameTheCutsceneAndCompileToItsWord(bool xbox)
    {
        var word = new TwinCutsceneWord { Number = 3, Track = 12, Loops = true }.Pack();
        var table = new TableReferenceResolver().Add(AgentLabReferenceKind.Cutscene, "BEACH_INTRO", word, "res://Mod/Cutscene/BEACH_INTRO");
        var options = Options(xbox);
        options.Resolver = new DefaultCompilerResolver(new CompilerGraphResolver(), table);

        var result = AgentLabCompiler.CompileCommands("QueueObjectVideo(BEACH_INTRO);\nQueueObjectVideo(\"res://Mod/Cutscene/BEACH_INTRO\");\nQueueObjectVideo(4);\n", options);

        Assert.False(result.CompilerStatus.IsError, result.CompilerStatus.Message);
        var commands = result.Get<ITwinBehaviourCommandPack>().Commands;
        Assert.Equal([(uint)word, (uint)word, 4u], commands.Select(command => command.Arguments[0]));
        Assert.All(commands, command => Assert.Equal(180, command.CommandIndex));

        var missing = AgentLabCompiler.CheckCommands("QueueObjectVideo(NOT_A_CUTSCENE);", xbox ? "ActionDefinitionsXbox.lab" : "ActionDefinitionsPs2.lab", table);
        Assert.True(missing.IsError);
        Assert.Contains("NOT_A_CUTSCENE isn't a cutscene", missing.Message);
    }

    // TT Lab's word and the retail game's number are both asked the name of by their whole word, the resolver decodes it
    [Fact]
    public void TheCutscenesWordDecompilesToItsName()
    {
        var word = new TwinCutsceneWord { Number = 3, Track = null }.Pack();
        var pack = new PS2BehaviourCommandPack();
        pack.Commands.Add(new PS2BehaviourCommand { CommandIndex = 180, Arguments = [(uint)word, 0] });
        pack.Commands.Add(new PS2BehaviourCommand { CommandIndex = 180, Arguments = [3, 0] });
        pack.Commands.Add(new PS2BehaviourCommand { CommandIndex = 180, Arguments = [8, 0] });
        var names = new TableReferenceNames().Add(AgentLabReferenceKind.Cutscene, word, "BEACH_INTRO").Add(AgentLabReferenceKind.Cutscene, 3, "BEACH_INTRO");

        var script = AgentLabDecompiler.Decompile(pack, names);

        Assert.Equal(["QueueObjectVideo(BEACH_INTRO);", "QueueObjectVideo(BEACH_INTRO);", "QueueObjectVideo(8);"], script.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()));
        Assert.Equal([(AgentLabReferenceKind.Cutscene, 8L)], names.Unresolved);
    }

    [Fact]
    public void TheReferenceIsTheDefinitionsCutscene()
    {
        foreach (var defs in new[] { PS2BehaviourGraph.GetAgentLabDefs(), XboxBehaviourGraph.GetAgentLabDefs() })
        {
            var spec = defs.CommandMap["180"].GetReference(0).ToSpec();
            Assert.Equal((AgentLabReferenceKind.Cutscene, (long?)null, (long?)null, 0xFFFFFFFFu, "<cutscene>"), (spec.Kind, spec.None, spec.Any, spec.Mask, spec.ToString()));
        }

        Assert.Equal("cutscene", AgentLabReferenceSpec.KindName(AgentLabReferenceKind.Cutscene));
        Assert.True(AgentLabReferenceSpec.TryParseKind("cutscene", out var kind) && kind == AgentLabReferenceKind.Cutscene);
        Assert.Equal(AgentLabCompletionKind.Cutscene, AgentLabCompletion.CompletionKindOf(AgentLabReferenceKind.Cutscene));
    }

    private static AgentLabCompiler.CompilerOptions Options(bool xbox) => xbox
        ? new AgentLabCompiler.CompilerOptions { Command = new XboxCommandDesc(), CommandPack = new XboxCommandPackDesc(), ActionDefinitionsFile = "ActionDefinitionsXbox.lab" }
        : new AgentLabCompiler.CompilerOptions { Command = new PS2CommandDesc(), CommandPack = new PS2CommandPackDesc(), ActionDefinitionsFile = "ActionDefinitionsPs2.lab" };
}
