using HipHopFile;
using IndustrialPark.Archives;
using SharpDX;
using System.Collections.Generic;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class DynaGObjectInPickup : RenderableDynaBase
    {
        private const string dynaCategoryName = "game_object:IN_pickup";
        public override string TypeString => dynaCategoryName;
        public override string AssetInfo
        {
            get
            {
                if (AssetTPIK.tpikEntries.ContainsKey(PickupHash))
                    return $"{dynaCategoryName} {HexUIntTypeConverter.StringFromAssetID(AssetTPIK.tpikEntries[PickupHash].Model)}";
                return $"{dynaCategoryName} {HexUIntTypeConverter.StringFromAssetID(PickupHash)}";
            }
        }

        protected override short constVersion => 1;

        [Category(dynaCategoryName)]
        public AssetID PickupHash { get; set; }

        public DynaGObjectInPickup(string assetName, Vector3 position, AssetTemplate template) : base(assetName, DynamicKind.INPickup, position)
        {
            switch (template)
            {
                case AssetTemplate.Health_10:
                    PickupHash = 0x66BFB77B;
                    break;
                case AssetTemplate.Health_25:
                    PickupHash = 0x66BFB803;
                    break;
                case AssetTemplate.Health_50:
                    PickupHash = 0x66BFB987;
                    break;
                case AssetTemplate.Power_25:
                    PickupHash = 0xD4F7394A;
                    break;
                case AssetTemplate.Power_50:
                    PickupHash = 0xD4F73ACE;
                    break;
                case AssetTemplate.Bonus:
                    PickupHash = 0x91338C47;
                    break;
            }
        }

        public DynaGObjectInPickup(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, DynamicKind.INPickup, reader)
        {
            PickupHash = reader.ReadUInt32();
            _position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }

        protected override void SerializeDyna(EndianBinaryWriter writer)
        {
            writer.Write(PickupHash);
            writer.Write(_position.X);
            writer.Write(_position.Y);
            writer.Write(_position.Z);
        }
    }
}