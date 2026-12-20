using System;
using System.ComponentModel;

namespace IndustrialPark.Randomizer
{
    public class PowerupCheatsScooby : IEquatable<PowerupCheatsScooby>, IDeterministicHashable
    {
        [Description(Constants.powerupExample)]
        public bool Spring { get; set; } = false;
        [Description(Constants.powerupExample)]
        public bool Helmet { get; set; } = false;
        [Description(Constants.powerupExample)]
        public bool Smash { get; set; } = false;
        [Description(Constants.powerupExample)]
        public bool Umbrella { get; set; } = false;

        public bool Equals(PowerupCheatsScooby other)
        {
            if (ReferenceEquals(this, other))
                return true;
            if (other is null)
                return false;

            return Spring == other.Spring &&
                   Helmet == other.Helmet &&
                   Smash == other.Smash &&
                   Umbrella == other.Umbrella;
        }

        public override bool Equals(object obj) => Equals(obj as PowerupCheatsScooby);

        void IDeterministicHashable.WriteDeterministicHash(ref DeterministicHashWriter hasher)
        {
            hasher.Add(Spring);
            hasher.Add(Helmet);
            hasher.Add(Smash);
            hasher.Add(Umbrella);
        }

        public override int GetHashCode()
        {
            var hasher = DeterministicHashWriter.Create();
            ((IDeterministicHashable)this).WriteDeterministicHash(ref hasher);
            return hasher.ToInt32();
        }
    }
}