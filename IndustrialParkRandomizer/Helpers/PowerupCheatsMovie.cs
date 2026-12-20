using System;
using System.ComponentModel;

namespace IndustrialPark.Randomizer
{
    public enum HealthCount
    {
        Health_3,
        Health_4,
        Health_5,
        Health_6
    }

    public enum PowerupStatus
    {
        Inactive,
        Given,
        Upgraded
    }

    public enum Preset
    {
        Nothing,
        Basic,
        Macho
    }

    public class PowerupCheatsMovie : IEquatable<PowerupCheatsMovie>, IDeterministicHashable
    {
        private Preset _preset = Preset.Basic;
        public Preset Preset
        {
            get => _preset;
            set
            {
                _preset = value;
                switch (value)
                {
                    case Preset.Nothing:
                        SB_Health = HealthCount.Health_3;
                        SB_KarateSpin = PowerupStatus.Given;
                        SB_Bash = PowerupStatus.Inactive;
                        SB_Bowl = PowerupStatus.Inactive;
                        SB_Guitar = PowerupStatus.Inactive;
                        Pat_Health = HealthCount.Health_3;
                        Pat_StarSpin = PowerupStatus.Given;
                        Pat_Cartwheel = PowerupStatus.Inactive;
                        Pat_BellyFlop = PowerupStatus.Inactive;
                        Pat_Throw = PowerupStatus.Inactive;
                        break;
                    case Preset.Basic:
                        SB_Health = HealthCount.Health_3;
                        SB_KarateSpin = PowerupStatus.Given;
                        SB_Bash = PowerupStatus.Given;
                        SB_Bowl = PowerupStatus.Given;
                        SB_Guitar = PowerupStatus.Given;
                        Pat_Health = HealthCount.Health_3;
                        Pat_StarSpin = PowerupStatus.Given;
                        Pat_Cartwheel = PowerupStatus.Given;
                        Pat_BellyFlop = PowerupStatus.Given;
                        Pat_Throw = PowerupStatus.Given;
                        break;
                    case Preset.Macho:
                        SB_Health = HealthCount.Health_6;
                        SB_KarateSpin = PowerupStatus.Upgraded;
                        SB_Bash = PowerupStatus.Upgraded;
                        SB_Bowl = PowerupStatus.Upgraded;
                        SB_Guitar = PowerupStatus.Upgraded;
                        Pat_Health = HealthCount.Health_6;
                        Pat_StarSpin = PowerupStatus.Upgraded;
                        Pat_Cartwheel = PowerupStatus.Upgraded;
                        Pat_BellyFlop = PowerupStatus.Upgraded;
                        Pat_Throw = PowerupStatus.Upgraded;
                        break;
                }
            }
        }

        [Description(Constants.powerupExample)]
        public HealthCount SB_Health { get; set; } = HealthCount.Health_3;
        [Description(Constants.powerupExample)]
        public PowerupStatus SB_KarateSpin { get; set; } = PowerupStatus.Given;
        [Description(Constants.powerupExample)]
        public PowerupStatus SB_Bash { get; set; } = PowerupStatus.Given;
        [Description(Constants.powerupExample)]
        public PowerupStatus SB_Bowl { get; set; } = PowerupStatus.Given;
        [Description(Constants.powerupExample)]
        public PowerupStatus SB_Guitar { get; set; } = PowerupStatus.Given;

        [Description(Constants.powerupExample)]
        public HealthCount Pat_Health { get; set; } = HealthCount.Health_3;
        [Description(Constants.powerupExample)]
        public PowerupStatus Pat_StarSpin { get; set; } = PowerupStatus.Given;
        [Description(Constants.powerupExample)]
        public PowerupStatus Pat_Cartwheel { get; set; } = PowerupStatus.Given;
        [Description(Constants.powerupExample)]
        public PowerupStatus Pat_BellyFlop { get; set; } = PowerupStatus.Given;
        [Description(Constants.powerupExample)]
        public PowerupStatus Pat_Throw { get; set; } = PowerupStatus.Given;

        public bool Equals(PowerupCheatsMovie other)
        {
            if (ReferenceEquals(this, other))
                return true;
            if (other is null)
                return false;

            return SB_Health == other.SB_Health &&
                   SB_KarateSpin == other.SB_KarateSpin &&
                   SB_Bash == other.SB_Bash &&
                   SB_Bowl == other.SB_Bowl &&
                   SB_Guitar == other.SB_Guitar &&
                   Pat_Health == other.Pat_Health &&
                   Pat_StarSpin == other.Pat_StarSpin &&
                   Pat_Cartwheel == other.Pat_Cartwheel &&
                   Pat_BellyFlop == other.Pat_BellyFlop &&
                   Pat_Throw == other.Pat_Throw;
        }

        public override bool Equals(object obj) => Equals(obj as PowerupCheatsMovie);

        void IDeterministicHashable.WriteDeterministicHash(ref DeterministicHashWriter hasher)
        {
            hasher.Add((int)SB_Health);
            hasher.Add((int)SB_KarateSpin);
            hasher.Add((int)SB_Bash);
            hasher.Add((int)SB_Bowl);
            hasher.Add((int)SB_Guitar);
            hasher.Add((int)Pat_Health);
            hasher.Add((int)Pat_StarSpin);
            hasher.Add((int)Pat_Cartwheel);
            hasher.Add((int)Pat_BellyFlop);
            hasher.Add((int)Pat_Throw);
        }

        public override int GetHashCode()
        {
            var hasher = DeterministicHashWriter.Create();
            ((IDeterministicHashable)this).WriteDeterministicHash(ref hasher);
            return hasher.ToInt32();
        }
    }
}