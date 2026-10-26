using System;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Code.Resolvers.Compiler;
using Twinsanity.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.Assets.Factory;

/// <summary>
/// What a build makes of its scripts' compiles (<see cref="ITwinItemFactory.CompiledBehaviours"/>, <see cref="ITwinItemFactory.CompiledScripts"/>):
/// their items, and what their references found
/// </summary>
internal static class ScriptCompiles
{
    /// <summary>
    /// The item the script compiled to, an error naming the script and what's wrong with it when it doesn't compile
    /// </summary>
    public static T ItemOf<T>(this AgentLabCompiler.CompilerResult result, IAsset owner) where T : ITwinAgentLab
    {
        if (result.CompilerStatus.IsError || !result.Contains<T>())
        {
            throw new InvalidOperationException($"{owner.Alias}'s script doesn't compile: {result.CompilerStatus.Message}");
        }

        return result.Get<T>();
    }

    /// <summary>
    /// What the compile's references found by names and strings, nothing for a compile without TT Lab's resolver
    /// </summary>
    public static ScriptReferenceSet ReferencesOf(AgentLabCompiler.CompilerResult result)
    {
        return result.CompilerOptions.Resolver is LabCompilerResolver resolver ? resolver.References.ReferenceSet : ScriptReferenceSet.Empty;
    }
}
