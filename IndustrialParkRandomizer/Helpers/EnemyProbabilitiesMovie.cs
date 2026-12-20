using System;

namespace IndustrialPark.Randomizer
{
    public class EnemyProbabilitiesMovie : IEquatable<EnemyProbabilitiesMovie>, IDeterministicHashable
    {
        public int Fogger_Desert { get; set; } = 1;
        public int Fogger_Goofy { get; set; } = 2;
        public int Fogger_Junk { get; set; } = 2;
        public int Fogger_Plankton { get; set; } = 1;
        public int Fogger_Trench { get; set; } = 1;
        public int Fogger_Thug { get; set; } = 2;
        public int Fogger_Arena1 { get; set; } = 1;
        public int Fogger_Arena2 { get; set; } = 1;
        public int Fogger_Arena3 { get; set; } = 1;
        public int Slammer_Goofy { get; set; } = 2;
        public int Slammer_Desert { get; set; } = 2;
        public int Slammer_Thug { get; set; } = 2;
        public int Flinger_Desert { get; set; } = 2;
        public int Flinger_Trench { get; set; } = 2;
        public int Flinger_Junk { get; set; } = 2;
        public int Spinner_Thug { get; set; } = 2;
        public int Spinner_Junk { get; set; } = 2;
        public int Spinner_Plankton { get; set; } = 2;
        public int Popper_Trench { get; set; } = 2;
        public int Popper_Plankton { get; set; } = 2;
        public int Minimerv { get; set; } = 2;
        public int Mervyn { get; set; } = 2;

        public bool Equals(EnemyProbabilitiesMovie other)
        {
            if (ReferenceEquals(this, other))
                return true;
            if (other is null)
                return false;

            return Fogger_Desert == other.Fogger_Desert &&
                   Fogger_Goofy == other.Fogger_Goofy &&
                   Fogger_Junk == other.Fogger_Junk &&
                   Fogger_Plankton == other.Fogger_Plankton &&
                   Fogger_Trench == other.Fogger_Trench &&
                   Fogger_Thug == other.Fogger_Thug &&
                   Fogger_Arena1 == other.Fogger_Arena1 &&
                   Fogger_Arena2 == other.Fogger_Arena2 &&
                   Fogger_Arena3 == other.Fogger_Arena3 &&
                   Slammer_Goofy == other.Slammer_Goofy &&
                   Slammer_Desert == other.Slammer_Desert &&
                   Slammer_Thug == other.Slammer_Thug &&
                   Flinger_Desert == other.Flinger_Desert &&
                   Flinger_Trench == other.Flinger_Trench &&
                   Flinger_Junk == other.Flinger_Junk &&
                   Spinner_Thug == other.Spinner_Thug &&
                   Spinner_Junk == other.Spinner_Junk &&
                   Spinner_Plankton == other.Spinner_Plankton &&
                   Popper_Trench == other.Popper_Trench &&
                   Popper_Plankton == other.Popper_Plankton &&
                   Minimerv == other.Minimerv &&
                   Mervyn == other.Mervyn;
        }

        public override bool Equals(object obj) => Equals(obj as EnemyProbabilitiesMovie);

        void IDeterministicHashable.WriteDeterministicHash(ref DeterministicHashWriter hasher)
        {
            hasher.Add(Fogger_Desert);
            hasher.Add(Fogger_Goofy);
            hasher.Add(Fogger_Junk);
            hasher.Add(Fogger_Plankton);
            hasher.Add(Fogger_Trench);
            hasher.Add(Fogger_Thug);
            hasher.Add(Fogger_Arena1);
            hasher.Add(Fogger_Arena2);
            hasher.Add(Fogger_Arena3);
            hasher.Add(Slammer_Goofy);
            hasher.Add(Slammer_Desert);
            hasher.Add(Slammer_Thug);
            hasher.Add(Flinger_Desert);
            hasher.Add(Flinger_Trench);
            hasher.Add(Flinger_Junk);
            hasher.Add(Spinner_Thug);
            hasher.Add(Spinner_Junk);
            hasher.Add(Spinner_Plankton);
            hasher.Add(Popper_Trench);
            hasher.Add(Popper_Plankton);
            hasher.Add(Minimerv);
            hasher.Add(Mervyn);
        }

        public override int GetHashCode()
        {
            var hasher = DeterministicHashWriter.Create();
            ((IDeterministicHashable)this).WriteDeterministicHash(ref hasher);
            return hasher.ToInt32();
        }
    }
}