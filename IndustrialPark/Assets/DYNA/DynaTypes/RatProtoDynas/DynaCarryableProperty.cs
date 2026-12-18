using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace IndustrialPark.Assets
{
    public abstract class DynaCarryableProperty : AssetDYNA
    {
        private const string dynaCategoryName = "Carrying:Carryable Property";

        [Category(dynaCategoryName)]
        public AssetID ShrapnelID { get; set; }
        [Category(dynaCategoryName)]
        public AssetID AnimCode { get; set; }
        [Category(dynaCategoryName)]
        public FlagBitmask Flags { get; set; } = IntFlagsDescriptor();

        public DynaCarryableProperty(string assetName, DynamicKind type) : base(assetName, type) { }
        public DynaCarryableProperty(AssetRecord record, DynamicKind type, EndianReader reader) : base(record, type, reader)
        {
            ShrapnelID = reader.ReadUInt32();
            AnimCode = reader.ReadUInt32();
            Flags.FlagValueInt = reader.ReadUInt32();
        }

        protected void SerializeCarryableDyna(EndianWriter writer)
        {
            writer.Write(ShrapnelID);
            writer.Write(AnimCode);
            writer.Write(Flags.FlagValueInt);
        }
    }

    public class DynaCarryablePropertyAttract : DynaCarryableProperty
    {
        private const string dynaCategoryName = "Carrying:Carryable Property:Use Property Attract";
        public override string TypeString => "Attract Carryable";
        protected override short constVersion => 1;

        public DynaCarryablePropertyAttract(string assetName) : base(assetName, DynamicKind.CarryingCarryablePropertyUsePropertyAttract) { }
        public DynaCarryablePropertyAttract(AssetRecord record, EndianReader reader) : base(record, DynamicKind.CarryingCarryablePropertyUsePropertyAttract, reader)
        {
        }

        protected override void SerializeDyna(EndianWriter writer)
        {
            SerializeCarryableDyna(writer);
        }
    }

    public class DynaCarryablePropertyGeneric : DynaCarryableProperty
    {
        private const string dynaCategoryName = "Carrying:Carryable Property:Generic Use Property";
        public override string TypeString => "Generic Carryable";
        protected override short constVersion => 1;

        [Category(dynaCategoryName)]
        public AssetID useAnimCode { get; set; }

        public DynaCarryablePropertyGeneric(string assetName) : base(assetName, DynamicKind.CarryingCarryablePropertyGenericUseProperty) { }
        public DynaCarryablePropertyGeneric(AssetRecord record, EndianReader reader) : base(record, DynamicKind.CarryingCarryablePropertyGenericUseProperty, reader)
        {
            useAnimCode = reader.ReadUInt32();
        }

        protected override void SerializeDyna(EndianWriter writer)
        {
            SerializeCarryableDyna(writer);
            writer.Write(useAnimCode);
        }
    }

    public class DynaCarryablePropertyRepel : DynaCarryableProperty
    {
        private const string dynaCategoryName = "Carrying:Carryable Property:Use Property Repel";
        public override string TypeString => "Repel Carryable";
        protected override short constVersion => 1;

        public DynaCarryablePropertyRepel(string assetName) : base(assetName, DynamicKind.CarryingCarryablePropertyGenericUseProperty) { }
        public DynaCarryablePropertyRepel(AssetRecord record, EndianReader reader) : base(record, DynamicKind.CarryingCarryablePropertyUsePropertyRepel, reader)
        {
        }

        protected override void SerializeDyna(EndianWriter writer)
        {
            SerializeCarryableDyna(writer);
        }
    }

    public class DynaCarryablePropertySwipe : DynaCarryableProperty
    {
        private const string dynaCategoryName = "Carrying:Carryable Property: Use Property Swipe";
        public override string TypeString => "Swipe Carryable";
        protected override short constVersion => 1;

        [Category(dynaCategoryName)]
        public AssetID useAnimCode { get; set; }

        public DynaCarryablePropertySwipe(string assetName) : base(assetName, DynamicKind.CarryingCarryablePropertyUsePropertySwipe) { }
        public DynaCarryablePropertySwipe(AssetRecord record, EndianReader reader) : base(record, DynamicKind.CarryingCarryablePropertyUsePropertySwipe, reader)
        {
            useAnimCode = reader.ReadUInt32();
        }

        protected override void SerializeDyna(EndianWriter writer)
        {
            SerializeCarryableDyna(writer);
            writer.Write(useAnimCode);
        }
    }
}