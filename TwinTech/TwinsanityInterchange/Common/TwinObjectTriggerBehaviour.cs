using System;

namespace Twinsanity.TwinsanityInterchange.Common
{
    /// <summary>
    /// A trigger message an object's instances answer (the game's TriggerBehaviour): the message, the behaviour starter it runs and the
    /// runner of the instance's two it starts on
    /// </summary>
    public class TwinObjectTriggerBehaviour
    {
        public UInt16 MessageID { get; set; }
        /// <summary>
        /// The behaviour starter's ID (the one before its graph's, but for two of the game's starters)
        /// </summary>
        public UInt16 Starter { get; set; }
        /// <summary>
        /// Which of the instance's two behaviour runners the behaviour starts on: 0 its main one (where its spawn script runs), 1 its second
        /// </summary>
        public Byte BehaviourRunner { get; set; }
        /// <summary>
        /// Bits 25-31, never read: the Xbox version sets every one of them
        /// </summary>
        public Byte UnusedBits { get; set; }

        public TwinObjectTriggerBehaviour() { }

        public TwinObjectTriggerBehaviour(UInt32 value)
        {
            MessageID = (UInt16)(value & 0x3FF);
            Starter = (UInt16)(value >> 0xA & 0x3FFF);
            BehaviourRunner = (Byte)(value >> 0x18 & 0x1);
            UnusedBits = (Byte)(value >> 0x19 & 0x7F);
        }

        public UInt32 Compress()
        {
            // The message has 10 bits, more went into the starter's
            UInt32 result = (UInt32)(MessageID & 0x3FF);
            result |= (UInt32)((Starter & 0x3FFF) << 0xA);
            result |= (UInt32)((BehaviourRunner & 0x1) << 0x18);
            result |= (UInt32)((UnusedBits & 0x7F) << 0x19);

            return result;
        }
    }
}
