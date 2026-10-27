using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using TT_Lab.AssetData;
using TT_Lab.Plugins;
using TT_Lab.Util;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

/// <summary>
/// What a viewport shows of a document model of its type; derive from <see cref="ViewportObjectProvider{TModel}"/>
/// </summary>
public interface IViewportObjectProvider
{
    /// <summary>
    /// The class of the models it shows, and of the classes deriving from it that have no provider of their own
    /// </summary>
    Type ModelType { get; }

    /// <summary>
    /// The objects the viewport shows of the model (see <see cref="ViewportObjectProvider{TModel}.GetViewportObjects"/>)
    /// </summary>
    List<ViewportObject> GetViewportObjects(IDocumentModel model, ViewportContext viewportContext, PropertyNode property);
}

/// <summary>
/// What a viewport shows of a document model of its type (a plugin's asset data): TT Lab finds the providers of a plugin's editor
/// assembly as it loads it (a public class with a constructor taking no parameters) and asks the one of a model's class or the nearest of
/// its base classes with one
/// </summary>
/// <example>
/// The sample plugin's note, a marker of its color the gizmo moves:
/// <code>
/// public sealed class NoteObjects : ViewportObjectProvider&lt;NoteData&gt;
/// {
///     public override List&lt;ViewportObject&gt; GetViewportObjects(NoteData note, ViewportContext viewportContext, PropertyNode property)
///     {
///         var marker = ViewportVisuals.Marker(viewportContext, note.GetOwner().FullDataPath, Color.FromArgb(unchecked((int)(0xFF000000 | note.Color))));
///         marker.SetPosition(new vec3(note.Position.X, note.Position.Y, note.Position.Z));
///         var color = property.Find($"[data].AssetData.{nameof(NoteData.Color)}");
///         return
///         [
///             new ViewportObject(marker, property.Path, property)
///             {
///                 Position = property.Find($"[data].AssetData.{nameof(NoteData.Position)}"),
///                 Category = ViewportObjectCategory.Other,
///                 RenderDependencies = color != null ? [color] : [],
///                 Refresh = () => false,
///             },
///         ];
///     }
/// }
/// </code>
/// </example>
/// <typeparam name="TModel">The class of the models it shows</typeparam>
public abstract class ViewportObjectProvider<TModel> : IViewportObjectProvider where TModel : class, IDocumentModel
{
    /// <summary>
    /// A provider, made once by TT Lab with the deriving class's constructor taking no parameters
    /// </summary>
    protected ViewportObjectProvider()
    {
    }

    /// <summary>
    /// <typeparamref name="TModel"/>
    /// </summary>
    public Type ModelType => typeof(TModel);

    /// <summary>
    /// The objects the viewport shows of the model, each with the nodes of the document the gizmo edits and what else its visuals use. Called
    /// on the viewport's render thread as the scene is built and whenever the model's objects are made again (a dependency changed and
    /// <see cref="ViewportObject.Refresh"/> said so, elements put into or taken out of its lists): read the model and its nodes, make the
    /// visuals with <see cref="ViewportVisuals"/>, change nothing of the document. What a plugin's provider throws is logged once and the
    /// model shows nothing
    /// </summary>
    /// <param name="model">The model, an asset's data</param>
    /// <param name="viewportContext">The viewport the objects are of</param>
    /// <param name="property">The model's node in the document's graph: an asset's own document's root, a chunk's resource's link (the
    /// data's nodes under <c>[data].AssetData</c>)</param>
    public abstract List<ViewportObject> GetViewportObjects(TModel model, ViewportContext viewportContext, PropertyNode property);

    List<ViewportObject> IViewportObjectProvider.GetViewportObjects(IDocumentModel model, ViewportContext viewportContext, PropertyNode property)
    {
        return GetViewportObjects((TModel)model, viewportContext, property);
    }
}

/// <summary>
/// The providers of what a viewport shows of a document model: the provider registered for its class or the nearest of its base classes
/// with one, a model without one shows nothing (the core's data has no viewport code). TT Lab's and a plugin editor assembly's providers are
/// found by TT Lab; <see cref="Register"/> adds one made otherwise
/// </summary>
public static class ViewportObjectProviders
{
    private static readonly ConcurrentDictionary<Type, IViewportObjectProvider> Providers = new();
    private static readonly RegistryEntries<IViewportObjectProvider> Entries = new();
    private static readonly object Registering = new();

    static ViewportObjectProviders()
    {
        ExtensionLedger.AddRegistry(nameof(ViewportObjectProviders), key => Providers.TryRemove((Type)key, out _));
        using var ttLab = ExtensionLedger.AsTtLab();
        RegisterFrom(typeof(ViewportObjectProviders).Assembly);
    }

    internal static ICollection<IViewportObjectProvider> Registered => Providers.Values;

    /// <summary>
    /// Adds a provider, owned by the plugin whose load context holds its class; TT Lab already registered every provider class of a plugin's
    /// editor assembly. A plugin can't take the place of the provider TT Lab or another plugin has for a type: that's refused with a warning
    /// naming both. Call it on the UI thread, from the editor part's entry point
    /// </summary>
    /// <exception cref="ArgumentException">The provider's model type is an interface: models are looked up by their classes</exception>
    public static void Register(IViewportObjectProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (WhyRefused(provider) is { } refusal)
        {
            throw new ArgumentException($"{refusal}, register a class");
        }

        lock (Registering)
        {
            Add(provider);
        }
    }

    // Every provider class of the assembly, made with its constructor without parameters; one that can't be made or registered is logged and
    // the rest registered (RegistryEntries). An assembly is searched once
    internal static void RegisterFrom(Assembly assembly)
    {
        lock (Registering)
        {
            foreach (var provider in Entries.Search(assembly))
            {
                if (WhyRefused(provider) is { } refusal)
                {
                    Log.WriteLine($"{provider.GetType().FullName} isn't registered: {refusal}", Log.LogType.Error);
                    continue;
                }

                Add(provider);
            }
        }
    }

    // A plugin's provider that throws is logged once, the model shows nothing
    internal static List<ViewportObject> Of(IDocumentModel model, ViewportContext viewportContext, PropertyNode property)
    {
        for (var type = model.GetType(); type != null; type = type.BaseType)
        {
            if (Providers.TryGetValue(type, out var provider))
            {
                return PluginCallbacks.Call(ExtensionLedger.OwnerOfKey(nameof(ViewportObjectProviders), type), $"the viewport objects of {type.Name}",
                    () => provider.GetViewportObjects(model, viewportContext, property), () => []);
            }
        }

        return [];
    }

    // Only the provider registered for the type itself, not one of its base classes'
    internal static IViewportObjectProvider? ProviderFor(Type type)
    {
        return Providers.GetValueOrDefault(type);
    }

    // Providers go by a model's class and its base classes, one of an interface would never be asked
    private static string? WhyRefused(IViewportObjectProvider provider)
    {
        return provider.ModelType.IsInterface ? $"{provider.ModelType.Name} is an interface: a model's objects go by its class and its base classes" : null;
    }

    // A plugin's provider is its own, it can't take the place of one TT Lab or another plugin has for a type
    private static void Add(IViewportObjectProvider provider)
    {
        var owner = ExtensionLedger.OwnerOf(provider);
        Debug.Assert(owner != null || !Providers.ContainsKey(provider.ModelType), $"{provider.ModelType.Name}'s viewport objects have two providers, the last one is used");
        if (ExtensionLedger.Claim(nameof(ViewportObjectProviders), provider.ModelType, owner, provider.ModelType.Name))
        {
            Providers[provider.ModelType] = provider;
        }
    }
}
