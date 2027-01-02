using System.IO;

namespace IndustrialPark.Assets
{
    public class FlyFrame : GenericAssetDataContainer
    {
        public int FrameNumber { get; set; }
        public WireVector CameraNormalizedRight { get; set; }
        public WireVector CameraNormalizedUp { get; set; }
        public WireVector CameraNormalizedBackward { get; set; }
        public WireVector CameraPosition { get; set; }
        public AssetSingle ApertureX { get; set; }
        public AssetSingle ApertureY { get; set; }
        public AssetSingle Focal { get; set; }

        public FlyFrame()
        {
            CameraNormalizedRight = new WireVector();
            CameraNormalizedUp = new WireVector();
            CameraNormalizedBackward = new WireVector();
            CameraPosition = new WireVector();
        }

        public FlyFrame(BinaryReader binaryReader)
        {
            FrameNumber = binaryReader.ReadInt32();
            CameraNormalizedRight = new WireVector(binaryReader.ReadSingle(), binaryReader.ReadSingle(), binaryReader.ReadSingle());
            CameraNormalizedUp = new WireVector(binaryReader.ReadSingle(), binaryReader.ReadSingle(), binaryReader.ReadSingle());
            CameraNormalizedBackward = new WireVector(binaryReader.ReadSingle(), binaryReader.ReadSingle(), binaryReader.ReadSingle());
            CameraPosition = new WireVector(binaryReader.ReadSingle(), binaryReader.ReadSingle(), binaryReader.ReadSingle());
            ApertureX = binaryReader.ReadSingle();
            ApertureY = binaryReader.ReadSingle();
            Focal = binaryReader.ReadSingle();
        }

        public override string ToString()
        {
            return $"[{FrameNumber}] - [{CameraPosition}]";
        }

        public bool NearlySimilar(FlyFrame other)
        {
            return CameraPosition.NearEqual(other.CameraPosition) &&
                CameraNormalizedRight.NearEqual(other.CameraNormalizedRight) &&
                CameraNormalizedUp.NearEqual(other.CameraNormalizedUp) &&
                CameraNormalizedBackward.NearEqual(other.CameraNormalizedBackward);
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(FrameNumber);
            writer.Write(CameraNormalizedRight.X);
            writer.Write(CameraNormalizedRight.Y);
            writer.Write(CameraNormalizedRight.Z);
            writer.Write(CameraNormalizedUp.X);
            writer.Write(CameraNormalizedUp.Y);
            writer.Write(CameraNormalizedUp.Z);
            writer.Write(CameraNormalizedBackward.X);
            writer.Write(CameraNormalizedBackward.Y);
            writer.Write(CameraNormalizedBackward.Z);
            writer.Write(CameraPosition.X);
            writer.Write(CameraPosition.Y);
            writer.Write(CameraPosition.Z);
            writer.Write(ApertureX);
            writer.Write(ApertureY);
            writer.Write(Focal);
        }
    }
}
