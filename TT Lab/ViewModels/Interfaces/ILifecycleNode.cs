using System.Collections.Generic;

namespace TT_Lab.ViewModels.Interfaces;

internal interface ILifecycleNode
{
    IReadOnlyList<ILifecycleNode> Dependencies { get; }

    void Initialize();
}