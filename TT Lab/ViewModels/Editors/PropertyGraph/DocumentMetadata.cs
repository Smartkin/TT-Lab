using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Plugins;
using TT_Lab.ViewModels.Editors.Descs;

namespace TT_Lab.ViewModels.Editors.PropertyGraph;

internal record DocumentMetadata : EditorMetadata
{
    public PropertyMetadata[] Properties { get; }

    public DocumentMetadata(Type type, bool searchAllAttributes = false)
    {
        Editable = type.GetCustomAttribute<EditableAttribute>();
        EditorDescType = DescTypeOf(Editable);
        EditorParams = type.GetCustomAttributes<EditorParamAttribute>().ToDictionary(x => x.Param, x => x.Value);
        EditorParamWrappers = type.GetCustomAttributes<EditorParamWrapperBaseAttribute>().ToArray();
        // A type follows no fields of its own, its properties do
        FieldReactors = [];

        if (type.IsAssignableTo(typeof(IList)))
        {
            Properties = [];
            return;
        }
        
        var editableProps = new List<PropertyMetadata>();

        foreach (var property in InDeclarationOrder(type.GetProperties()))
        {
            var editableAttribute = property.GetCustomAttribute<EditableAttribute>();
            if (editableAttribute == null && !searchAllAttributes)
            {
                continue;
            }
            
            // Skip this[index] or this[string] properties
            if (property.Name == "Item" && searchAllAttributes)
            {
                continue;
            }

            Func<object>? containedTypeConstructor = null;
            if (property.PropertyType.IsGenericType || property.PropertyType.IsArray)
            {
                var containedType = property.PropertyType.GetElementType() ?? property.PropertyType.GetGenericArguments().FirstOrDefault();
                if (containedType != null)
                {
                    containedTypeConstructor = GetTypeFactory(containedType);
                    // Build metadata for contained type if not yet
                    DocumentMetadataCache.Get(containedType);
                }

                if (property.PropertyType.IsAssignableTo(typeof(IList)) && searchAllAttributes)
                {
                    var foreignList = ForeignPropertyAttributes.Of(property);
                    editableProps.Add(new PropertyMetadata
                    {
                        PropertyInfo = property,
                        ContainedTypeConstructor = containedTypeConstructor,
                        EditorDescType = null,
                        Editable = foreignList.OfType<EditableAttribute>().FirstOrDefault(),
                        EditorParams = foreignList.OfType<EditorParamAttribute>().ToDictionary(x => x.Param, x => x.Value),
                        EditorParamWrappers = foreignList.OfType<EditorParamWrapperBaseAttribute>().ToArray(),
                        FieldReactors = ReactorsOf(property, foreignList)
                    });
                    continue;
                }
            }

            if (searchAllAttributes)
            {
                // Circular dependency handling
                if (type == property.PropertyType)
                {
                    editableProps.Add(new PropertyMetadata
                    {
                        PropertyInfo = property,
                        ContainedTypeConstructor = containedTypeConstructor,
                        EditorDescType = EditorDescType,
                        Editable = Editable,
                        EditorParams = EditorParams,
                        EditorParamWrappers = EditorParamWrappers,
                        FieldReactors = FieldReactors
                    });
                    continue;
                }
                
                var metadata = DocumentMetadataCache.Get(property.PropertyType, true);
                var foreign = ForeignPropertyAttributes.Of(property);
                var foreignEditable = foreign.OfType<EditableAttribute>().FirstOrDefault();
                var foreignReactors = ReactorsOf(property, foreign);
                editableProps.Add(new PropertyMetadata
                {
                    PropertyInfo = property,
                    ContainedTypeConstructor = containedTypeConstructor,
                    EditorDescType = DescTypeOf(foreignEditable) ?? metadata.EditorDescType,
                    Editable = foreignEditable ?? metadata.Editable,
                    EditorParams = ParamsOver(metadata.EditorParams, foreign),
                    EditorParamWrappers = [..metadata.EditorParamWrappers, ..foreign.OfType<EditorParamWrapperBaseAttribute>()],
                    FieldReactors = foreignReactors.Count == 0 ? metadata.FieldReactors : Merge(metadata.FieldReactors, foreignReactors)
                });
            }
            else
            {
                var typeConstructors = new Dictionary<Type, Func<object?>>();
                if (editableAttribute!.IsConstructible)
                {
                    var typeTree = InheritanceTreeBuilder.BuildTree(property.PropertyType);
                    typeConstructors = InheritanceTreeBuilder.GetAllFactories(typeTree);
                }
                editableProps.Add(new PropertyMetadata
                {
                    PropertyInfo = property,
                    ContainedTypeConstructor = containedTypeConstructor,
                    TypeConstructors = typeConstructors,
                    EditorDescType = DescTypeOf(editableAttribute),
                    Editable = editableAttribute,
                    EditorParams = property.GetCustomAttributes<EditorParamAttribute>().ToDictionary(x => x.Param, x => x.Value),
                    EditorParamWrappers = property.GetCustomAttributes<EditorParamWrapperBaseAttribute>().ToArray(),
                    // The data's own fields are its read rules, what else follows a field is a linked field set's
                    FieldReactors = ReactorsOf(property, property.GetCustomAttributes<ReadWhenAttribute>())
                });
            }
            
        }
        
        Properties = editableProps.ToArray();
    }
    
    // The desc of the editor's key
    private static Type? DescTypeOf(EditableAttribute? editable) => EditorDescRegistry.TypeOf(editable?.Editor);

    // Reflection gives properties in no promised order: the inspector lays them out as they're declared, a base class's before its
    // subclasses'
    private static IEnumerable<PropertyInfo> InDeclarationOrder(IEnumerable<PropertyInfo> properties)
    {
        return properties.OrderBy(property => InheritanceDepth(property.DeclaringType)).ThenBy(property => property.MetadataToken);
    }

    private static int InheritanceDepth(Type? type)
    {
        var depth = 0;
        for (var current = type?.BaseType; current != null; current = current.BaseType)
        {
            depth++;
        }

        return depth;
    }

    // The fields the property follows and what their changes do: its read rules ([ReadWhen], a ReadRuleChange each) and what the linked
    // field sets link it to. A foreign type's property has ForeignPropertyAttributes' attributes, whose [EditorLinkedField]s count too: the
    // attribute is TT Lab's like the table, the data (the core's) can't name it. A plugin's changes and rules are guarded (PluginFieldChange,
    // ReadRuleChange): what they throw costs only what they'd do
    private static Dictionary<string, List<IFieldChange>> ReactorsOf(PropertyInfo property, IEnumerable<Attribute> attributes)
    {
        var reactors = GetFieldReactors(attributes);
        foreach (var link in LinkedFields.Of(property))
        {
            AddReactor(reactors, link.LinkedField, link.Change);
        }

        return reactors;
    }

    private static Dictionary<string, List<IFieldChange>> Merge(Dictionary<string, List<IFieldChange>> first, Dictionary<string, List<IFieldChange>> second)
    {
        var result = first.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
        foreach (var (field, reactors) in second)
        {
            if (!result.TryGetValue(field, out var list))
            {
                list = [];
                result[field] = list;
            }

            list.AddRange(reactors);
        }

        return result;
    }

    // A foreign type's property's own parameters (ForeignPropertyAttributes') over its type's, which the cache shares and are never changed
    private static Dictionary<string, object> ParamsOver(Dictionary<string, object> typeParams, IEnumerable<Attribute> foreign)
    {
        var own = foreign.OfType<EditorParamAttribute>().ToList();
        if (own.Count == 0)
        {
            return typeParams;
        }

        var result = new Dictionary<string, object>(typeParams);
        foreach (var param in own)
        {
            result[param.Param] = param.Value;
        }

        return result;
    }

    private static Dictionary<string, List<IFieldChange>> GetFieldReactors(IEnumerable<Attribute> attributes)
    {
        var result = new Dictionary<string, List<IFieldChange>>();
        foreach (var attribute in attributes)
        {
            switch (attribute)
            {
                case EditorLinkedFieldAttribute link:
                    var change = (IFieldChange)GetTypeFactory(link.ActionChange)();
                    AddReactor(result, link.LinkedField, PluginFieldChange.Of(change, ExtensionLedger.PluginHolding(change)));
                    break;
                case ReadWhenAttribute read:
                    AddReactor(result, read.LinkedField, new ReadRuleChange((IReadRule)GetTypeFactory(read.Rule)()));
                    break;
            }
        }

        return result;
    }

    private static void AddReactor(Dictionary<string, List<IFieldChange>> reactors, string linkedField, IFieldChange reactor)
    {
        if (!reactors.TryGetValue(linkedField, out var list))
        {
            list = [];
            reactors[linkedField] = list;
        }

        list.Add(reactor);
    }

    internal class TypeFactoryNode
    {
        public Type Type { get; init; }
        public Func<object>? Factory { get; set; }
        public List<TypeFactoryNode> Children { get; set; } = [];
    }

    // Documents load on the task pool, two of them building the metadata of their types at once wrote this from two threads
    private static readonly ConcurrentDictionary<Type, Func<object>> ConstructorCache = new();
    /// <summary>
    /// What makes the elements of the type that get put into lists, in place of its parameterless constructor
    /// </summary>
    public static void RegisterFactory<T>(Func<T> factory) where T : class
    {
        ConstructorCache[typeof(T)] = factory;
    }

    /// <summary>
    /// What makes a value of the type the way the inspector makes list elements, none for a type without a parameterless constructor
    /// </summary>
    internal static Func<object>? FactoryOf(Type type)
    {
        if (ConstructorCache.TryGetValue(type, out var factory))
        {
            return factory;
        }

        if (type.IsAbstract || type.IsInterface || (!type.IsValueType && type != typeof(string) && type.GetConstructor(Type.EmptyTypes) == null))
        {
            return null;
        }

        return GetTypeFactory(type);
    }

    private static Func<object> GetTypeFactory(Type type)
    {
        if (ConstructorCache.TryGetValue(type, out var result))
        {
            return result;
        }
        
        if (type.IsValueType || type == typeof(string) || type == typeof(decimal))
        {
            result = Expression.Lambda<Func<object>>(
                    Expression.Convert(Expression.Default(type),
                        typeof(object))
                ).Compile();
        }
        else
        {
            var constructor = type.GetConstructor(Type.EmptyTypes)!;
            var newExpression = Expression.New(constructor);
            result = Expression.Lambda<Func<object>>(newExpression).Compile();
        }
        
        ConstructorCache[type] = result;
        return result;
    }

    private static class InheritanceTreeBuilder
    {
        public static TypeFactoryNode BuildTree(Type type)
        {
            // Nothing derives from a sealed type or a value type: looking through every loaded type for what does took a third of a second
            // the first time (a behaviour graph's sealed blueprint layout, on its editor's first opening)
            var allTypes = type.IsSealed || type.IsValueType
                ? []
                : AppDomain.CurrentDomain.GetAssemblies().SelectMany(a => a.GetTypes()).Where(t => type.IsAssignableFrom(t) && t != type).ToList();
            var lookup = allTypes.ToLookup(t => t.BaseType);

            return new TypeFactoryNode
            {
                Type = type,
                Factory = (type.IsAbstract || type.IsInterface) ? null : GetTypeFactory(type),
                Children = lookup[type].Select(BuildNode).ToList()
            };

            TypeFactoryNode BuildNode(Type baseType)
            {
                return new TypeFactoryNode
                {
                    Type = baseType,
                    Factory = (baseType.IsAbstract || baseType.IsInterface) ? null : GetTypeFactory(baseType),
                    Children = lookup[baseType].Select(BuildNode).ToList()
                };
            }
        }

        public static Dictionary<Type, Func<object?>> GetAllFactories(TypeFactoryNode node)
        {
            var factories = new Dictionary<Type, Func<object?>>();
            TraverseFactoryTree(node, factories);
            return factories;
        }

        private static void TraverseFactoryTree(TypeFactoryNode node, Dictionary<Type, Func<object?>> factories)
        {
            if (node.Factory != null)
            {
                factories[node.Type] = node.Factory;
            }

            foreach (var child in node.Children)
            {
                TraverseFactoryTree(child, factories);
            }
        }
    }
    
}