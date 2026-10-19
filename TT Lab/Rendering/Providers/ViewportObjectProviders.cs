using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using TT_Lab.AssetData;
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
// with one. TT Lab's providers are found in its assembly, a plugin's come through Register or RegisterFrom
public static class ViewportObjectProviders
{
    private static readonly ConcurrentDictionary<Type, IViewportObjectProvider> Providers = new();
    private static readonly HashSet<Assembly> Searched = [];
    private static readonly object Registering = new();

    static ViewportObjectProviders()
    {
        RegisterFrom(typeof(ViewportObjectProviders).Assembly);
    }

    public static void Register(IViewportObjectProvider provider)
    {
        CheckModelType(provider);
        lock (Registering)
        {
            Add(provider);
        }
    }

    // Every provider class of the assembly, made with its parameterless constructor, or none of them when one can't be. An assembly is
    // searched once
    public static void RegisterFrom(Assembly assembly)
    {
        lock (Registering)
        {
            if (Searched.Contains(assembly))
            {
                return;
            }

            var providers = TypesOf(assembly)
                .Where(type => type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } && typeof(IViewportObjectProvider).IsAssignableFrom(type))
                .Select(Make)
                .ToList();
            providers.ForEach(CheckModelType);
            providers.ForEach(Add);
            Searched.Add(assembly);
        }
    }

    public static List<ViewportObject> Of(IDocumentModel model, ViewportContext viewportContext, PropertyNode property)
    {
        for (var type = model.GetType(); type != null; type = type.BaseType)
        {
            if (Providers.TryGetValue(type, out var provider))
            {
                return provider.GetViewportObjects(model, viewportContext, property);
            }
        }

        // Data whose objects its own override still makes, until every kind of data has a provider
        return model is AbstractAssetData data ? data.GetViewportObjects(viewportContext, property) : [];
    }

    // Only the provider registered for the type itself, not one of its base classes'
    internal static IViewportObjectProvider? ProviderFor(Type type)
    {
        return Providers.GetValueOrDefault(type);
    }

    // Refused in every build: providers go by a model's class and its base classes, one of an interface would never be asked
    private static void CheckModelType(IViewportObjectProvider provider)
    {
        if (provider.ModelType.IsInterface)
        {
            throw new ArgumentException($"{provider.ModelType.Name} is an interface: a model's objects go by its class and its base classes, register a class");
        }
    }

    private static void Add(IViewportObjectProvider provider)
    {
        Debug.Assert(!Providers.ContainsKey(provider.ModelType), $"{provider.ModelType.Name}'s viewport objects have two providers, the last one is used");
        Providers[provider.ModelType] = provider;
    }

    private static IViewportObjectProvider Make(Type type)
    {
        if (type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes) == null)
        {
            throw new InvalidOperationException($"{type.FullName} has no parameterless constructor, a provider found in its assembly needs one");
        }

        return (IViewportObjectProvider)Activator.CreateInstance(type, nonPublic: true)!;
    }

    private static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            Log.WriteLine($"{assembly.GetName().Name} has types that don't load, no viewport objects are provided by them: {ex.LoaderExceptions.FirstOrDefault()?.Message}",
                Log.LogType.Warning);
            return ex.Types.OfType<Type>();
        }
    }
}
