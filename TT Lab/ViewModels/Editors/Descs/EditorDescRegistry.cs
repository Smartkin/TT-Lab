using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Attributes;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.ViewModels.Editors.Descs;

using EDITOR_DESC_FACTORY = Func<DocumentViewModel, PropertyNode, EditorDesc>;

public static class EditorDescRegistry
{
    private static readonly Dictionary<Type, EDITOR_DESC_FACTORY> DescFactories = new();
    // The editors data names by key ([Editable(Editor = ...)], EditorParams.ElementEditor), TT Lab's EditorKeys and what plugins add
    private static readonly ConcurrentDictionary<string, Type> Editors = new();
    private static readonly ConcurrentDictionary<string, bool> UnknownKeys = new();

    static EditorDescRegistry()
    {
        RegisterDefaultDescs();
        RegisterDefaultEditors();
    }

    public static void Register<T>(EDITOR_DESC_FACTORY factory) => Register(typeof(T), factory);
    
    public static void Register(Type propertyType, EDITOR_DESC_FACTORY factory)
    {
        DescFactories[propertyType] = factory;
    }

    // The last desc registered for a key is its editor. Metadata keeps the descs of the keys it was made with, so it's made again after a
    // key is registered (a plugin's, once documents were opened)
    public static void RegisterEditor(string key, Type descType)
    {
        AddEditor(key, descType);
        DocumentMetadataCache.Clear();
    }

    // None for a key nothing registered, which is warned about once: its values get the editors of their types
    public static Type? TypeOf(string? key)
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
            Log.WriteLine($"No editor is registered for the key {key}, its values get the editors of their types", Log.LogType.Warning);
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

        Editors[key] = descType;
    }

    public static EditorDesc GetDesc(DocumentViewModel document, PropertyNode node)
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