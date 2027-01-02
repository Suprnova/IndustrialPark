using RenderWareFile;
using RenderWareFile.Sections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Assets;

public class HI_Tags_BEEF03 : GenericAssetDataContainer
{
    public int RenderWareVersion;

    [Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public Vertex3[] vertexList { get; set; }

    public HI_Tags_BEEF03(EndianReader reader)
    {
        using (var leReader = reader.WithEndianness(Endianness.Little))
        {
            leReader.ReadInt32();
            leReader.ReadInt32();
            RenderWareVersion = leReader.ReadInt32();
        }

        using var beReader = reader.WithEndianness(Endianness.Big);

        int vCount = beReader.ReadInt32();
        vertexList = new Vertex3[beReader.RequireEntries(vCount, 12)];
        for (int i = 0; i < vCount; i++)
            vertexList[i] = new Vertex3(beReader.ReadSingle(), beReader.ReadSingle(), beReader.ReadSingle());
    }

    public HI_Tags_BEEF03(params Clump_0010[] clumps)
    {
        List<Vertex3> vertices = new();
        foreach (var clump in clumps.ToArray().Reverse())
            foreach (var geo in clump.geometryList.geometryList.ToArray().Reverse())
                foreach (var binmeshplg in geo.geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>())
                    foreach (var binmesh in binmeshplg.binMeshList)
                        foreach (var i in binmesh.vertexIndices)
                            vertices.Add(geo.geometryStruct.morphTargets[0].vertices[i]);
        this.vertexList = vertices.ToArray();
    }

    public HI_Tags_BEEF03()
    {
        vertexList = [];
    }

    public override void Serialize(EndianWriter writer)
    {
        var fileStart = writer.BaseStream.Position;
        writer.Write(new byte[12]);

        using (var beWriter = writer.WithEndianness(Endianness.Big))
        {
            beWriter.Write(vertexList.Length);
            foreach (Vertex3 v in vertexList)
            {
                beWriter.Write(v.X);
                beWriter.Write(v.Y);
                beWriter.Write(v.Z);
            }
        }

        var fileEnd = writer.BaseStream.Position;

        writer.BaseStream.Position = fileStart;
        using (var leWriter = writer.WithEndianness(Endianness.Little))
        {
            leWriter.Write((int)Section.HI_TAGS_BEEF03);
            leWriter.Write((uint)(fileEnd - fileStart - 0xC));
            leWriter.Write(RenderWareVersion);
        }

        writer.BaseStream.Position = fileEnd;
    }
}
