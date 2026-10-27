using System;
using System.Collections.Concurrent;
using TT_Lab.AssetData.Instance.Scenery;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;
using Twinsanity.TwinsanityInterchange.Common.Lights;

namespace TT_Lab.ViewModels.Editors.PropertyGraph;

/// <summary>
/// What the inspector knows of a type's properties (which it shows, with what editors and attributes), made once per type as it's first
/// shown. A type of another assembly whose properties can't carry <see cref="Attributes.EditableAttribute"/> (TwinTech's, a library's) is
/// registered to have every property shown
/// </summary>
public static class DocumentMetadataCache
{
    private static readonly ConcurrentDictionary<Type, DocumentMetadata> Cache = new();
    // Whether a type's metadata has every property is what it was first made with (the foreign types' and what they're made of before
    // anything else), so metadata made again after Clear is what it was whatever asks for it first
    private static readonly ConcurrentDictionary<Type, bool> SearchesAllProperties = new();

    static DocumentMetadataCache()
    {
        RegisterForeignTypes();
    }

    /// <summary>
    /// The type's metadata, <see cref="Register(Type, bool)"/>
    /// </summary>
    public static void Register<T>(bool searchAllProperties = false) => Register(typeof(T), searchAllProperties);

    /// <summary>
    /// Makes the type's metadata now, with every public property shown when asked (what the type is made with from then on), its
    /// properties' attributes given by <see cref="ForeignPropertyAttributes"/>. Call it from the editor part's entry point
    /// </summary>
    /// <example>
    /// The test plugin showing its core part's <c>NoteMark</c>, which has no <see cref="Attributes.EditableAttribute"/>s:
    /// <code>
    /// DocumentMetadataCache.Register(typeof(NoteMark), true);
    /// </code>
    /// </example>
    /// <param name="type">The type</param>
    /// <param name="searchAllProperties">Whether every public property is shown, marked <see cref="Attributes.EditableAttribute"/> or not</param>
    public static void Register(Type type, bool searchAllProperties) => Cache.AddOrUpdate(type, static (t, arg) => Make(t, arg), static (type, metadata, arg3) => metadata,
        searchAllProperties);

    internal static DocumentMetadata Get<T>(bool searchAllProperties = false) => Get(typeof(T), searchAllProperties);

    internal static DocumentMetadata Get(Type type, bool searchAllProperties = false)
        => Cache.GetOrAdd(type, static (t, arg) => Make(t, arg), searchAllProperties);

    // Made again as it's asked for: metadata keeps what registries had when it was made (the editors of keys)
    internal static void Clear() => Cache.Clear();

    private static DocumentMetadata Make(Type type, bool searchAllProperties) => new(type, SearchesAllProperties.GetOrAdd(type, searchAllProperties));

    // TwinTech's types the inspector shows every property of
    internal static readonly Type[] ForeignTypes =
    [
        typeof(Vector2), typeof(Vector3), typeof(Vector4), typeof(VectorCharacterData), typeof(Matrix4), typeof(TwinCollisionHull), typeof(TwinChunkLinkHull),
        typeof(BossCamera), typeof(CameraLine), typeof(CameraLine2), typeof(CameraPath), typeof(CameraPoint), typeof(CameraPoint2), typeof(CameraSpline),
        typeof(CameraZone), typeof(SplineArmCamera), typeof(OrbitCamera), typeof(AmbientLight), typeof(DirectionalLight), typeof(PointLight),
        typeof(SpotLight),
    ];

    private static void RegisterForeignTypes()
    {
        // A light put into a scenery's list starts as the ones new chunks get, a black light of no intensity does nothing
        DocumentMetadata.RegisterFactory(DefaultLights.Ambient);
        DocumentMetadata.RegisterFactory(DefaultLights.Directional);
        DocumentMetadata.RegisterFactory(DefaultLights.Point);
        DocumentMetadata.RegisterFactory(DefaultLights.Spot);
        foreach (var type in ForeignTypes)
        {
            Register(type, true);
        }
    }
}