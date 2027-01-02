using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Rendering;

/// <summary>
/// Coordinates decoding of GameCube and PS2 RenderWare native geometry data into GPU meshes and subsets.
/// </summary>
internal sealed class RenderWareNativeDataDecoder
{
    private readonly RenderWareGeometryBuilder _builder;

    public RenderWareNativeDataDecoder(RenderWareGeometryBuilder builder)
    {
        _builder = builder;
    }

    public void AddNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, RWSection geo)
    {
        _builder.Model.isNativeData = true;
        GameCubeNativeDataDecoder.TryExtractNativeData(
            extension,
            out NativeDataGC n,
            out NativeDataPS2 nativeps2,
            out bool hasEmptyBinMesh,
            requireTypedNativeData: true);

        if (hasEmptyBinMesh)
        {
            var model = _builder.Model;
            RenderWareModelFile.AtomicBounds bounds = RenderWareModelFile.ComputeAtomicBounds(
                model.vertexListG,
                model.vertexListG.Count,
                0,
                model.triangleList.Count,
                0);
            model.AddToMeshList(null, bounds);
            return;
        }

        if (n != null)
            AddGameCubeNativeData(device, extension, materialStream, transformMatrix, n, geo);
        else if (nativeps2 != null)
            AddPS2NativeData(device, extension, materialStream, transformMatrix, nativeps2, geo);
        else
            throw new InvalidDataException("RenderWare native data section did not contain supported GameCube or PS2 native geometry data.");
    }

    internal static List<VertexColoredTexturedNormalized> DecodePS2NativeGeometry(
        NativeDataPS2 nativeps2,
        Matrix transformMatrix,
        List<Vector3> vertexListG,
        List<PickingTriangle> triangleList,
        ref int triangleListOffset) =>
        RenderWarePs2NativeDecoder.DecodePS2NativeGeometry(
            nativeps2,
            transformMatrix,
            vertexListG,
            triangleList,
            ref triangleListOffset);

    public void AddPS2NativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, NativeDataPS2 nativeps2, RWSection geo) =>
        RenderWarePs2NativeDecoder.AddPS2NativeData(_builder, device, extension, materialStream, transformMatrix, nativeps2, geo);

    internal static List<VertexColoredTexturedNormalized> DecodeGameCubeNativeVertices(
        NativeDataGC n,
        Matrix transformMatrix,
        List<Vector3> vertexListG,
        List<PickingTriangle> triangleList,
        ref int triangleListOffset,
        out List<(int MaterialIndex, int StartIndex, int VertexCount)> subsets,
        out bool hasLightmapCoords) =>
        RenderWareGameCubeNativeDecoder.DecodeGameCubeNativeVertices(
            n,
            transformMatrix,
            vertexListG,
            triangleList,
            ref triangleListOffset,
            out subsets,
            out hasLightmapCoords);

    public void AddGameCubeNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> materialStream, Matrix transformMatrix, NativeDataGC n, RWSection geo) =>
        RenderWareGameCubeNativeDecoder.AddGameCubeNativeData(_builder, device, extension, materialStream, transformMatrix, n, geo);
}
