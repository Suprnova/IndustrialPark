using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.IO;
using IndustrialPark.AssetEditors;
using IndustrialPark.Other;

namespace IndustrialPark.Assets
{
    public class AssetANIM_KeyFrame : GenericAssetDataContainer
    {
        public ushort TimeIndex { get; set; }
        public short RotationX { get; set; }
        public short RotationY { get; set; }
        public short RotationZ { get; set; }
        public short RotationW { get; set; }
        public short PositionX { get; set; }
        public short PositionY { get; set; }
        public short PositionZ { get; set; }

        public AssetANIM_KeyFrame() { }

        public AssetANIM_KeyFrame(EndianReader reader)
        {
            TimeIndex = reader.ReadUInt16();
            RotationX = reader.ReadInt16();
            RotationY = reader.ReadInt16();
            RotationZ = reader.ReadInt16();
            RotationW = reader.ReadInt16();
            PositionX = reader.ReadInt16();
            PositionY = reader.ReadInt16();
            PositionZ = reader.ReadInt16();
        }

        public override void Serialize(EndianWriter writer)
        {
            writer.Write(TimeIndex);
            writer.Write(RotationX);
            writer.Write(RotationY);
            writer.Write(RotationZ);
            writer.Write(RotationW);
            writer.Write(PositionX);
            writer.Write(PositionY);
            writer.Write(PositionZ);
        }
    }

    public class Skb1AnimationData : GenericAssetDataContainer
    {
        private const string categoryName = "Animation";

        [Category(categoryName)]
        public FlagBitmask Flags { get; set; } = IntFlagsDescriptor();
        [Category(categoryName)]
        public ushort BoneCount { get; set; }
        [Category(categoryName)]
        public AssetSingle ScaleX { get; set; }
        [Category(categoryName)]
        public AssetSingle ScaleY { get; set; }
        [Category(categoryName)]
        public AssetSingle ScaleZ { get; set; }
        [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public AssetANIM_KeyFrame[] KeyFrames { get; set; }
        [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public AssetSingle[] Times { get; set; }
        [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public short[][] Offsets { get; set; }

        public Skb1AnimationData()
        {
            KeyFrames = new AssetANIM_KeyFrame[0];
            Times = new AssetSingle[0];
            Offsets = new short[0][];
        }

        public Skb1AnimationData(EndianReader reader)
        {
            ReadAnim(reader);
        }

        public void ReadAnim(EndianReader reader)
        {
            reader.ReadUInt32();
            Flags.FlagValueInt = reader.ReadUInt32();
            BoneCount = reader.ReadUInt16();
            var timeCount = reader.ReadUInt16();
            var keyCount = reader.ReadUInt32();
            ScaleX = reader.ReadSingle();
            ScaleY = reader.ReadSingle();
            ScaleZ = reader.ReadSingle();

            int validatedKeyCount = reader.RequireEntries(keyCount, 16);
            int offsetRowCount = timeCount > 0 ? timeCount - 1 : 0;
            long totalRequiredBytes = (long)validatedKeyCount * 16
                + (long)timeCount * sizeof(float)
                + (long)offsetRowCount * BoneCount * sizeof(short);
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (totalRequiredBytes > remaining)
                throw new InvalidDataException($"The animation declares {totalRequiredBytes} bytes of data, but only {remaining} bytes are left.");

            KeyFrames = new AssetANIM_KeyFrame[validatedKeyCount];
            for (int i = 0; i < KeyFrames.Length; i++)
                KeyFrames[i] = new AssetANIM_KeyFrame(reader);

            Times = new AssetSingle[reader.RequireEntries(timeCount, sizeof(float))];
            for (int i = 0; i < Times.Length; i++)
                Times[i] = reader.ReadSingle();

            int validatedOffsetRows = reader.RequireEntries(offsetRowCount, BoneCount * sizeof(short));
            Offsets = new short[validatedOffsetRows][];
            for (int i = 0; i < Offsets.Length; i++)
            {
                short[] offset = new short[BoneCount];
                for (int j = 0; j < BoneCount; j++)
                    offset[j] = reader.ReadInt16();
                Offsets[i] = offset;
            }
        }

        public override bool HasReference(uint assetID) => false;

        public override void Serialize(EndianWriter writer)
        {
            writer.WriteMagic("SKB1");
            writer.Write(Flags.FlagValueInt);
            writer.Write(BoneCount);
            writer.Write((ushort)Times.Length);
            writer.Write(KeyFrames.Length);
            writer.Write(ScaleX);
            writer.Write(ScaleY);
            writer.Write(ScaleZ);

            foreach (var k in KeyFrames)
                k.Serialize(writer);
            foreach (var t in Times)
                writer.Write(t);
            foreach (var o in Offsets)
                foreach (var of in o)
                    writer.Write(of);

            if (Pad)
                while (writer.BaseStream.Length % 4 != 0)
                    writer.Write((byte)0xCD);
        }

        public bool Pad = true;
    }
}
