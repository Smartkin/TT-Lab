using TT_Lab.Util;

namespace TT_Lab.ViewModels.Interfaces;

internal interface IHaveChildrenEditors : IDirtyMarker
{
    DirtyTracker DirtyTracker { get; }
}