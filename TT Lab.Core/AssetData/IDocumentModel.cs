using System;

namespace TT_Lab.AssetData;

/// <summary>
/// What an editor's document edits: an asset (<see cref="Assets.IAsset"/>) or its data (<see cref="AbstractAssetData"/>). The inspector
/// shows its properties marked <see cref="Attributes.EditableAttribute"/>, and what a viewport shows of it is TT Lab's viewport object
/// providers' (the core has no viewports)
/// </summary>
public interface IDocumentModel : IDisposable
{
    /// <summary>
    /// The name editors and the History panel show it by
    /// </summary>
    string DocumentName { get; }

    /// <summary>
    /// Saves it, what saving its document does: an asset writes its files. Nothing by default
    /// </summary>
    void Save() { }

    void IDisposable.Dispose() { }
}
