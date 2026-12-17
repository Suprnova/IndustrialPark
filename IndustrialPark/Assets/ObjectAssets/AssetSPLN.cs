using HipHopFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;

namespace IndustrialPark.Assets
{
    public class SplineVector
    {
        public AssetSingle X { get; set; }
        public AssetSingle Y { get; set; }
        public AssetSingle Z { get; set; }
        public AssetSingle W { get; set; }

        public SplineVector()
        {
            X = 0;
            Y = 0;
            Z = 0;
            W = 0;
        }

        public SplineVector(float X, float Y, float Z)
        {
            this.X = X;
            this.Y = Y;
            this.Z = Z;
        }

        public SplineVector(EndianBinaryReader reader)
        {
            X = reader.ReadSingle();
            Y = reader.ReadSingle();
            Z = reader.ReadSingle();
        }

        public void Serialize(EndianBinaryWriter writer)
        {
            writer.Write(X);
            writer.Write(Y);
            writer.Write(Z);
        }

        public static implicit operator Vector3(SplineVector vector) => new Vector3(vector.X, vector.Y, vector.Z);

        public override string ToString()
        {
            return $"[{X}, {Y}, {Z}]";
        }
    }

    public class AssetSPLN : BaseAsset
    {
        private const string categoryName = "Spline";

        [Category(categoryName), Description("Always 1 or 3, I don't recommend changing this on existing splines")]
        public int SplineType { get; set; }
        [Category(categoryName)]
        public AssetID UnknownHash_14 { get; set; }
        [Category(categoryName)]
        public AssetID UnknownHash_18 { get; set; }
        private SplineVector[] _points;
        [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public SplineVector[] Points
        {
            get => _points;
            set => _points = value;
        }
        private AssetSingle[] _points2;
        [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public AssetSingle[] Points2
        {
            get => _points2;
            set => _points2 = value;
        }

        public AssetSPLN(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader)
        {
            BaseFlags = BitConverter.ToUInt16(AHDR.data, 6);

            SplineType = reader.ReadInt32();
            int pointCount = reader.ReadInt32() - SplineType; // point count plus 3
            reader.ReadInt32(); // point count minus one
            UnknownHash_14 = reader.ReadUInt32();
            UnknownHash_18 = reader.ReadUInt32();

            _points = new SplineVector[pointCount];
            for (int i = 0; i < _points.Length; i++)
                _points[i] = new SplineVector(reader);

            if (SplineType == 1)
                reader.BaseStream.Position += 8;
            else if (SplineType == 3)
                reader.BaseStream.Position += 16;

            for (int i = 0; i < _points.Length; i++)
                _points[i].W = reader.ReadSingle();
        }

        public override void Serialize(EndianBinaryWriter writer)
        {
            var prevEndian = writer.endianness;
            writer.endianness = Endianness.Little;

            base.Serialize(writer);
            if (game >= GameVersion.ROTU && prevEndian == Endianness.Big)
            {
                writer.BaseStream.Position = 0;
                writer.Write(BitConverter.ToUInt32(BitConverter.GetBytes(assetID).Reverse().ToArray(), 0));
                writer.BaseStream.Position = 8;
            }
            writer.endianness = prevEndian;

            writer.Write(SplineType);
            writer.Write(_points.Length + SplineType); // point count plus 3
            writer.Write(_points.Length - 1); // point count minus one
            writer.Write(UnknownHash_14);
            writer.Write(UnknownHash_18);
            foreach (var v in _points)
                v.Serialize(writer);
            if (SplineType == 1)
                writer.Write(new byte[8]);
            else if (SplineType == 3)
                writer.Write(new byte[16]);
            foreach (var v in _points)
                writer.Write(v.W);
            SerializeLinks(writer);
        }
    }
}