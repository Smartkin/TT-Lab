using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using TT_Lab.Converter.Converting;

namespace TT_Lab.Converter;

// tt-lab-converter --input <image|folder|project> --output <folder> [...]: progress on the standard output, errors on the standard error, exit 0
// complete, 1 failed, 2 bad arguments
internal static class CommandLine
{
    public const int Complete = 0;
    public const int Failed = 1;
    public const int BadArguments = 2;

    public const string Usage = """
                                Usage: tt-lab-converter --input <image|folder|project> --output <folder> [options]

                                Turns Crash Twinsanity's PS2 disc, or a TT Lab project, into the files of the PC port (PC_FORMAT.md).

                                  --input <path>     the disc's image, the folder of its files, or a TT Lab project's folder
                                  --output <folder>  where the files go: an empty folder or one a conversion wrote
                                  --skip-assets      leaves out the textures, models, sounds, scripts and chunks
                                  --skip-music       leaves out the music and the voices
                                  --skip-videos      leaves out the videos
                                                     (what a step left out has in the folder stays, of the same release)
                                  --keep-unpacked    keeps the game unpacked from the disc for the next conversion (and the ModManager)
                                  --twinpss <path>   the twinpss to convert the videos with, in place of tools/twinpss
                                  --self-test        checks the program works here and exits
                                  --help             shows this

                                Exits 0 when everything converted, 1 when something didn't, 2 for bad arguments.
                                """;

    internal sealed class Options
    {
        public string? Input { get; set; }
        public string? Output { get; set; }
        public bool SkipAssets { get; set; }
        public bool SkipMusic { get; set; }
        public bool SkipVideos { get; set; }
        public bool KeepUnpacked { get; set; }
        public string? Twinpss { get; set; }
        public bool SelfTest { get; set; }
        public bool Help { get; set; }
    }

    // The arguments, or the reason they're no use
    internal static (Options? Options, string? Problem) Parse(IReadOnlyList<string> args)
    {
        var options = new Options();
        for (var index = 0; index < args.Count; index++)
        {
            var argument = args[index];
            switch (argument)
            {
                case "--help" or "-h":
                    options.Help = true;
                    break;
                case "--self-test":
                    options.SelfTest = true;
                    break;
                case "--skip-assets":
                    options.SkipAssets = true;
                    break;
                case "--skip-music":
                    options.SkipMusic = true;
                    break;
                case "--skip-videos":
                    options.SkipVideos = true;
                    break;
                case "--keep-unpacked":
                    options.KeepUnpacked = true;
                    break;
                case "--input" or "--output" or "--twinpss":
                    if (++index >= args.Count)
                    {
                        return (null, $"{argument} needs a path after it");
                    }

                    if (argument == "--input")
                    {
                        options.Input = args[index];
                    }
                    else if (argument == "--output")
                    {
                        options.Output = args[index];
                    }
                    else
                    {
                        options.Twinpss = args[index];
                    }

                    break;
                default:
                    return (null, $"{argument} isn't an option");
            }
        }

        if (options.Help || options.SelfTest)
        {
            return (options, null);
        }

        if (string.IsNullOrWhiteSpace(options.Input) || string.IsNullOrWhiteSpace(options.Output))
        {
            return (null, "--input and --output are needed");
        }

        return options.SkipAssets && options.SkipMusic && options.SkipVideos ? (null, "Every step is left out, there's nothing to do") : (options, null);
    }

    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error)
    {
        var (options, problem) = Parse(args);
        if (options == null)
        {
            error.WriteLine(problem);
            error.WriteLine();
            error.WriteLine(Usage);
            return BadArguments;
        }

        if (options.Help)
        {
            output.WriteLine(Usage);
            return Complete;
        }

        if (options.SelfTest)
        {
            return Converter.SelfTest.Run(output, options.Twinpss);
        }

        Program.StartLog();
        ConverterSettings.Load();
        using var cancel = new CancellationTokenSource();
        ConsoleCancelEventHandler stop = (_, stopping) =>
        {
            stopping.Cancel = true;
            cancel.Cancel();
        };
        Console.CancelKeyPress += stop;
        try
        {
            return Convert(options, output, error, cancel.Token);
        }
        finally
        {
            Console.CancelKeyPress -= stop;
        }
    }

    internal static int Convert(Options options, TextWriter output, TextWriter error, CancellationToken cancel, ConverterHooks? hooks = null)
    {
        var request = new ConvertRequest
        {
            Input = options.Input!, Output = options.Output!, Assets = !options.SkipAssets, Music = !options.SkipMusic, Videos = !options.SkipVideos,
            KeepUnpacked = options.KeepUnpacked, Twinpss = options.Twinpss, DataFolder = hooks?.DataFolder
        };
        var lines = new ProgressLines(output);
        try
        {
            var result = new GameConverter().RunAsync(request, lines, cancel).GetAwaiter().GetResult();
            foreach (var step in result.Steps)
            {
                (step.State == StepState.Failed ? error : output).WriteLine($"{step.Name}: {step.State}, {step.Message}");
                foreach (var failure in step.Problems ?? [])
                {
                    error.WriteLine($"  {failure}");
                }
            }

            output.WriteLine($"{(result.Succeeded ? "Converted" : "Finished with failures")} in {result.Elapsed:hh\\:mm\\:ss}: {result.Output}");
            return result.Succeeded ? Complete : Failed;
        }
        catch (ConvertException exception)
        {
            error.WriteLine(exception.Message);
            return Failed;
        }
        catch (OperationCanceledException)
        {
            error.WriteLine(OutputFolder.AfterCancelling(Path.GetFullPath(options.Output!)));
            return Failed;
        }
    }

    // A line for every step and every whole 5 percent of it: scripts read them, nobody reads thousands
    private sealed class ProgressLines(TextWriter output) : IProgress<ConvertProgress>
    {
        private readonly object _lock = new();
        private ConvertStep _step = (ConvertStep)(-1);
        private int _lastShare = -1;
        private string? _lastMessage;

        public void Report(ConvertProgress value)
        {
            lock (_lock)
            {
                var share = value.Fraction is { } fraction ? (int)(fraction * 20) : -1;
                if (value.Step == _step && (share >= 0 ? share == _lastShare : value.Message == _lastMessage))
                {
                    return;
                }

                _step = value.Step;
                _lastShare = share;
                _lastMessage = value.Message;
                var percent = value.Fraction is { } done ? $" {done * 100:0}%" : string.Empty;
                output.WriteLine($"{ConvertProgress.NameOf(value.Step)}{percent}: {value.Message}");
                output.Flush();
            }
        }
    }
}

// What tests give a conversion of the command line
internal sealed record ConverterHooks(string? DataFolder);
