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

// What a viewport shows of a document model of its type, the property being the model's node in the document's graph
public interface IViewportObjectProvider
{
    Type ModelType { get; }

    List<ViewportObject> GetViewportObjects(IDocumentModel model, ViewportContext viewportContext, PropertyNode property);
}

public abstract class ViewportObjectProvider<TModel> : IViewportObjectProvider where TModel : class, IDocumentModel
{
    public Type ModelType => typeof(TModel);

    public abstract List<ViewportObject> GetViewportObjects(TModel model, ViewportContext viewportContext, PropertyNode property);

    List<ViewportObject> IViewportObjectProvider.GetViewportObjects(IDocumentModel model, ViewportContext viewportContext, PropertyNode property)
    {
        return GetViewportObjects((TModel)model, viewportContext, property);
    }
}

// The objects a viewport shows of a document model come from the provider registered for its class or the nearest of its base classes
// with one, a model without one shows nothing (the core's data has no viewport code). TT Lab's providers are found in its assembly, a
// plugin's come through Register or RegisterFrom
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
