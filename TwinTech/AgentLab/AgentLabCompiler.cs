using System;
using System.Collections.Generic;
using Twinsanity.AgentLab.AbstractSyntaxTree;
using Twinsanity.AgentLab.AgentLabObjectDescs;
using Twinsanity.AgentLab.Resolvers.Interfaces;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;
using Twinsanity.AgentLab.SymbolTable;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace Twinsanity.AgentLab;

/// <summary>
/// Compiles AgentLab string script into a bytecode AgentLab object
/// </summary>
public static class AgentLabCompiler
{
    /// <summary>
    /// Compiler result status
    /// </summary>
    public class CompilerStatus
    {
        /// <summary>
        /// Any errors occured during compilation
        /// </summary>
        public bool IsError { get; internal set; }
        /// <summary>
        /// Error message
        /// </summary>
        public string Message { get; internal set; }
        /// <summary>
        /// Line where the error happened, starting from 1. 0 if it's unknown
        /// </summary>
        public int Line { get; internal set; }
        /// <summary>
        /// Column where the error happened, starting from 1. 0 if it's unknown
        /// </summary>
        public int Column { get; internal set; }

        internal void SetError(Exception exception)
        {
            IsError = true;
            Message = exception.Message;
            if (exception is AgentLabSyntaxException syntaxException)
            {
                Line = syntaxException.Line;
                Column = syntaxException.Column;
                Message = syntaxException.ToString();
            }
        }
    }

    /// <summary>
    /// Compilation results
    /// </summary>
    public class CompilerResult
    {
        private Dictionary<Type, ITwinAgentLab> AgentLabObjects { get; } = new();
        
        /// <summary>
        /// Status of the compiler at the end of compilation
        /// </summary>
        public CompilerStatus CompilerStatus { get; } = new();
        
        public required CompilerOptions CompilerOptions { get; init; }

        public bool Contains<T>()
        {
            return AgentLabObjects.ContainsKey(typeof(T));
        }

        public T Get<T>() where T : ITwinAgentLab
        {
            return (T)AgentLabObjects[typeof(T)];
        }
        
        internal void Add<T>(T agentLabObject) where T : ITwinAgentLab
        {
            AgentLabObjects.Add(typeof(T), agentLabObject);
        }
    }

    /// <summary>
    /// Different compiler switches
    /// </summary>
    public class CompilerOptions
    {
        /// <summary>
        /// How resource references should get resolved
        /// </summary>
        public ICompilerResolver Resolver { get; set; }
        /// <summary>
        /// How a command should be created
        /// </summary>
        public CommandDesc Command { get; set; }
        /// <summary>
        /// How a command pack should be created
        /// </summary>
        public CommandPackDesc CommandPack { get; set; }
        /// <summary>
        /// How a commands sequence should be created
        /// </summary>
        public CommandsSequenceDesc CommandsSequence { get; set; }
        /// <summary>
        /// How the graph/behaviour should be created
        /// </summary>
        public GraphDesc Graph { get; set; }
        /// <summary>
        /// How behaviour's state should be created
        /// </summary>
        public StateDesc State { get; set; }
        /// <summary>
        /// How state's body should be created
        /// </summary>
        public StateBodyDesc StateBody { get; set; }
        /// <summary>
        /// Name of the AgentLab file that contains action definitions
        /// </summary>
        public string ActionDefinitionsFile { get; set; }
    }
    
    /// <summary>
    /// <inheritdoc cref="AgentLabCompiler"/>
    /// </summary>
    /// <param name="script">AgentLab code</param>
    /// <param name="options">Compiler settings</param>
    /// <returns>AgentLab object in bytecode</returns>
    public static CompilerResult Compile(string script, CompilerOptions options)
    {
        var result = new CompilerResult() { CompilerOptions = options };
        try
        {
            // Lexical analysis
            var tree = Parse(script, false);
            var symbolTable = new AgentLabSymbolTableBuilder();
            // Semantical analysis
            symbolTable.BuildBuiltInTypes().BuildActions(options.ActionDefinitionsFile).BuildConditions().BuildFromAst(tree);
            var visitor = new AgentLabCompilerNodeVisitor(result, options, symbolTable.GetSymbolTable());
            visitor.Visit(tree);
        }
        catch (Exception ex)
        {
            result.CompilerStatus.SetError(ex);
        }

        return result;
    }

    /// <summary>
    /// Compiles a list of commands, like an object's command pack, into a command pack. No commands at all make an empty pack
    /// </summary>
    /// <param name="script">AgentLab code</param>
    /// <param name="options">Compiler settings</param>
    /// <returns>Command pack in bytecode</returns>
    public static CompilerResult CompileCommands(string script, CompilerOptions options)
    {
        var result = new CompilerResult() { CompilerOptions = options };
        try
        {
            var tree = Parse(script, true);
            if (tree == null)
            {
                result.Add(options.CommandPack.Construct());
                return result;
            }

            var symbolTable = new AgentLabSymbolTableBuilder();
            symbolTable.BuildBuiltInTypes().BuildActions(options.ActionDefinitionsFile).BuildConditions().BuildFromAst(tree);
            new AgentLabCompilerNodeVisitor(result, options, symbolTable.GetSymbolTable()).Visit(tree);
        }
        catch (Exception ex)
        {
            result.CompilerStatus.SetError(ex);
        }

        return result;
    }

    /// <summary>
    /// Checks a list of commands, like an object's command pack, for syntax and semantic errors. No commands at all are a valid list
    /// </summary>
    /// <param name="script">AgentLab code</param>
    /// <param name="actionDefinitionsFile">Name of the AgentLab file that contains action definitions</param>
    /// <returns>Status with the first found error, <see cref="DiagnoseCommands"/>'s first error</returns>
    public static CompilerStatus CheckCommands(string script, string actionDefinitionsFile)
    {
        var status = new CompilerStatus();
        try
        {
            var tree = Parse(script, true);
            if (tree != null)
            {
                new AgentLabSymbolTableBuilder().BuildBuiltInTypes().BuildActions(actionDefinitionsFile).BuildConditions().BuildFromAst(tree);
            }
        }
        catch (Exception ex)
        {
            status.SetError(ex);
        }

        return status;
    }

    /// <summary>
    /// Checks the script for syntax and semantic errors without compiling it, so resource references don't need to be resolved
    /// </summary>
    /// <param name="script">AgentLab code</param>
    /// <param name="actionDefinitionsFile">Name of the AgentLab file that contains action definitions</param>
    /// <param name="behaviourExists">Tells whether the behaviour a state refers to (by name or string) exists, null leaves the references unchecked</param>
    /// <returns>Status with the first found error, <see cref="Diagnose(string, string, Func{string, bool})"/>'s first error</returns>
    public static CompilerStatus Check(string script, string actionDefinitionsFile, Func<string, bool> behaviourExists = null)
    {
        var status = new CompilerStatus();
        try
        {
            var tree = Parse(script, false);
            new AgentLabSymbolTableBuilder().BuildBuiltInTypes().BuildActions(actionDefinitionsFile).BuildConditions().CheckBehaviours(behaviourExists).BuildFromAst(tree);
        }
        catch (Exception ex)
        {
            status.SetError(ex);
        }

        return status;
    }

    /// <summary>
    /// Checks the script like <see cref="Check"/>, telling every error and warning it has with its place in the script instead of the first
    /// error: the syntax error its parse stops at, or the errors and warnings of what it says, one per statement at most
    /// </summary>
    /// <param name="script">AgentLab code</param>
    /// <param name="actionDefinitionsFile">Name of the AgentLab file that contains action definitions</param>
    /// <param name="behaviourExists">Tells whether the behaviour a state refers to (by name or string) exists, null leaves the references unchecked</param>
    /// <returns>Everything wrong with the script, the first error the one <see cref="Check"/> gives</returns>
    public static AgentLabDiagnostics Diagnose(string script, string actionDefinitionsFile, Func<string, bool> behaviourExists = null)
    {
        return Diagnose(script, false, actionDefinitionsFile, behaviourExists);
    }

    /// <summary>
    /// Checks a list of commands, like an object's command pack, like <see cref="CheckCommands"/>, telling every error and warning it has
    /// with its place in the script instead of the first error. No commands at all are a valid list
    /// </summary>
    /// <param name="script">AgentLab code</param>
    /// <param name="actionDefinitionsFile">Name of the AgentLab file that contains action definitions</param>
    /// <returns>Everything wrong with the commands, the first error the one <see cref="CheckCommands"/> gives</returns>
    public static AgentLabDiagnostics DiagnoseCommands(string script, string actionDefinitionsFile)
    {
        return Diagnose(script, true, actionDefinitionsFile, null);
    }

    private static AgentLabDiagnostics Diagnose(string script, bool commandsOnly, string actionDefinitionsFile, Func<string, bool> behaviourExists)
    {
        IAgentLabTreeNode tree;
        try
        {
            tree = Parse(script, commandsOnly);
        }
        catch (Exception ex)
        {
            return new AgentLabDiagnostics(AgentLabDiagnostic.Of(ex), null);
        }

        if (tree == null)
        {
            return new AgentLabDiagnostics(null, null);
        }

        var builder = new AgentLabSymbolTableBuilder();
        try
        {
            builder.BuildBuiltInTypes().BuildActions(actionDefinitionsFile).BuildConditions().CheckBehaviours(behaviourExists);
        }
        catch (Exception ex)
        {
            // Nothing of the script can be checked without its definitions
            return new AgentLabDiagnostics(null, new[] { AgentLabDiagnostic.Of(ex) });
        }

        return new AgentLabDiagnostics(null, builder.DiagnoseFromAst(tree));
    }

    // The script's tree: a behaviour, a library, definitions or commands, or for commandsOnly only commands, null for none
    private static IAgentLabTreeNode Parse(string script, bool commandsOnly)
    {
        var parser = new AgentLabParser(new AgentLabLexer(script));
        try
        {
            return commandsOnly ? parser.ParseCommands() : parser.Parse();
        }
        catch (AgentLabSyntaxException ex) when (AgentLabLexer.IsUnknownCharacterAt(script, ex.Offset))
        {
            throw AgentLabLexer.UnknownCharacterError(script, ex);
        }
    }
}
