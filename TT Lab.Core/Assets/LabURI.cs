using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using TT_Lab.Project;

namespace TT_Lab.Assets;

/// <summary>
/// An asset's address in a project, <c>res://&lt;package&gt;/&lt;folders&gt;/&lt;name&gt;</c>: what assets link to each other by (never the game's
/// IDs, which the build gives them) and what <see cref="AssetManager"/> finds them by. A URI is its text, compared and hashed as it's
/// written, case included
/// </summary>
/// <remarks>
/// A link to nothing is <see cref="Empty"/>. Data keeping links has them as <see cref="LabURI"/> members, which TT Lab follows wherever the
/// linked asset goes: moving and renaming it rewrite them, deleting it fixes them the way <see cref="Attributes.OnReferenceDeletedAttribute"/>
/// says, a mod's export gives them the mod's package names. Don't keep a URI as plain text, nothing finds it there.
/// </remarks>
[JsonObject(MemberSerialization = MemberSerialization.OptIn)]
[DebuggerDisplay("{DebuggerDisplay,nq}")]
public class LabURI : IEquatable<LabURI>, IComparable
{
    private String _uri;

    [JsonProperty(Required = Required.Always, PropertyName = "_uri")]
    private String JsonUri
    {
        get => _uri;
        set
        {
            _uri = value;
            if (_uri != null)
            {
                ParseAndVerify();
            }
        }
    }

    private static Dictionary<string, LabURI> _labIconUris = [];
    private static string _prefix = "res://";
    private static string _global = "__GLOBAL__";
    private bool _isBuiltIn;
    private string? _package = "";
    private string? _filePathInPackage;

    /// <summary>
    /// The URI's text
    /// </summary>
    public static implicit operator String(LabURI labURI) => labURI._uri;

    /// <summary>
    /// A URI of the text, like <see cref="LabURI(string, bool)"/>
    /// </summary>
    public static explicit operator LabURI(String uri) => new(uri);

    /// <summary>
    /// The empty link, <see cref="Empty"/>'s text
    /// </summary>
    public LabURI()
    {
        _uri = Empty;
    }

    /// <summary>
    /// A URI of the text, which starts with <c>res://</c>
    /// </summary>
    /// <param name="uri">The URI as it's written, <c>res://&lt;package&gt;/&lt;folders&gt;/&lt;name&gt;</c></param>
    /// <param name="isBuiltIn">Whether it names one of TT Lab's own built-in resources, never true for a plugin's</param>
    [JsonConstructor]
    public LabURI(String uri, bool isBuiltIn = false)
    {
        _uri = uri;
        _isBuiltIn = isBuiltIn;
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (uri != null)
        {
            ParseAndVerify();
        }
    }
    
    internal bool IsBuiltIn() => _isBuiltIn;

    /// <summary>
    /// The name of the package the URI is in, its first part after <c>res://</c> (<c>PS2</c> of <c>res://PS2/...</c>), empty for none
    /// </summary>
    public string GetPackageName() => _package ?? "";
    internal string GetFilePathInPackage() => _filePathInPackage ?? "";

    /// <summary>
    /// The URI's text
    /// </summary>
    public override String ToString() => _uri;

    /// <summary>
    /// Orders URIs by their text, anything but a URI first
    /// </summary>
    public Int32 CompareTo(object? obj)
    {
        var labURI = obj as LabURI;
        if (labURI == null) return 1;

        return _uri.ToString(CultureInfo.InvariantCulture).CompareTo(labURI._uri.ToString(CultureInfo.InvariantCulture));
    }

    internal static void RegisterLabIcon(string iconName) => _labIconUris[iconName] = new LabURI($"{_prefix}{_global}/{iconName}", true);
    internal static LabURI GetLabIcon(string iconName) => _labIconUris[iconName];
    /// <summary>
    /// The empty link, <c>res://EMPTY</c>, what a link to nothing holds: compare with it (<c>uri == LabURI.Empty</c>), a new URI each time
    /// </summary>
    public static LabURI Empty => new($"{_prefix}EMPTY");
    internal static LabURI EmptyMaterial => new($"{_prefix}{_global}/NULL_MATERIAL", true);
    internal static LabURI BoatGuy => new($"{_prefix}{_global}/BoatGuy", true);
    internal static LabURI Plane => new($"{_prefix}{_global}/Plane", true);
    internal static LabURI Box => new($"{_prefix}{_global}/Box", true);
    internal static LabURI Volume => new($"{_prefix}{_global}/Volume", true);
    internal static LabURI Sphere => new($"{_prefix}{_global}/Sphere", true);
    internal static LabURI Circle => new($"{_prefix}{_global}/Circle", true);

    /// <summary>
    /// Whether both are the same text, or both null
    /// </summary>
    public static Boolean operator ==(LabURI? labURI, LabURI? other)
    {
        if (labURI is null && other is null) return true;
        if (labURI is null) return false;
        return labURI.Equals(other);
    }

    /// <summary>
    /// Whether they're other texts, or one of them is null
    /// </summary>
    public static Boolean operator !=(LabURI? labURI, LabURI? other)
    {
        return !(labURI == other);
    }

    /// <summary>
    /// Whether the object is a URI of the same text
    /// </summary>
    public override Boolean Equals(Object? obj)
    {
        return Equals(obj as LabURI);
    }

    /// <summary>
    /// Whether the URI is of the same text
    /// </summary>
    public Boolean Equals(LabURI? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (GetType() != other.GetType()) return false;
        return other._uri == _uri;
    }

    internal String GetUri() { return _uri; }

    /// <summary>
    /// The text's hash, the same within a process only
    /// </summary>
    public override Int32 GetHashCode()
    {
        return _uri.GetHashCode();
    }

    private void ParseAndVerify()
    {
        var uriStringCopy = _uri[..];
        Debug.Assert(uriStringCopy.StartsWith(_prefix), $"Created URI does not start with {_prefix}");
        uriStringCopy = uriStringCopy.Replace(_prefix, "");
        _package = uriStringCopy.Substring(0, uriStringCopy.Contains('/') ? uriStringCopy.IndexOf('/') : uriStringCopy.Length);
        if (string.IsNullOrEmpty(_package))
        {
            return;
        }
        uriStringCopy = uriStringCopy[_package.Length..];
        if (string.IsNullOrEmpty(uriStringCopy))
        {
            return;
        }
        uriStringCopy = uriStringCopy[1..(uriStringCopy.LastIndexOf('/') is -1 or 0 ? uriStringCopy.Length : uriStringCopy.LastIndexOf('/'))];
            
        _filePathInPackage = uriStringCopy;
    }

    private String DebuggerDisplay
    {
        get
        {
            if (this == Empty) return "Empty";
            if (ProjectContext.Current == null) return _uri;
            if (AssetManager.Get().DoesAssetExist(this)) return AssetManager.Get().GetAsset(this).Name;
            return _uri;
        }
    }
}