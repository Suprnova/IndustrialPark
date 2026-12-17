using HipHopFile;
using IndustrialPark.Assets.Colors;
using SharpDX;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;

namespace IndustrialPark.Assets
{
    public class GrassMeshVertex
    {
        public AssetSingle X { get; set; }
        public AssetSingle Y { get; set; }
        public AssetSingle Z { get; set; }
        public AssetSingle Height { get; set; }
        public AssetSingle NormalX { get; set; }
        public AssetSingle NormalY { get; set; }
        public AssetSingle NormalZ { get; set; }
        public AssetColor Color { get; set; }

        public GrassMeshVertex()
        {
        }

        public GrassMeshVertex(EndianBinaryReader reader)
        {
            X = reader.ReadSingle();
            Y = reader.ReadSingle();
            Z = reader.ReadSingle();
            Height = reader.ReadSingle();
            NormalX = reader.ReadSingle();
            NormalY = reader.ReadSingle();
            NormalZ = reader.ReadSingle();
            Color = reader.ReadColor();
        }

        public void Serialize(EndianBinaryWriter writer)
        {
            writer.Write(X);
            writer.Write(Y);
            writer.Write(Z);
            writer.Write(Height);
            writer.Write(NormalX);
            writer.Write(NormalY);
            writer.Write(NormalZ);
            writer.Write(Color);
        }
    }

    public class AssetGRSM : BaseAsset, IPositionableAsset
    {
        private const string categoryName = "Grass Mesh";

        [Category(categoryName)]
        public AssetSingle MinX { get; set; }
        [Category(categoryName)]
        public AssetSingle MinY { get; set; }
        [Category(categoryName)]
        public AssetSingle MinZ { get; set; }
        [Category(categoryName)]
        public AssetSingle MaxX { get; set; }
        [Category(categoryName)]
        public AssetSingle MaxY { get; set; }
        [Category(categoryName)]
        public AssetSingle MaxZ { get; set; }
        [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public GrassMeshVertex[] Vertices { get; set; }
        [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public DashTrackPortal[] Triangles { get; set; }

        public AssetGRSM(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader)
        {
            var numVertices = reader.ReadUInt32();
            var numTriangles = reader.ReadUInt32();

            MinX = reader.ReadSingle();
            MinY = reader.ReadSingle();
            MinZ = reader.ReadSingle();
            MaxX = reader.ReadSingle();
            MaxY = reader.ReadSingle();
            MaxZ = reader.ReadSingle();

            Vertices = new GrassMeshVertex[numVertices];
            for (int i = 0; i < Vertices.Length; i++)
                Vertices[i] = new GrassMeshVertex(reader);

            Triangles = new DashTrackPortal[numTriangles];
            for (int i = 0; i < Triangles.Length; i++)
                Triangles[i] = new DashTrackPortal(reader);
        }

        public override void Serialize(EndianBinaryWriter writer)
        {
            base.Serialize(writer);
            writer.Write(Vertices.Length);
            writer.Write(Triangles.Length);

            writer.Write(MinX);
            writer.Write(MinY);
            writer.Write(MinZ);
            writer.Write(MaxX);
            writer.Write(MaxY);
            writer.Write(MaxZ);

            foreach (var v in Vertices)
                v.Serialize(writer);

            foreach (var t in Triangles)
                t.Serialize(writer);

            SerializeLinks(writer);
        }

        [Browsable(false)]
        public AssetSingle PositionX { get => 0; set { } }
        [Browsable(false)]
        public AssetSingle PositionY { get => 0; set { } }
        [Browsable(false)]
        public AssetSingle PositionZ { get => 0; set { } }
    }
}