using System.Collections.Generic;

namespace TT_Lab.ViewModels.Editors.PropertyGraph;

internal static class PropertyNodeLists
{
    /// <summary>
    /// The list's node made to hold the values: its elements past them taken out, the others set and the missing ones put in, so the
    /// history puts it back
    /// </summary>
    public static void SetElements<T>(PropertyNode? list, IReadOnlyList<T> values) where T : notnull
    {
        if (list == null)
        {
            return;
        }

        while (list.Children.Count > values.Count)
        {
            list.RemoveElement(list.Children[^1]);
        }

        for (var index = 0; index < values.Count; index++)
        {
            if (index < list.Children.Count)
            {
                list.Children[index].SetValue(values[index]);
            }
            else
            {
                list.InsertElement(index, values[index]);
            }
        }
    }
}
