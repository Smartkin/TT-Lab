using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace TT_Lab.Tools.Engine;

internal enum EngineDiagnosticKind
{
    Error,
    Warning,
    Note
}

// What printed it: the compiler (GCC), the linker, ninja, Python (a traceback, a script's SystemExit) or a tool's own line
internal enum EngineDiagnosticSource
{
    Compiler,
    Linker,
    Ninja,
    Python,
    Tool
}

// One thing the engine's build said: its kind and message, the file, line and column it's about as printed (a path relative to the engine
// folder or absolute; 0 for none), and the notes it comes with (GCC's include chain and function before it, its notes after it)
internal sealed record EngineDiagnostic(EngineDiagnosticKind Kind, EngineDiagnosticSource Source, string Message, string? File = null, int Line = 0, int Column = 0)
{
    public List<EngineDiagnostic> Notes { get; } = [];

    // The object file the linker names (build/src/game/e.cpp.o, a library's lib.a(member.o)), what locates it without a source file: the decomp
    // compiles without debug information
    public string? Object { get; init; }
}

// The engine's build output read for what the Log tells (the decomp design's 3.3): GCC's diagnostics ("<file>:<line>[:<col>]: (fatal error|
// error|warning|note): ...", Windows' drive letters too), "In file included from"/"from" chains, "In function"/"In instantiation of"/"At
// global scope" lines and "required from" lines as notes of the diagnostic after them, the linker's lines (its places of undefined references
// and the like, in the function it named on the line before, and its other "ld: ..." lines), collect2's, ninja's FAILED, "build stopped" and
// "error" lines, and Python's traceback (its last line, at its last frame). Pure: the build logs what it gives
internal static class EngineOutput
{
    private const string FileGroup = @"(?<file>(?:[A-Za-z]:)?[^:]+?)";
    private const string ObjectGroup = @"(?<object>(?:[A-Za-z]:)?[^:]+?\.(?:o|obj)|(?:[A-Za-z]:)?[^:]+?\.a\([^)]+\))";

    private static readonly Regex Gcc = new($@"^{FileGroup}:(?<line>\d+)(?::(?<column>\d+))?: (?<kind>fatal error|error|warning|note): (?<message>.*)$");
    private static readonly Regex GccRequired = new($@"^{FileGroup}:(?<line>\d+):(?<column>\d+):\s+(?<message>required (?:from|by) .*)$");
    private static readonly Regex IncludedFrom = new(@"^In file included from (?<file>.+?):(?<line>\d+)(?::(?<column>\d+))?[,:]$");
    private static readonly Regex AlsoFrom = new(@"^\s+from (?<file>.+?):(?<line>\d+)(?::(?<column>\d+))?[,:]$");
    private static readonly Regex InFunction = new($@"^{FileGroup}: (?<message>(?:In |At global scope).*):$");
    // ld's place of what it says (bfd's "%C" and "%H"): [<object>:][<source>:]<line> or [<object>:][<source>:][<line>:](<section>+<offset>),
    // the source file from the debug information or the object's file symbol and the line from the debug information, the object where it
    // names no function; then ": " and the message. The decomp compiles without debug information, its undefined references are
    // "(.text._Z1fv+0x0): undefined reference to `g()'" on the line after "ld: build/src/game/e.cpp.o: in function `f()':"
    private static readonly Regex LinkerPlace = new($@"^(?:{ObjectGroup}:)?(?:{FileGroup}:)?(?:(?<line>\d+)(?=: )|(?:(?<line>\d+):)?\((?<section>\.[^)]*)\)): (?<message>.+)$");
    // What the places after it are in: on the line before the first, ld leaves it out for the next ones of the same function (their own
    // "ld: " lines). Older linkers wrote "In function" without "ld: "
    private static readonly Regex LinkerFunction = new($@"^{ObjectGroup}: [Ii]n function [`‘'](?<function>.*)['’]:$");
    // ld, /usr/bin/ld, mips64r5900el-ps2-elf-ld(.exe): never a word ending with "ld" (build, field)
    private static readonly Regex Linker = new(@"^(?<tool>(?:(?:[A-Za-z]:)?[^:]*[/\\ -])?ld(?:\.exe)?): (?<message>.+)$");
    private static readonly Regex Collect2 = new(@"^(?:(?:[A-Za-z]:)?[^:]*[/\\ -])?collect2(?:\.exe)?: (?<kind>error|warning): (?<message>.+)$");
    private static readonly Regex NinjaFailed = new(@"^FAILED: (?<message>.*)$");
    private static readonly Regex NinjaStopped = new(@"^ninja: (?<message>build stopped: .*)$");
    private static readonly Regex NinjaError = new(@"^ninja: error: (?<message>.*)$");
    private static readonly Regex Progress = new(@"^\[(?<done>\d+)/(?<total>\d+)\] ");
    private static readonly Regex TracebackFrame = new(@"^\s+File ""(?<file>[^""]+)"", line (?<line>\d+)");
    private const string TracebackStart = "Traceback (most recent call last):";

    // Ninja's status line ("[n/t] CXX src/..."), what feeds a build's progress rather than the Log
    public static bool TryReadProgress(string line, out int done, out int total)
    {
        var match = Progress.Match(line);
        done = match.Success ? int.Parse(match.Groups["done"].Value, CultureInfo.InvariantCulture) : 0;
        total = match.Success ? int.Parse(match.Groups["total"].Value, CultureInfo.InvariantCulture) : 0;
        return match.Success;
    }

    public static IReadOnlyList<EngineDiagnostic> Parse(IEnumerable<string> lines)
    {
        var diagnostics = new List<EngineDiagnostic>();
        // What GCC says before a diagnostic: where it's included from, the function it's in
        var context = new List<EngineDiagnostic>();
        EngineDiagnostic? last = null;
        List<string>? traceback = null;
        // The linker's function and object its places without an object are in, and whether the line before named it
        (string Object, string Function)? linkerFunction = null;
        var afterLinkerFunction = false;
        foreach (var line in lines.Select(line => line.TrimEnd('\r')))
        {
            if (traceback != null)
            {
                if (line.Length > 0 && !char.IsWhiteSpace(line[0]))
                {
                    diagnostics.Add(TracebackDiagnostic(traceback, line));
                    traceback = null;
                    last = null;
                }
                else
                {
                    traceback.Add(line);
                }

                continue;
            }

            if (line == TracebackStart)
            {
                traceback = [];
                continue;
            }

            Match match;
            if (afterLinkerFunction)
            {
                afterLinkerFunction = false;
                if ((match = LinkerPlace.Match(line)).Success)
                {
                    diagnostics.Add(LinkerDiagnostic(match, linkerFunction));
                    last = null;
                    continue;
                }
            }

            if ((match = LinkerFunction.Match(line)).Success)
            {
                linkerFunction = (match.Groups["object"].Value, match.Groups["function"].Value);
                afterLinkerFunction = true;
                context.Clear();
                last = null;
                continue;
            }

            if ((match = Gcc.Match(line)).Success)
            {
                var kind = match.Groups["kind"].Value switch
                {
                    "warning" => EngineDiagnosticKind.Warning,
                    "note" => EngineDiagnosticKind.Note,
                    _ => EngineDiagnosticKind.Error
                };
                var message = match.Groups["kind"].Value == "fatal error" ? "fatal error: " + match.Groups["message"].Value : match.Groups["message"].Value;
                var diagnostic = Located(kind, EngineDiagnosticSource.Compiler, message, match);
                // A note after an error or warning is its own, a note on its own (GCC's "note: ..." with nothing before) a diagnostic
                if (kind == EngineDiagnosticKind.Note && last != null)
                {
                    last.Notes.Add(diagnostic);
                    continue;
                }

                diagnostic.Notes.AddRange(context);
                context.Clear();
                diagnostics.Add(diagnostic);
                last = kind == EngineDiagnosticKind.Note ? null : diagnostic;
                continue;
            }

            if ((match = GccRequired.Match(line)).Success)
            {
                var note = Located(EngineDiagnosticKind.Note, EngineDiagnosticSource.Compiler, match.Groups["message"].Value.Trim(), match);
                if (last != null)
                {
                    last.Notes.Add(note);
                }
                else
                {
                    context.Add(note);
                }

                continue;
            }

            if ((match = IncludedFrom.Match(line)).Success)
            {
                context.Add(Located(EngineDiagnosticKind.Note, EngineDiagnosticSource.Compiler, "included from here", match));
                last = null;
                continue;
            }

            if ((match = AlsoFrom.Match(line)).Success)
            {
                context.Add(Located(EngineDiagnosticKind.Note, EngineDiagnosticSource.Compiler, "included from here", match));
                last = null;
                continue;
            }

            // A place of the linker's on a line of its own, told by its section
            if ((match = LinkerPlace.Match(line)).Success && match.Groups["section"].Success)
            {
                diagnostics.Add(LinkerDiagnostic(match, linkerFunction));
                context.Clear();
                last = null;
                continue;
            }

            if ((match = InFunction.Match(line)).Success)
            {
                context.Add(new EngineDiagnostic(EngineDiagnosticKind.Note, EngineDiagnosticSource.Compiler, match.Groups["message"].Value, match.Groups["file"].Value));
                last = null;
                continue;
            }

            if ((match = Collect2.Match(line)).Success)
            {
                diagnostics.Add(new EngineDiagnostic(match.Groups["kind"].Value == "warning" ? EngineDiagnosticKind.Warning : EngineDiagnosticKind.Error,
                    EngineDiagnosticSource.Linker, match.Groups["message"].Value));
                last = null;
                continue;
            }

            if ((match = Linker.Match(line)).Success)
            {
                var message = match.Groups["message"].Value;
                if (LinkerFunction.Match(message) is { Success: true } function)
                {
                    linkerFunction = (function.Groups["object"].Value, function.Groups["function"].Value);
                    afterLinkerFunction = true;
                    context.Clear();
                    last = null;
                    continue;
                }

                if (LinkerPlace.Match(message) is { Success: true } place)
                {
                    diagnostics.Add(LinkerDiagnostic(place, linkerFunction));
                    last = null;
                    continue;
                }

                var kind = message.Contains("warning:", StringComparison.Ordinal) ? EngineDiagnosticKind.Warning : EngineDiagnosticKind.Error;
                diagnostics.Add(new EngineDiagnostic(kind, EngineDiagnosticSource.Linker, message));
                last = null;
                continue;
            }

            if ((match = NinjaFailed.Match(line)).Success)
            {
                diagnostics.Add(new EngineDiagnostic(EngineDiagnosticKind.Error, EngineDiagnosticSource.Ninja, $"failed: {match.Groups["message"].Value}"));
                context.Clear();
                linkerFunction = null;
                last = null;
                continue;
            }

            if ((match = NinjaStopped.Match(line)).Success || (match = NinjaError.Match(line)).Success)
            {
                diagnostics.Add(new EngineDiagnostic(EngineDiagnosticKind.Error, EngineDiagnosticSource.Ninja, match.Groups["message"].Value));
                last = null;
            }
        }

        if (traceback != null)
        {
            diagnostics.Add(TracebackDiagnostic(traceback, null));
        }

        return diagnostics;
    }

    // A run that failed without saying why in a way Parse knows (a script's SystemExit, make_ld's refusals): its last line that isn't
    // ninja's status or empty
    public static string? LastWords(IEnumerable<string> lines)
    {
        return lines.Select(line => line.Trim()).LastOrDefault(line => line.Length > 0 && !Progress.IsMatch(line));
    }

    // A place of the linker's: at its source file and line when it has them, else at its object (the function's when it names none, which the
    // message then starts with, the way ld's two lines read), a section alone kept in the message
    private static EngineDiagnostic LinkerDiagnostic(Match place, (string Object, string Function)? function)
    {
        var message = place.Groups["message"].Value;
        var kind = EngineDiagnosticKind.Error;
        if (message.StartsWith("warning: ", StringComparison.Ordinal))
        {
            kind = EngineDiagnosticKind.Warning;
            message = message["warning: ".Length..];
        }

        var placeObject = place.Groups["object"];
        var inFunction = placeObject.Success ? null : function;
        if (inFunction != null)
        {
            message = $"in function `{inFunction.Value.Function}': {message}";
        }

        var file = place.Groups["file"];
        var line = place.Groups["line"];
        var section = place.Groups["section"];
        var objectFile = placeObject.Success ? placeObject.Value : inFunction?.Object;
        if (!file.Success && objectFile == null && section.Success)
        {
            message = $"({section.Value}): {message}";
        }

        return new EngineDiagnostic(kind, EngineDiagnosticSource.Linker, message, file.Success ? file.Value : null,
            line.Success ? int.Parse(line.Value, CultureInfo.InvariantCulture) : 0)
        {
            Object = objectFile
        };
    }

    private static EngineDiagnostic Located(EngineDiagnosticKind kind, EngineDiagnosticSource source, string message, Match match)
    {
        var column = match.Groups["column"];
        return new EngineDiagnostic(kind, source, message, match.Groups["file"].Value, int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture),
            column.Success ? int.Parse(column.Value, CultureInfo.InvariantCulture) : 0);
    }

    // The traceback's last line is what went wrong, its last frame where
    private static EngineDiagnostic TracebackDiagnostic(List<string> frames, string? last)
    {
        var frame = frames.Select(line => TracebackFrame.Match(line)).LastOrDefault(match => match.Success);
        var message = last ?? frames.LastOrDefault(line => line.Trim().Length > 0)?.Trim() ?? "Python stopped with a traceback";
        return frame == null
            ? new EngineDiagnostic(EngineDiagnosticKind.Error, EngineDiagnosticSource.Python, message)
            : new EngineDiagnostic(EngineDiagnosticKind.Error, EngineDiagnosticSource.Python, message, frame.Groups["file"].Value,
                int.Parse(frame.Groups["line"].Value, CultureInfo.InvariantCulture));
    }
}
