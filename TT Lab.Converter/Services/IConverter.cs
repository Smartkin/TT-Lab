using System;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Converter.Converting;

namespace TT_Lab.Converter.Services;

// What the window runs a conversion with, the core's GameConverter; tests give their own
internal interface IConverter
{
    Task<ConvertResult> RunAsync(ConvertRequest request, IProgress<ConvertProgress> progress, CancellationToken cancel);
}

internal sealed class GameConverterService : IConverter
{
    public Task<ConvertResult> RunAsync(ConvertRequest request, IProgress<ConvertProgress> progress, CancellationToken cancel) => new GameConverter().RunAsync(request, progress, cancel);
}
