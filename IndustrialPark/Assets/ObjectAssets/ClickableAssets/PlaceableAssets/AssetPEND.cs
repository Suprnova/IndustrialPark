using HipHopFile;
using SharpDX;
using System.ComponentModel;

namespace IndustrialPark.Assets
{
    public class AssetPEND : AssetWithMotion
    {
        private const string categoryName = "Pendulum";

        [Category(categoryName)]
        public AssetSingle Lt { get; set; }
        [Category(categoryName)]
        public AssetSingle Q1t { get; set; }
        [Category(categoryName)]
        public AssetSingle Q3t { get; set; }

        public AssetPEND(string assetName, Vector3 position) : base(assetName, AssetType.Pendulum, BaseAssetType.Pendulum, position)
        {
            Motion = new Motion_Pendulum(game);
        }

        public AssetPEND(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader)
        {
            Motion = new Motion_Pendulum(reader, game);

            reader.BaseStream.Position = 0x74 + (game == GameVersion.BFBB ? 4 : 0) + (game >= GameVersion.Incredibles ? 0x0C : 0);

            Lt = reader.ReadSingle();
            Q1t = reader.ReadSingle();
            Q3t = reader.ReadSingle();
        }

        public override void Serialize(EndianBinaryWriter writer)
        {
            base.Serialize(writer);
            Motion.Serialize(writer);
            int ltOffset = 0x74 + (game == GameVersion.BFBB ? 4 : 0) + (game >= GameVersion.Incredibles ? 0x0C : 0);
            while (writer.BaseStream.Position < ltOffset)
                writer.Write((byte)0);
            writer.BaseStream.Position = ltOffset;
            writer.Write(Lt);
            writer.Write(Q1t);
            writer.Write(Q3t);
            SerializeLinks(writer);
        }

        public static bool dontRender = false;

        public override bool DontRender => dontRender;
    }
}