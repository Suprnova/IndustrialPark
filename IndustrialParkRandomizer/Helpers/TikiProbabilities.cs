using System;
using System.ComponentModel;

namespace IndustrialPark.Randomizer
{
    public class TikiProbabilities : IEquatable<TikiProbabilities>, IDeterministicHashable
    {
        [DisplayName("Wooden")]
        public int WoodenTiki { get; set; } = 1;
        [DisplayName("Floating")]
        [Description("Note: Floating Tiki set to -1 by default due to glitchy behavior when randomized.")]
        public int FloatingTiki { get; set; } = -1;
        [DisplayName("Thunder/Exploding")]
        public int ThunderTiki { get; set; } = 1;
        [DisplayName("Shhh/Shrink")]
        public int ShhhTiki { get; set; } = 1;
        [DisplayName("Stone/Steel")]
        public int StoneTiki { get; set; } = 1;

        public bool Equals(TikiProbabilities other)
        {
            if (ReferenceEquals(this, other))
                return true;
            if (other is null)
                return false;

            return WoodenTiki == other.WoodenTiki &&
                   FloatingTiki == other.FloatingTiki &&
                   ThunderTiki == other.ThunderTiki &&
                   ShhhTiki == other.ShhhTiki &&
                   StoneTiki == other.StoneTiki;
        }

        public override bool Equals(object obj) => Equals(obj as TikiProbabilities);

        void IDeterministicHashable.WriteDeterministicHash(ref DeterministicHashWriter hasher)
        {
            hasher.Add(WoodenTiki);
            hasher.Add(FloatingTiki);
            hasher.Add(ThunderTiki);
            hasher.Add(ShhhTiki);
            hasher.Add(StoneTiki);
        }

        public override int GetHashCode()
        {
            var hasher = DeterministicHashWriter.Create();
            ((IDeterministicHashable)this).WriteDeterministicHash(ref hasher);
            return hasher.ToInt32();
        }
    }
}