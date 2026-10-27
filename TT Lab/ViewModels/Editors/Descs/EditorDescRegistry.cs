using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Attributes;
using TT_Lab.Plugins;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.ViewModels.Editors.Descs;

using EDITOR_DESC_FACTORY = Func<DocumentViewModel, PropertyNode, EditorDesc>;

/// <summary>
/// The editors of properties: by key (what data names, <see cref="Attributes.EditableAttribute.Editor"/>, TT Lab's
/// <see cref="Attributes.EditorKeys"/> and a plugin's own), and by the property's type. A property gets the editor of its key, else its
/// type's, else the editor of a class's properties
/// </summary>
public static class EditorDescRegistry
{
    private const string KeysRegistry = "EditorKeys";
    private const string TypesRegistry = "EditorDescs";

    private static readonly ConcurrentDictionary<Type, EDITOR_DESC_FACTORY> DescFactories = new();
    // The editors data names by key ([Editable(Editor = ...)], EditorParams.ElementEditor), TT Lab's EditorKeys and what plugins add
    private static readonly ConcurrentDictionary<string, Type> Editors = new();
    private static readonly ConcurrentDictionary<string, bool> UnknownKeys = new();

    static EditorDescRegistry()
    {
        ExtensionLedger.AddRegistry(KeysRegistry, key =>
        {
            Editors.TryRemove((string)key, out _);
            DocumentMetadataCache.Clear();
        });
        ExtensionLedger.AddRegistry(TypesRegistry, key => DescFactories.TryRemove((Type)key, out _));
        using var ttLab = ExtensionLedger.AsTtLab();
        RegisterDefaultDescs();
        RegisterDefaultEditors();
    }

    /// <summary>
    /// The desc of every value of the type that has no editor key, <see cref="Register(Type, Func{DocumentViewModel, PropertyNode, EditorDesc})"/>
    /// </summary>
    public static void Register<T>(EDITOR_DESC_FACTORY factory) => Register(typeof(T), factory);

    /// <summary>
    /// The desc of every value of the property type that has no editor key (a plugin's own value type), owned by the plugin of the type or
    /// the factory. A plugin can't take the place of TT Lab's or another plugin's desc of a type: that's refused with a warning naming both.
    /// Call it on the UI thread, from the editor part's entry point
    /// </summary>
    /// <example>
    /// <code>
    /// EditorDescRegistry.Register&lt;NoteColor&gt;((document, node) => new NoteColorEditorDesc { Document = document, Node = node });
    /// </code>
    /// </example>
    /// <param name="propertyType">The values' type</param>
    /// <param name="factory">Makes the desc of a property's node in its document</param>
    public static void Register(Type propertyType, EDITOR_DESC_FACTORY factory)
    {
        if (ExtensionLedger.Claim(TypesRegistry, propertyType, ExtensionLedger.OwnerOf(propertyType, factory), propertyType.Name))
        {
            DescFactories[propertyType] = factory;
        }
    }

    /// <summary>
    /// The editor of a key, what properties marked <c>[Editable(Editor = key)]</c> (and lists of <see cref="Attributes.EditorParams.ElementEditor"/>)
    /// get; the last desc registered for a key is its editor. A plugin's keys start with its ID and a '/' (<c>smartkin.notes/color</c>), it
    /// can't take TT Lab's or another plugin's: that's refused with a warning naming both. Call it on the UI thread, from the editor part's
    /// entry point
    /// </summary>
    /// <remarks>
    /// A key nothing registered gives the value its type's editor: a core part a mod carries has no editor part, and its data still shows.
    /// </remarks>
    /// <param name="key">The editor's key</param>
    /// <param name="descType">The desc's type, an <see cref="EditorDesc"/> with a constructor taking no parameters</param>
    /// <exception cref="ArgumentException">The key is empty, or the type isn't a desc made without arguments</exception>
    public static void RegisterEditor(string key, Type descType)
    {
        AddEditor(key, descType);
        DocumentMetadataCache.Clear();
    }

    // None for a key nothing registered: its values get the editors of their types. Warned about once, but for a plugin's key (one with a
    // '/'), whose editor part may well not be loaded (a core part a mod carries), told at Debug
    internal static Type? TypeOf(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        if (Editors.TryGetValue(key, out var descType))
        {
            return descType;
        }

        if (UnknownKeys.TryAdd(key, true))
        {
            Log.WriteLine($"No editor is registered for the key {key}, its values get the editors of their types", key.Contains('/') ? Log.LogType.Debug : Log.LogType.Warning);
        }

        return null;
    }

    // A list's elements' editor: a key, or the desc's type itself
    private static Type? ElementEditorOf(object? value) => value as Type ?? TypeOf(value as string);

    private static void AddEditor(string key, Type descType)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(descType);
        if (!typeof(EditorDesc).IsAssignableFrom(descType) || descType.IsAbstract || descType.GetConstructor(Type.EmptyTypes) == null)
        {
            throw new ArgumentException($"The editor of the key {key}, {descType.Name}, isn't an editor desc made without arguments", nameof(descType));
        }

        if (ExtensionLedger.Claim(KeysRegistry, key, ExtensionLedger.OwnerOf(descType), key, idKey: true))
        {
            Editors[key] = descType;
        }
    }

    internal static EditorDesc GetDesc(DocumentViewModel document, PropertyNode node)
    {
        // A list's elements can have an editor of their own, the list's is the list's
        if (node.Index != null && node.Metadata is { ContainedTypeConstructor: null, EditorParams: { } parameters }
            && parameters.TryGetValue(EditorParams.ElementEditor, out var elementEditor) && ElementEditorOf(elementEditor) is { } elementEditorType)
        {
            var desc = (EditorDesc)Activator.CreateInstance(elementEditorType)!;
            return desc with { Document = document, Node = node };
        }

        if (node.Metadata?.EditorDescType is { } metadataEditorType
            && typeof(EditorDesc).IsAssignableFrom(metadataEditorType))
        {
            var desc = (EditorDesc)Activator.CreateInstance(metadataEditorType)!;
            return desc with { Document = document, Node = node };
        }

        if (node.Metadata?.ContainedTypeConstructor != null)
        {
            var collectionDescFactory = DescFactories[typeof(CollectionMarker)];
            return collectionDescFactory(document, node);
        }

        if (node.PropertyType.IsEnum && node.PropertyType.GetCustomAttribute<FlagsAttribute>() != null)
        {
            var flagsDescFactory = DescFactories[typeof(FlagsMarker)];
            return flagsDescFactory(document, node);
        }

        if (node.PropertyType.IsEnum)
        {
            var enumsDescFactory = DescFactories[typeof(EnumMarker)];
            return enumsDescFactory(document, node);
        }

        if (DescFactories.TryGetValue(node.PropertyType, out var descFactory))
        {
            var desc = descFactory(document, node);
            return desc;
        }
        
        return new GenericEditorDesc { Document = document, Node = node };
    }

    private static void RegisterDefaultDescs()
    {
        Register<bool>((document, node) => new BoolEditorDesc { Document = document, Node = node });
        Register<SoundEffectEditorDesc>((document, node) => new SoundEffectEditorDesc { Document = document, Node = node });
        Register<CodeEditorDesc>((document, node) => new CodeEditorDesc { Document = document, Node = node });
        Register<EnumMarker>((document, node) => new EnumEditorDesc { Document = document, Node = node });
        Register<FlagsMarker>((document, node) => new FlagsEditorDesc { Document = document, Node = node });
        Register<Matrix4>((document, node) => new Matrix4EditorDesc { Document = document, Node = node });
        EDITOR_DESC_FACTORY textFieldFactory = (document, node) => new TextEditorDesc { Document = document, Node = node };
        Register<string>(textFieldFactory);
        Register<Byte>(textFieldFactory);
        Register<SByte>(textFieldFactory);
        Register<UInt16>(textFieldFactory);
        Register<Int16>(textFieldFactory);
        Register<UInt32>(textFieldFactory);
        Register<Int32>(textFieldFactory);
        Register<UInt64>(textFieldFactory);
        Register<Int64>(textFieldFactory);
        Register<UInt128>(textFieldFactory);
        Register<Int64>(textFieldFactory);
        Register<Single>(textFieldFactory);
        Register<Double>(textFieldFactory);
        Register<Decimal>(textFieldFactory);
        Register<LabURI>((document, node) => new UriLinkEditorDesc { Document = document, Node = node });
        Register<TaggedProperty>((document, node) => new TaggedPropertyEditorDesc { Document = document, Node = node });
        Register<Vector2>((document, node) => new Vector2EditorDesc { Document = document, Node = node });
        Register<Vector3>((document, node) => new Vector3EditorDesc { Document = document, Node = node });
        Register<Vector4>((document, node) => new Vector4EditorDesc { Document = document, Node = node });
        Register<VectorCharacterData>((document, node) => new VectorCharacterDataEditorDesc { Document = document, Node = node });
        Register<CollectionMarker>((document, node) => new CollectionEditorDesc { Document = document, Node = node });
    }

    private static void RegisterDefaultEditors()
    {
        AddEditor(EditorKeys.ActivatedShaders, typeof(ActivatedShadersEditorDesc));
        AddEditor(EditorKeys.Angle, typeof(AngleEditorDesc));
        AddEditor(EditorKeys.Behaviour, typeof(BehaviourEditorDesc));
        AddEditor(EditorKeys.ChunkResources, typeof(ChunkResourcesEditorDesc));
        AddEditor(EditorKeys.Code, typeof(CodeEditorDesc));
        AddEditor(EditorKeys.DefaultParticleSystem, typeof(DefaultParticleSystemEditorDesc));
        AddEditor(EditorKeys.Fog, typeof(FogEditorDesc));
        AddEditor(EditorKeys.Font, typeof(FontEditorDesc));
        AddEditor(EditorKeys.Layout, typeof(LayoutEditorDesc));
        AddEditor(EditorKeys.LightColor, typeof(LightColorEditorDesc));
        AddEditor(EditorKeys.ObjectSubType, typeof(ObjectSubTypeEditorDesc));
        AddEditor(EditorKeys.OgiAnimation, typeof(OgiAnimationEditorDesc));
        AddEditor(EditorKeys.OgiAnimations, typeof(OgiAnimationsEditorDesc));
        AddEditor(EditorKeys.ParticleBlendMode, typeof(ParticleBlendModeEditorDesc));
        AddEditor(EditorKeys.ParticleCurve, typeof(ParticleCurveEditorDesc));
        AddEditor(EditorKeys.ParticleDrawList, typeof(ParticleDrawListEditorDesc));
        AddEditor(EditorKeys.ParticleGradient, typeof(ParticleGradientEditorDesc));
        AddEditor(EditorKeys.ParticleSystem, typeof(ParticleSystemEditorDesc));
        AddEditor(EditorKeys.ParticleSystemName, typeof(ParticleSystemNameEditorDesc));
        AddEditor(EditorKeys.ParticleTexture, typeof(ParticleTextureEditorDesc));
        AddEditor(EditorKeys.Psm, typeof(PsmEditorDesc));
        AddEditor(EditorKeys.RenderBucket, typeof(RenderBucketEditorDesc));
        AddEditor(EditorKeys.SampleRate, typeof(SampleRateEditorDesc));
        AddEditor(EditorKeys.SaveIconAnimation, typeof(SaveIconAnimationEditorDesc));
        AddEditor(EditorKeys.ShaderAnimation, typeof(ShaderAnimationEditorDesc));
        AddEditor(EditorKeys.SoundEffect, typeof(SoundEffectEditorDesc));
        AddEditor(EditorKeys.SplineSample, typeof(SplineSampleEditorDesc));
        AddEditor(EditorKeys.TextFile, typeof(TextFileEditorDesc));
        AddEditor(EditorKeys.Texture, typeof(TextureEditorDesc));
        AddEditor(EditorKeys.TriggerMessageRunner, typeof(TriggerMessageRunnerEditorDesc));
    }

    private class CollectionMarker;
    private class EnumMarker;
    private class FlagsMarker;
}