using System;
using TT_Lab.AssetData.Instance;
using TT_Lab.Attributes;

namespace TT_Lab.ViewModels.Editors.PropertyGraph.Fields;

// A trigger's header and the fields the editor shows of it, its kind, message bits and polling bit, follow each other
internal sealed class TriggerDataFields : LinkedFieldSet<TriggerData>
{
    public TriggerDataFields()
    {
        Link(nameof(TriggerData.Header), nameof(TriggerData.OnEnterOnceEnabled), new Trigger1HeaderController());
        Link(nameof(TriggerData.Header), nameof(TriggerData.OnEnterEnabled), new Trigger2HeaderController());
        Link(nameof(TriggerData.Header), nameof(TriggerData.OnStayEnabled), new Trigger3HeaderController());
        Link(nameof(TriggerData.Header), nameof(TriggerData.OnExitEnabled), new Trigger4HeaderController());
        Link(nameof(TriggerData.Header), nameof(TriggerData.Kind), new KindHeaderController());
        Link(nameof(TriggerData.Header), nameof(TriggerData.NotPolled), new NotPolledHeaderController());
        Link(nameof(TriggerData.Kind), nameof(TriggerData.Header), new HeaderKindController());
        Link(nameof(TriggerData.NotPolled), nameof(TriggerData.Header), new HeaderNotPolledController());
        Link(nameof(TriggerData.OnEnterOnceEnabled), nameof(TriggerData.Header), new HeaderTrigger1Controller());
        Link(nameof(TriggerData.OnEnterEnabled), nameof(TriggerData.Header), new HeaderTrigger2Controller());
        Link(nameof(TriggerData.OnStayEnabled), nameof(TriggerData.Header), new HeaderTrigger3Controller());
        Link(nameof(TriggerData.OnExitEnabled), nameof(TriggerData.Header), new HeaderTrigger4Controller());
    }

    private class KindHeaderController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            listener.SetValue(listener.GetValue<UInt32>() & 0xFFFFFF00 | linkedViewModel.GetValue<Byte>());
        }
    }

    private class HeaderKindController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            listener.SetValue((Byte)linkedViewModel.GetValue<UInt32>());
        }
    }

    private class NotPolledHeaderController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = listener.GetValue<UInt32>() & ~(1U << 0xC);
            listener.SetValue(linkedViewModel.GetValue<bool>() ? data | 1U << 0xC : data);
        }
    }

    private class HeaderNotPolledController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            listener.SetValue((linkedViewModel.GetValue<UInt32>() >> 0xC & 0x1) != 0);
        }
    }

    private class Trigger1HeaderController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = listener.GetValue<UInt32>();
            if (linkedViewModel.GetValue<bool>())
            {
                data |= 1 << 0xB;
            }
            else
            {
                var mask = ~(1 << 0xB);
                data &= (UInt32)mask;
            }

            listener.SetValue(data);
        }
    }

    private class HeaderTrigger1Controller : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = linkedViewModel.GetValue<UInt32>();
            listener.SetValue((data >> 0xB & 0x1) != 0);
        }
    }

    private class Trigger2HeaderController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = listener.GetValue<UInt32>();
            if (linkedViewModel.GetValue<bool>())
            {
                data |= 1 << 0x8;
            }
            else
            {
                var mask = ~(1 << 0x8);
                data &= (UInt32)mask;
            }

            listener.SetValue(data);
        }
    }

    private class HeaderTrigger2Controller : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = linkedViewModel.GetValue<UInt32>();
            listener.SetValue((data >> 0x8 & 0x1) != 0);
        }
    }

    private class Trigger3HeaderController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = listener.GetValue<UInt32>();
            if (linkedViewModel.GetValue<bool>())
            {
                data |= 1 << 0x9;
            }
            else
            {
                var mask = ~(1 << 0x9);
                data &= (UInt32)mask;
            }

            listener.SetValue(data);
        }
    }

    private class HeaderTrigger3Controller : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = linkedViewModel.GetValue<UInt32>();
            listener.SetValue((data >> 0x9 & 0x1) != 0);
        }
    }

    private class Trigger4HeaderController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = listener.GetValue<UInt32>();
            if (linkedViewModel.GetValue<bool>())
            {
                data |= 1 << 0xA;
            }
            else
            {
                var mask = ~(1 << 0xA);
                data &= (UInt32)mask;
            }

            listener.SetValue(data);
        }
    }

    private class HeaderTrigger4Controller : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = linkedViewModel.GetValue<UInt32>();
            listener.SetValue((data >> 0xA & 0x1) != 0);
        }
    }
}
