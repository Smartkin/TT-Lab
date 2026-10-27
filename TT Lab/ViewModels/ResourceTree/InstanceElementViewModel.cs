using System;
using TT_Lab.Assets;

namespace TT_Lab.ViewModels.ResourceTree;

internal delegate void DuplicateEventHandler(InstanceElementViewModel sender, ResourceTreeElementViewModel duplicate);

internal abstract class InstanceElementViewModel : ResourceTreeElementViewModel
{
    public event DuplicateEventHandler? OnDuplicate;
    protected ResourceTreeElementViewModel? Duplicate;
    
    protected InstanceElementViewModel(LabURI asset, ResourceTreeElementViewModel? parent = null) : base(asset, parent)
    {
    }

    protected internal virtual void DuplicateInstance()
    {
        OnDuplicate?.Invoke(this, Duplicate!);
        Duplicate = null;
    }
}