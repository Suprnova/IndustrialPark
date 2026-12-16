using HipHopFile;
using IndustrialPark.Archives;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public abstract class AssetDYNA : BaseAsset
    {
        protected const string categoryName = "\t\tDynamic";
        public override AssetKind AssetKind => AssetKind.FromDynamic(Type);
        public override string TypeString => System.Enum.IsDefined(Type) ? Type.ToString() : LegacyAssetNameTable.GetLegacyName(AssetKind);

        [Category(categoryName)]
        public DynamicKind Type { get; private set; }
        [Category(categoryName)]
        public short Version { get; set; }
        [Category(categoryName)]
        public short Handle { get; set; }
        [Category(categoryName)]
        public virtual string Note => $"Version is {(constVersion == -1 ? "unknown" : $"always {constVersion}")}";
        protected virtual short constVersion => -1;

        public AssetDYNA(string assetName, DynamicKind type, short version = -1) : base(assetName, AssetType.Dynamic, BaseAssetType.Unknown_Other)
        {
            Type = type;
            Version = (version == -1 && constVersion != -1) ? constVersion : version;
        }

        public AssetDYNA(Section_AHDR AHDR, DynamicKind type, EndianBinaryReader reader) : base(AHDR, reader)
        {
            reader.BaseStream.Position += 4;

            Type = type;
            Version = reader.ReadInt16();
            Handle = reader.ReadInt16();
        }

        public override void Serialize(EndianBinaryWriter writer)
        {
            base.Serialize(writer);
            writer.Write((uint)Type);
            writer.Write(Version);
            writer.Write(Handle);
            SerializeDyna(writer);
            SerializeLinks(writer);
        }

        protected abstract void SerializeDyna(EndianBinaryWriter writer);
    }
}
