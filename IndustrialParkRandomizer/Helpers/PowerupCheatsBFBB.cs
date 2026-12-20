using System;
using System.ComponentModel;

namespace IndustrialPark.Randomizer
{
    public class PowerupCheatsBFBB : IEquatable<PowerupCheatsBFBB>, IDeterministicHashable
    {
        [Description("Switches between SpongeBob, Patrick or Sandy on D-Pad, in levels where they are available.")]
        public bool PlayerSwitch { get; set; } = false;
        [Description(Constants.powerupExample)]
        public bool BubbleBowl { get; set; } = false;
        [Description(Constants.powerupExample)]
        public bool CruiseBubble { get; set; } = false;

        public bool Equals(PowerupCheatsBFBB other)
        {
            if (ReferenceEquals(this, other))
                return true;
            if (other is null)
                return false;

            return PlayerSwitch == other.PlayerSwitch &&
                   BubbleBowl == other.BubbleBowl &&
                   CruiseBubble == other.CruiseBubble;
        }

        public override bool Equals(object obj) => Equals(obj as PowerupCheatsBFBB);

        void IDeterministicHashable.WriteDeterministicHash(ref DeterministicHashWriter hasher)
        {
            hasher.Add(PlayerSwitch);
            hasher.Add(BubbleBowl);
            hasher.Add(CruiseBubble);
        }

        public override int GetHashCode()
        {
            var hasher = DeterministicHashWriter.Create();
            ((IDeterministicHashable)this).WriteDeterministicHash(ref hasher);
            return hasher.ToInt32();
        }
    }
}