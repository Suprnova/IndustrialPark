using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Models;

public static class BSP_IO
{
    public static void ConvertBSPtoOBJ(string fileName, RWSection[] bspFile, bool flipUVs)
    {
        string materialLibrary = Path.ChangeExtension(fileName, "MTL");
        string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(fileName);

        using StreamWriter objWriter = new StreamWriter(Path.ChangeExtension(fileName, "OBJ"), false);
        WriteBSPtoOBJ(
            objWriter,
            fileNameWithoutExtension,
            Path.GetFileName(materialLibrary),
            bspFile,
            flipUVs,
            materialList => WriteMaterialLib(materialList, materialLibrary));
    }

    internal static void WriteBSPtoOBJ(
        TextWriter objWriter,
        TextWriter mtlWriter,
        string objectName,
        string materialLibraryFileName,
        RWSection[] bspFile,
        bool flipUVs)
    {
        WriteBSPtoOBJ(
            objWriter,
            objectName,
            materialLibraryFileName,
            bspFile,
            flipUVs,
            materialList =>
            {
                if (mtlWriter != null)
                    WriteMaterialLib(materialList, mtlWriter);
            });
    }

    private static void WriteBSPtoOBJ(
        TextWriter objWriter,
        string objectName,
        string materialLibraryFileName,
        RWSection[] bspFile,
        bool flipUVs,
        Action<MaterialList_0008> writeMaterialLib)
    {
        if (bspFile == null)
            return;

        int totalVertexIndices = 1;
        List<Triangle> triangleList = new List<Triangle>();

        foreach (RWSection rw in bspFile)
        {
            if (rw is World_000B w)
            {
                objWriter.WriteLine("# Exported by Heroes Power Plant");
                objWriter.WriteLine("mtllib " + materialLibraryFileName);
                objWriter.WriteLine();
                if (w.firstWorldChunk?.sectionIdentifier == Section.AtomicSector)
                {
                    GetAtomicTriangleList(objWriter, (AtomicSector_0009)w.firstWorldChunk, ref triangleList, ref totalVertexIndices, flipUVs);
                }
                else if (w.firstWorldChunk?.sectionIdentifier == Section.PlaneSector)
                {
                    GetPlaneTriangleList(objWriter, (PlaneSector_000A)w.firstWorldChunk, ref triangleList, ref totalVertexIndices, flipUVs);
                }

                Material_0007[] materials = w.materialList?.materialList;
                int materialCount = materials?.Length ?? 0;
                List<Triangle>[] trianglesByMaterial = new List<Triangle>[materialCount];
                foreach (Triangle j in triangleList)
                {
                    if ((uint)j.materialIndex < (uint)materialCount)
                    {
                        trianglesByMaterial[j.materialIndex] ??= new List<Triangle>();
                        trianglesByMaterial[j.materialIndex].Add(j);
                    }
                }

                for (int i = 0; i < materialCount; i++)
                {
                    string materialName = AssimpMathAndMaterialHelpers.TryGetDiffuseTextureName(materials[i], out string diffuseTextureName)
                        ? diffuseTextureName
                        : "default";

                    objWriter.WriteLine("g " + objectName + "_" + materialName);
                    objWriter.WriteLine("usemtl " + materialName + "_m");

                    List<Triangle> materialTriangles = trianglesByMaterial[i];
                    if (materialTriangles != null)
                    {
                        foreach (Triangle j in materialTriangles)
                        {
                            ObjTextFormatter.WriteFaceLine(objWriter, j.vertex1, j.vertex2, j.vertex3);
                        }
                    }

                    objWriter.WriteLine();
                }

                if (w.materialList != null)
                    writeMaterialLib(w.materialList);
            }
        }
    }

    private static void GetPlaneTriangleList(TextWriter objWriter, PlaneSector_000A planeSection, ref List<Triangle> triangleList, ref int totalVertexIndices, bool flipUVs)
    {
        if (planeSection.leftSection is AtomicSector_0009 a1)
        {
            GetAtomicTriangleList(objWriter, a1, ref triangleList, ref totalVertexIndices, flipUVs);
        }
        else if (planeSection.leftSection is PlaneSector_000A p1)
        {
            GetPlaneTriangleList(objWriter, p1, ref triangleList, ref totalVertexIndices, flipUVs);
        }

        if (planeSection.rightSection is AtomicSector_0009 a2)
        {
            GetAtomicTriangleList(objWriter, a2, ref triangleList, ref totalVertexIndices, flipUVs);
        }
        else if (planeSection.rightSection is PlaneSector_000A p2)
        {
            GetPlaneTriangleList(objWriter, p2, ref triangleList, ref totalVertexIndices, flipUVs);
        }
    }

    private static void GetAtomicTriangleList(TextWriter objWriter, AtomicSector_0009 AtomicSector, ref List<Triangle> triangleList, ref int totalVertexIndices, bool flipUVs)
    {
        if (AtomicSector?.atomicSectorStruct == null)
            return;

        if (AtomicSector.atomicSectorStruct.isNativeData)
        {
            GetNativeTriangleList(objWriter, AtomicSector.atomicSectorExtension, ref triangleList, ref totalVertexIndices, flipUVs);
            return;
        }

        //Write vertex list to obj
        if (AtomicSector.atomicSectorStruct.vertexArray != null)
            foreach (Vertex3 i in AtomicSector.atomicSectorStruct.vertexArray)
                ObjTextFormatter.WriteVector3Line(objWriter, "v ", i);

        objWriter.WriteLine();

        //Write uv list to obj
        if (AtomicSector.atomicSectorStruct.uvArray != null)
        {
            if (flipUVs)
                foreach (Vertex2 i in AtomicSector.atomicSectorStruct.uvArray)
                    ObjTextFormatter.WriteUvLine(objWriter, i.X, -i.Y);
            else
                foreach (Vertex2 i in AtomicSector.atomicSectorStruct.uvArray)
                    ObjTextFormatter.WriteUvLine(objWriter, i.X, i.Y);
        }
        objWriter.WriteLine();

        // Write vcolors to obj
        if (AtomicSector.atomicSectorStruct.colorArray != null)
            foreach (Color i in AtomicSector.atomicSectorStruct.colorArray)
                ObjTextFormatter.WriteColorLine(objWriter, i);

        objWriter.WriteLine();

        if (AtomicSector.atomicSectorStruct.triangleArray != null)
        {
            triangleList.EnsureCapacity(triangleList.Count + AtomicSector.atomicSectorStruct.triangleArray.Length);
            foreach (RenderWareFile.Triangle i in AtomicSector.atomicSectorStruct.triangleArray)
            {
                triangleList.Add(new Triangle
                {
                    materialIndex = i.materialIndex,
                    vertex1 = i.vertex1 + totalVertexIndices,
                    vertex2 = i.vertex2 + totalVertexIndices,
                    vertex3 = i.vertex3 + totalVertexIndices,
                });
            }
        }

        if (AtomicSector.atomicSectorStruct.vertexArray != null)
            totalVertexIndices += AtomicSector.atomicSectorStruct.vertexArray.Length;
    }

    private static void GetNativeTriangleList(TextWriter objWriter, Extension_0003 extension, ref List<Triangle> triangleList, ref int totalVertexIndices, bool flipUVs)
    {
        GameCubeNativeDataDecoder.TryExtractNativeData(
            extension,
            out NativeDataGC n,
            out _,
            out bool hasEmptyBinMesh,
            requireTypedNativeData: false);

        if (hasEmptyBinMesh)
            return;

        if (n == null)
            throw new InvalidDataException("Native atomic sector is missing NativeDataPLG_0510 GameCube native data.");

        if (n.attr == null || n.displayList == null)
            return;

        GameCubeAttributeTable attributes = GameCubeNativeDataDecoder.ExtractAttributes(n);

        List<Vertex3> vertexList_final = new List<Vertex3>();
        List<Vertex3> normalList_final = new List<Vertex3>();
        List<Color> colorList_final = new List<Color>();
        List<Vertex2> textCoordList_final = new List<Vertex2>();

        foreach (TriangleDeclaration td in n.displayList)
        {
            if (td?.strips == null)
                continue;

            foreach (TriangleStrip tl in td.strips)
            {
                if (tl?.indices == null)
                    continue;

                GameCubeNativeDataDecoder.DecodeStripAttributesStrict(
                    tl,
                    in attributes,
                    vertexList_final,
                    normalList_final,
                    colorList_final,
                    textCoordList_final);

                bool control = true;

                if (vertexList_final.Count > 2)
                    triangleList.EnsureCapacity(triangleList.Count + (vertexList_final.Count - 2));

                for (int i = 2; i < vertexList_final.Count; i++)
                {
                    if (control)
                    {
                        triangleList.Add(new Triangle
                        {
                            materialIndex = td.MaterialIndex,
                            vertex1 = i - 2 + totalVertexIndices,
                            vertex2 = i - 1 + totalVertexIndices,
                            vertex3 = i + totalVertexIndices
                        });
                    }
                    else
                    {
                        triangleList.Add(new Triangle
                        {
                            materialIndex = td.MaterialIndex,
                            vertex1 = i - 2 + totalVertexIndices,
                            vertex2 = i + totalVertexIndices,
                            vertex3 = i - 1 + totalVertexIndices
                        });
                    }
                    control = !control;
                }

                //Write vertex list to obj
                foreach (Vertex3 i in vertexList_final)
                    ObjTextFormatter.WriteVector3Line(objWriter, "v ", i);

                objWriter.WriteLine();

                //Write normal list to obj
                foreach (Vertex3 i in normalList_final)
                    ObjTextFormatter.WriteVector3Line(objWriter, "vn ", i);

                objWriter.WriteLine();

                //Write uv list to obj
                if (textCoordList_final.Count > 0)
                {
                    if (flipUVs)
                        foreach (Vertex2 i in textCoordList_final)
                            ObjTextFormatter.WriteUvLine(objWriter, i.X, -i.Y);
                    else
                        foreach (Vertex2 i in textCoordList_final)
                            ObjTextFormatter.WriteUvLine(objWriter, i.X, i.Y);
                }
                objWriter.WriteLine();

                // Write vcolors to obj
                if (colorList_final.Count > 0)
                    foreach (Color i in colorList_final)
                        ObjTextFormatter.WriteColorLine(objWriter, i);

                objWriter.WriteLine();

                totalVertexIndices += vertexList_final.Count;
            }
        }
    }

    private static void WriteMaterialLib(MaterialList_0008 materialList, string materialLibrary)
    {
        using StreamWriter mtlWriter = new StreamWriter(materialLibrary, false);
        WriteMaterialLib(materialList, mtlWriter);
    }

    internal static void WriteMaterialLib(MaterialList_0008 materialList, TextWriter mtlWriter) =>
        ObjTextFormatter.WriteMaterialLib(materialList, mtlWriter);
}