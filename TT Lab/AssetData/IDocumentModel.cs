using System;

namespace TT_Lab.AssetData;

// What a viewport shows of a document model is TT Lab's (ViewportObjectProviders), the core has no viewports
public interface IDocumentModel : IDisposable
{
    string DocumentName { get; }

    void Save() { }

    void IDisposable.Dispose() { }
}
