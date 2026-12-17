using HipHopFile;
using SharpDX;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;

namespace IndustrialPark.Assets
{
    public class DashTrackTriangle
    {
        public ushort Vertex1 { get; set; }
        public ushort Vertex2 { get; set; }
        public ushort Vertex3 { get; set; }
        public ushort Flags { get; set; }
        public AssetSingle U1 { get; set; }
        public AssetSingle V1 { get; set; }
        public AssetSingle U2 { get; set; }
        public AssetSingle V2 { get; set; }
        public AssetSingle U3 { get; set; }
        public AssetSingle V3 { get; set; }

        public DashTrackTriangle()
        {
        }

        public DashTrackTriangle(EndianBinaryReader reader)
        {
            Vertex1 = reader.ReadUInt16();
            Vertex2 = reader.ReadUInt16();
            Vertex3 = reader.ReadUInt16();
            Flags = reader.ReadUInt16();
            U1 = reader.ReadSingle();
            U2 = reader.ReadSingle();
            U3 = reader.ReadSingle();
            V1 = reader.ReadSingle();
            V2 = reader.ReadSingle();
            V3 = reader.ReadSingle();
        }

        public void Serialize(EndianBinaryWriter writer)
        {
            writer.Write(Vertex1);
            writer.Write(Vertex2);
            writer.Write(Vertex3);
            writer.Write(Flags);
            writer.Write(U1);
            writer.Write(U2);
            writer.Write(U3);
            writer.Write(V1);
            writer.Write(V2);
            writer.Write(V3);
        }
    }

    public class DashTrackPortal
    {
        public ushort Vertex1 { get; set; }
        public ushort Vertex2 { get; set; }
        public ushort Vertex3 { get; set; }

        public DashTrackPortal()
        {
        }

        public DashTrackPortal(EndianBinaryReader reader)
        {
            Vertex1 = reader.ReadUInt16();
            Vertex2 = reader.ReadUInt16();
            Vertex3 = reader.ReadUInt16();
        }

        public void Serialize(EndianBinaryWriter writer)
        {
            writer.Write(Vertex1);
            writer.Write(Vertex2);
            writer.Write(Vertex3);
        }
    }

    public class AssetDTRK : BaseAsset, IPositionableAsset
    {
        private const string categoryName = "Dash Track";

        [Category(categoryName)]
        public uint LandableStart { get; set; }
        [Category(categoryName)]
        public uint LeavableStart { get; set; }
        [Category(categoryName)]
        public AssetID Unknown1 { get; set; }
        [Category(categoryName)]
        public AssetID Unknown2 { get; set; }
        [Category(categoryName)]
        public AssetID Unknown3 { get; set; }
        [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public WireVector[] Vertices { get; set; }
        [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public DashTrackTriangle[] Triangles { get; set; }
        [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public DashTrackPortal[] Portals { get; set; }
        [Category(categoryName)]
        public uint LastTriangle { get; set; }
        [Category(categoryName)]
        public AssetSingle LastPositionX { get; set; }
        [Category(categoryName)]
        public AssetSingle LastPositionY { get; set; }

        public AssetDTRK(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, reader)
        {
            var numVertices = reader.ReadUInt32();
            var numTriangles = reader.ReadUInt32();
            LandableStart = reader.ReadUInt32();
            LeavableStart = reader.ReadUInt32();
            Unknown1 = reader.ReadUInt32();
            Unknown2 = reader.ReadUInt32();
            Unknown3 = reader.ReadUInt32();

            Vertices = new WireVector[numVertices];
            for (int i = 0; i < Vertices.Length; i++)
                Vertices[i] = new WireVector(reader);

            Triangles = new DashTrackTriangle[numTriangles];
            for (int i = 0; i < Triangles.Length; i++)
                Triangles[i] = new DashTrackTriangle(reader);

            Portals = new DashTrackPortal[numTriangles];
            for (int i = 0; i < Portals.Length; i++)
                Portals[i] = new DashTrackPortal(reader);
        }

        public override void Serialize(EndianBinaryWriter writer)
        {
            base.Serialize(writer);
            writer.Write(Vertices.Length);
            writer.Write(Triangles.Length);
            writer.Write(LandableStart);
            writer.Write(LeavableStart);
            writer.Write(Unknown1);
            writer.Write(Unknown2);
            writer.Write(Unknown3);

            foreach (var v in Vertices)
            {
                writer.Write(v.X);
                writer.Write(v.Y);
                writer.Write(v.Z);
            }

            foreach (var t in Triangles)
                t.Serialize(writer);

            foreach (var p in Portals)
                p.Serialize(writer);

            SerializeLinks(writer);
        }

        public override void SetDynamicProperties(DynamicTypeDescriptor dt)
        {
            dt.RemoveProperty("LastTriangle");
            dt.RemoveProperty("LastPositionX");
            dt.RemoveProperty("LastPositionY");
            base.SetDynamicProperties(dt);
        }

        [Browsable(false)]
        public AssetSingle PositionX { get => 0; set { } }
        [Browsable(false)]
        public AssetSingle PositionY { get => 0; set { } }
        [Browsable(false)]
        public AssetSingle PositionZ { get => 0; set { } }
    }
}