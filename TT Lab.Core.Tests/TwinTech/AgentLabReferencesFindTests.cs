using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Tests.TwinTech;

// The references a script writes, found the way the compiler binds them (R4's AgentLabReferences.Find), and what it finds of scripts that
// are broken: what doesn't parse has none and says why, what the compiler wouldn't bind isn't one, nothing throws
public class AgentLabReferencesFindTests
{
    private const string Definitions = "ActionDefinitionsPs2.lab";

    private static string Behaviour(string commands, string child = "COM_CHILD") =>
        $"behaviour TEST {{\n   state S({child}) {{\n      if FocusActorEquals(CRATE) > 0.5 {{\n         {commands}\n      }}\n   }}\n}}\n";

    private static List<string> Found(string script, bool commandsOnly = false, string? definitions = Definitions) =>
        AgentLabReferences.Find(script, definitions!, commandsOnly).Select(site => $"{site.Kind} {site.Form} {site.Text} {site.Owner}.{site.Parameter}.{site.Field}").ToList();

    [Fact]
    public void EveryReferenceIsFoundInItsOrder()
    {
        var script = Behaviour("SendUserMessage({message = 3}, {object = none}, 0, 0);\n         SetSurface({surface = 3});", "\"res://PS2/BehaviourGraph/COM_X\"");

        var sites = AgentLabReferences.Find(script, Definitions);

        Assert.Equal(["Behaviour String res://PS2/BehaviourGraph/COM_X S..", "Object Name CRATE FocusActorEquals.objectId.", "Object None none SendUserMessage.flags.object",
            "CollisionSurface Number 3 SetSurface.request.surface"], Found(script));
        Assert.Equal(["\"res://PS2/BehaviourGraph/COM_X\"", "CRATE", "none", "3"], sites.Select(site => script.Substring(site.Span.Start, site.Span.Length)));
        Assert.Equal([false, true, false, false], sites.Select(site => site.IsName));
        Assert.True(sites[0].IsUri);
        Assert.Equal(0xFF, sites[2].Spec.None);
        Assert.Throws<NotSupportedException>(() => ((IList<AgentLabReferenceSite>)sites).RemoveAt(0));
    }

    // An object's command pack is a list of commands, a behaviour isn't one
    [Fact]
    public void CommandListsAreFoundLikeObjectsPacks()
    {
        const string pack = "BroadcastUserMessage({}, 1.0, 0, 0, 0, 0, {id = any});\nSetSurface({surface = 'ice'});\n";

        Assert.Equal(["Object Any any BroadcastUserMessage.id.id", "CollisionSurface String ice SetSurface.request.surface"], Found(pack, true));
        Assert.Equal(Found(pack, true), Found(pack));
        var behaviour = Behaviour("SetSurface({surface = 3});");
        Assert.Empty(AgentLabReferences.Find(behaviour, Definitions, true, out var error));
        Assert.Contains("Only commands can be written here", error!.Message);
        // no commands at all are a list of none
        Assert.Empty(AgentLabReferences.Find("", Definitions, true, out var none));
        Assert.Null(none);
    }

    // The error of a list of commands that doesn't parse is the check of commands' (R4 review): read as a script, a behaviour parses
    [Theory]
    [InlineData("behaviour TEST {\n   state S(COM_A) {\n   }\n}\n")]
    [InlineData("SetSurface({surface = 'ice'});\nBecomeSticky(")]
    [InlineData("SetSurface({surface = 'ice'})")]
    [InlineData("SetSurface({surface = @});")]
    public void CommandListsThatDontParseHaveTheChecksError(string script)
    {
        Assert.Empty(AgentLabReferences.Find(script, Definitions, true, out var error));

        var expected = AgentLabCompiler.DiagnoseCommands(script, Definitions).SyntaxError!;
        Assert.Equal((expected.Message, expected.Offset, expected.Length), (error!.Message, error.Offset, error.Length));
        Assert.Equal(script.StartsWith("behaviour", StringComparison.Ordinal), AgentLabScript.Parse(script, Definitions).Error == null);
    }

    // A script that doesn't parse has no references and the error its parse stopped at, the script model's
    [Theory]
    [InlineData("behaviour TEST {\n   state S(COM_A) {\n      if FocusActorEquals(CRATE) > 0.5 {\n")]
    [InlineData("behaviour TEST {\n   state S(COM_A) {\n      if FocusActorEquals(CRATE) >= 0.5 {\n      }\n   }\n}\n")]
    [InlineData("behaviour TEST {\n   state S(COM_A) {\n      else {\n         SendUserMessage({}, {object = @}, 0, 0);\n      }\n   }\n}\n")]
    [InlineData("behaviour TEST {\n   state S(-5) {\n   }\n}\n")]
    [InlineData("SetSurface({surface = 'ice'});\nBecomeSticky(")]
    [InlineData("SetSurface({surface = 'ice'})")]
    public void ScriptsThatDontParseHaveNone(string script)
    {
        var sites = AgentLabReferences.Find(script, Definitions, false, out var error);

        Assert.Empty(sites);
        var expected = AgentLabScript.Parse(script, Definitions).Error!;
        Assert.Equal((expected.Message, expected.Offset, expected.Length), (error!.Message, error.Offset, error.Length));
    }

    // The binder leaves what the check refuses to the check: a command or condition of an old name or one the definitions don't have, a
    // command given another count of arguments, a value that can't be a reference. A name is one whatever it names, a script's const too
    [Fact]
    public void WhatTheCompilerDoesntBindIsNoReference()
    {
        var script = "behaviour TEST {\n   const SPEED = 2;\n   state S(COM_A) {\n      if AgentRef2ActorEquals((1 + 2)) > 0.5 {\n" +
                     "         MessageLinkedObject({}, {object = OLD}, 0, 0);\n" +
                     "         Foo({object = NOWHERE});\n" +
                     "         SetSurface({surface = COUNTED}, 2);\n" +
                     "         SendUserMessage({}, {object = 1.5}, 0, 0);\n" +
                     "         SendUserMessage({}, {object = true}, 0, 0);\n" +
                     "         SendUserMessage({}, {object = Prop(3)}, 0, 0);\n" +
                     "         SendUserMessage({}, {object = -(-3)}, 0, 0);\n" +
                     "         SendUserMessage({}, 0xFF, 0, 0);\n" +
                     "         SendUserMessage({message = MESSAGE}, {object = SPEED}, 0, 0);\n" +
                     "      }\n      else {\n         AddTrail({}, {}, (-1), {system = 0x10}, {}, {}, {}, {}, {}, " + string.Join(", ", Enumerable.Repeat("0", 17)) + ");\n" +
                     "      }\n   }\n}\n";

        Assert.Null(AgentLabScript.Parse(script).Error);
        Assert.Equal(["Behaviour Name COM_A S..", "Object Name SPEED SendUserMessage.flags.object", "CollisionSurface Number -1 AddTrail.surface.",
            "ParticleSystem Number 0x10 AddTrail.systemAndSounds.system"], Found(script));
        // what the check says of them
        Assert.NotNull(AgentLabCompiler.Diagnose(script, Definitions).Errors.FirstOrDefault());
    }

    // Definitions that don't read leave the states' children, which need none
    [Fact]
    public void WithoutDefinitionsThereAreTheChildren()
    {
        var script = Behaviour("SendUserMessage({}, {object = CRATE}, 0, 0);", "7");

        Assert.Equal(["Behaviour Number 7 S.."], Found(script, definitions: "NoSuchDefinitions.lab"));
        Assert.Equal(["Behaviour Number 7 S.."], Found(script, definitions: null));
        Assert.Empty(AgentLabReferences.Find(null!, Definitions));
        Assert.Empty(AgentLabReferences.Find("SetSurface({surface = 3});", null!, true));
    }

    // Scripts are found on many threads at once, the definitions' table shared by them
    [Fact]
    public void ReferencesAreFoundOnManyThreads()
    {
        var scripts = Enumerable.Range(0, 64).Select(i => Behaviour($"SendUserMessage({{}}, {{object = OBJECT_{i}}}, 0, 0);\n         SetSurface({{surface = {i}}});")).ToList();
        var found = new List<string>[scripts.Count];

        Parallel.For(0, scripts.Count, i => found[i] = Found(scripts[i]));

        for (var i = 0; i < scripts.Count; i++)
        {
            Assert.Equal(["Behaviour Name COM_CHILD S..", "Object Name CRATE FocusActorEquals.objectId.", $"Object Name OBJECT_{i} SendUserMessage.flags.object",
                $"CollisionSurface Number {i} SetSurface.request.surface"], found[i]);
        }
    }
}
