using IndustrialPark.Assets.Colors;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;

namespace IndustrialPark.Assets
{
    public class EntryTPIK : GenericAssetDataContainer
    {
        [IgnoreReferenceDisplay]
        public AssetID PickupHash { get; set; }
        [ValidReferenceRequired]
        public AssetID Model { get; set; }
        public AssetID PulseModel { get; set; }
        public AssetSingle PulseTime { get; set; }
        public AssetSingle PulseAddScale { get; set; }
        public AssetSingle PulseMoveDown { get; set; }
        public AssetSingle ColorRed { get; set; }
        public AssetSingle ColorGreen { get; set; }
        public AssetSingle ColorBlue { get; set; }
        public AssetColor ColorRGB
        {
            get => AssetColor.FromVector4(ColorRed, ColorGreen, ColorBlue, 1f);
            set
            {
                var val = value.ToVector4();
                ColorRed = val.X;
                ColorGreen = val.Y;
                ColorBlue = val.Z;
            }
        }
        public AssetID Color { get; set; }
        public AssetID FlyingSoundGroup { get; set; }
        public AssetID PickupSoundGroup { get; set; }
        public AssetID DeniedSoundGroup { get; set; }
        public byte HealthValue { get; set; }
        public byte PowerValue { get; set; }
        public byte SaveFlag { get; set; }
        public byte BInitialized { get; set; }

        public EntryTPIK() { }
        public EntryTPIK(EndianReader reader)
        {
            PickupHash = reader.ReadUInt32();
            Model = reader.ReadUInt32();
            PulseModel = reader.ReadUInt32();
            PulseTime = reader.ReadSingle();
            PulseAddScale = reader.ReadSingle();
            PulseMoveDown = reader.ReadSingle();
            ColorRed = reader.ReadSingle();
            ColorGreen = reader.ReadSingle();
            ColorBlue = reader.ReadSingle();
            Color = reader.ReadUInt32();
            FlyingSoundGroup = reader.ReadUInt32();
            PickupSoundGroup = reader.ReadUInt32();
            DeniedSoundGroup = reader.ReadUInt32();
            HealthValue = reader.ReadByte();
            PowerValue = reader.ReadByte();
            SaveFlag = reader.ReadByte();
            BInitialized = reader.ReadByte();
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(PickupHash);
            writer.Write(Model);
            writer.Write(PulseModel);
            writer.Write(PulseTime);
            writer.Write(PulseAddScale);
            writer.Write(PulseMoveDown);
            writer.Write(ColorRed);
            writer.Write(ColorGreen);
            writer.Write(ColorBlue);
            writer.Write(Color);
            writer.Write(FlyingSoundGroup);
            writer.Write(PickupSoundGroup);
            writer.Write(DeniedSoundGroup);
            writer.Write(HealthValue);
            writer.Write(PowerValue);
            writer.Write(SaveFlag);
            writer.Write(BInitialized);
        }
    }

    public class AssetTPIK : BaseAsset, IDisposableAsset
    {
        public override string AssetInfo => $"{Entries.Length} entries";

        private const string categoryName = "Pickup Types";

        [Category(categoryName)]
        public int Version { get; set; }
        private bool _isRegistered;
        private EntryTPIK[] _entries;
        [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public EntryTPIK[] Entries
        {
            get => _entries;
            set
            {
                _entries = value;
                if (_isRegistered)
                    UpdateDictionary();
            }
        }

        public AssetTPIK(string assetName) : base(assetName, AssetType.PickupTypes, BaseAssetType.Unknown_Other)
        {
            Version = 3;
            Entries = new EntryTPIK[0];
        }

        public AssetTPIK(AssetRecord record, EndianReader reader) : base(record, reader)
        {
            Version = reader.ReadInt32();
            int count = reader.ReadInt32();
            _entries = new EntryTPIK[reader.RequireEntries(count, 4)];
            for (int i = 0; i < _entries.Length; i++)
                _entries[i] = new EntryTPIK(reader);
        }

        public override void Serialize(EndianWriter writer)
        {
            base.Serialize(writer);
            writer.Write(Version);
            writer.Write(Entries.Length);
            foreach (var t in Entries)
                t.Serialize(writer);
        }

        public static Dictionary<uint, EntryTPIK> tpikEntries = new Dictionary<uint, EntryTPIK>();

        internal void RegisterGlobalEntries()
        {
            _isRegistered = true;
            UpdateDictionary();
        }

        private void UpdateDictionary()
        {
            tpikEntries.Clear();

            EntryTPIK[] entries = Entries ?? Array.Empty<EntryTPIK>();
            var renderEntries = new PickupTypeRenderEntry[entries.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                EntryTPIK entry = entries[i];
                tpikEntries[entry.PickupHash] = entry;
                renderEntries[i] = new PickupTypeRenderEntry(
                    entry.PickupHash,
                    entry.Model,
                    entry.PulseModel,
                    entry.ColorRed,
                    entry.ColorGreen,
                    entry.ColorBlue);
            }

            SceneStateService.Default.RegisterPickupTypeEntries(this, renderEntries);
        }

        public void Dispose()
        {
            if (!_isRegistered)
                return;
            _isRegistered = false;

            if (Entries != null)
            {
                foreach (EntryTPIK entry in Entries)
                    tpikEntries.Remove(entry.PickupHash);
            }

            SceneStateService.Default.UnregisterPickupTypeEntries(this);
        }
    }
}