using System;
using Caliburn.Micro;
using TT_Lab.Attributes;
using TT_Lab.Util;
using TT_Lab.ViewModels.Interfaces;
using Twinsanity.TwinsanityInterchange.Enumerations;

namespace TT_Lab.ViewModels.Composite;

internal class InstanceStateFlagsViewModel : Screen, IDirtyMarker
{
    private Enums.InstanceState _stateFlags;
    private DirtyTracker _dirtyTracker;
    

    public InstanceStateFlagsViewModel(Enums.InstanceState stateFlags)
    {
        _stateFlags = stateFlags;
        _dirtyTracker = new DirtyTracker(this);
    }
    
    [MarkDirty]
    public UInt32 StateFlags
    {
        get
        {
            return (UInt32)_stateFlags;
        }
        set
        {
            var flags = MiscUtils.ConvertEnum<Enums.InstanceState>(value);
            if (flags != _stateFlags)
            {
                _stateFlags = flags;
                NotifyOfPropertyChange();
                NotifyOfPropertyChange(nameof(IsDeactivated));
                NotifyOfPropertyChange(nameof(CollisionActive));
                NotifyOfPropertyChange(nameof(Visible));
                NotifyOfPropertyChange(nameof(ReceivesTriggerSignals));
                NotifyOfPropertyChange(nameof(CanDamageCharacter));
                NotifyOfPropertyChange(nameof(CanAlwaysDamageCharacter));
                NotifyOfPropertyChange(nameof(ShadowActive));
                NotifyOfPropertyChange(nameof(CarriesRiders));
                NotifyOfPropertyChange(nameof(TracksMovement));
                NotifyOfPropertyChange(nameof(PersistentFlag));
                NotifyOfPropertyChange(nameof(FlagInChunkStore));
                NotifyOfPropertyChange(nameof(SolidToBodySlam));
                NotifyOfPropertyChange(nameof(SolidToSlide));
                NotifyOfPropertyChange(nameof(SolidToSpin));
                NotifyOfPropertyChange(nameof(SolidToTwinSlam));
                NotifyOfPropertyChange(nameof(SolidToThrownCortex));
                NotifyOfPropertyChange(nameof(Targettable));
                NotifyOfPropertyChange(nameof(BulletsBounceBack));
                NotifyOfPropertyChange(nameof(SnapsToGround));
                NotifyOfPropertyChange(nameof(SoftFlag19));
                NotifyOfPropertyChange(nameof(SoftFlag20));
                NotifyOfPropertyChange(nameof(SoftFlag21));
                NotifyOfPropertyChange(nameof(SoftFlag22));
                NotifyOfPropertyChange(nameof(SoftFlag23));
                NotifyOfPropertyChange(nameof(SoftFlag24));
                NotifyOfPropertyChange(nameof(SoftFlag25));
                NotifyOfPropertyChange(nameof(SoftFlag26));
                NotifyOfPropertyChange(nameof(SoftFlag27));
                NotifyOfPropertyChange(nameof(SoftFlag28));
                NotifyOfPropertyChange(nameof(SoftFlag29));
                NotifyOfPropertyChange(nameof(SoftFlag30));
                NotifyOfPropertyChange(nameof(SoftFlag31));
            }
        }
    }
    [MarkDirty]
    public Boolean IsDeactivated
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.Deactivated);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.Deactivated, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean CollisionActive
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.CollisionActive);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.CollisionActive, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean Visible
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.Visible);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.Visible, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean ReceivesTriggerSignals
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.ReceivesTriggerSignals);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.ReceivesTriggerSignals, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean CanDamageCharacter
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.CanDamageCharacter);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.CanDamageCharacter, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean CanAlwaysDamageCharacter
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.CanAlwaysDamageCharacter);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.CanAlwaysDamageCharacter, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean ShadowActive
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.ShadowActive);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.ShadowActive, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean CarriesRiders
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.CarriesRiders);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.CarriesRiders, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean TracksMovement
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.TracksMovement);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.TracksMovement, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean PersistentFlag
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.PersistentFlag);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.PersistentFlag, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean FlagInChunkStore
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.FlagInChunkStore);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.FlagInChunkStore, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SolidToBodySlam
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SolidToBodySlam);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SolidToBodySlam, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SolidToSlide
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SolidToSlide);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SolidToSlide, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SolidToSpin
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SolidToSpin);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SolidToSpin, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SolidToTwinSlam
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SolidToTwinSlam);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SolidToTwinSlam, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SolidToThrownCortex
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SolidToThrownCortex);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SolidToThrownCortex, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean Targettable
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.Targettable);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.Targettable, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean BulletsBounceBack
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.BulletsBounceBack);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.BulletsBounceBack, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SnapsToGround
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SnapsToGround);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SnapsToGround, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag19
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag19);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag19, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag20
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag20);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag20, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag21
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag21);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag21, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag22
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag22);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag22, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag23
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag23);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag23, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag24
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag24);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag24, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag25
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag25);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag25, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag26
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag26);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag26, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag27
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag27);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag27, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag28
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag28);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag28, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag29
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag29);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag29, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag30
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag30);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag30, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }
    [MarkDirty]
    public Boolean SoftFlag31
    {
        get => _stateFlags.HasFlag(Enums.InstanceState.SoftFlag31);
        set
        {
            _stateFlags = _stateFlags.ChangeFlag(Enums.InstanceState.SoftFlag31, value);
                
            NotifyOfPropertyChange(nameof(StateFlags));
        }
    }

    public void ResetDirty()
    {
        _dirtyTracker.ResetDirty();
    }

    public bool IsDirty => _dirtyTracker.IsDirty;
}