using System;

namespace IndustrialPark.Randomizer
{
    public class EnemyProbabilities : IEquatable<EnemyProbabilities>, IDeterministicHashable
    {
        public int Fodder { get; set; } = 1;
        public int Hammer { get; set; } = 1;
        public int Tartar { get; set; } = 1;
        public int GLove { get; set; } = 1;
        public int Chuck { get; set; } = 1;
        public int Monsoon { get; set; } = 1;
        public int Sleepytime { get; set; } = 1;
        public int Arf { get; set; } = 1;
        public int Tubelets { get; set; } = 1;
        public int Slick { get; set; } = 1;
        public int ChompBot { get; set; } = 1;
        public int BombBot { get; set; } = 1;
        public int BzztBot { get; set; } = 1;

        public bool Equals(EnemyProbabilities other)
        {
            if (ReferenceEquals(this, other))
                return true;
            if (other is null)
                return false;

            return Fodder == other.Fodder &&
                   Hammer == other.Hammer &&
                   Tartar == other.Tartar &&
                   GLove == other.GLove &&
                   Chuck == other.Chuck &&
                   Monsoon == other.Monsoon &&
                   Sleepytime == other.Sleepytime &&
                   Arf == other.Arf &&
                   Tubelets == other.Tubelets &&
                   Slick == other.Slick &&
                   ChompBot == other.ChompBot &&
                   BombBot == other.BombBot &&
                   BzztBot == other.BzztBot;
        }

        public override bool Equals(object obj) => Equals(obj as EnemyProbabilities);

        void IDeterministicHashable.WriteDeterministicHash(ref DeterministicHashWriter hasher)
        {
            hasher.Add(Fodder);
            hasher.Add(Hammer);
            hasher.Add(Tartar);
            hasher.Add(GLove);
            hasher.Add(Chuck);
            hasher.Add(Monsoon);
            hasher.Add(Sleepytime);
            hasher.Add(Arf);
            hasher.Add(Tubelets);
            hasher.Add(Slick);
            hasher.Add(ChompBot);
            hasher.Add(BombBot);
            hasher.Add(BzztBot);
        }

        public override int GetHashCode()
        {
            var hasher = DeterministicHashWriter.Create();
            ((IDeterministicHashable)this).WriteDeterministicHash(ref hasher);
            return hasher.ToInt32();
        }
    }
}