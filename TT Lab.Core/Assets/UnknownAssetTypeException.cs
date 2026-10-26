using TT_Lab.Project;

namespace TT_Lab.Assets;

/// <summary>
/// An asset file names a type TT Lab doesn't make assets of: none of its own, none a loaded plugin registered (opening a project names the
/// discovered plugin that defines it, <see cref="ProjectPlugins.DefinedBy"/>)
/// </summary>
internal sealed class UnknownAssetTypeException(string typeKey) : ProjectException($"unknown asset type {typeKey}")
{
    public string TypeKey { get; } = typeKey;
}
