using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Threading;

namespace IndustrialPark.Assets;

public static class RenderWareVertexColorService
{
    public static (byte[] Data, RWVersion RenderWareVersion) ApplyVertexColorsData(
        byte[] data,
        Func<Vector4, Vector4> getColor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(getColor);
        var (sections, renderWareVersion) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(data, cancellationToken);

        foreach (RWSection rws in sections)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (rws is Clump_0010 clump && clump.geometryList?.geometryList != null)
            {
                for (int i = 0; i < clump.geometryList.geometryList.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    Geometry_000F geo = clump.geometryList.geometryList[i];
                    if (geo == null)
                        continue;

                    if (geo.geometryStruct?.vertexColors != null)
                        ApplyVertexColors(geo, getColor);
                    else if (geo.geometryExtension?.extensionSectionList != null)
                        foreach (var ex in geo.geometryExtension.extensionSectionList)
                            if (ex is NativeDataPLG_0510 { nativeDataStruct: { } nativeDataStruct })
                                if (nativeDataStruct.nativeDataType == NativeDataType.GameCube)
                                    ApplyVertexColors(nativeDataStruct.nativeData, getColor);
                                else if (nativeDataStruct.nativeDataType == NativeDataType.PS2)
                                    ApplyVertexColors(nativeDataStruct.nativeDataPs2, getColor);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return (ReadFileMethods.ExportRenderWareFile(sections, renderWareVersion), renderWareVersion);
    }

    public static void ApplyVertexColors(NativeDataGC nativeData, Func<Vector4, Vector4> getColor)
    {
        if (nativeData?.attr == null || getColor == null)
            return;

        for (int j = 0; j < nativeData.attr.Length; j++)
            if (nativeData.attr[j] is VertexAttribute<RenderWareFile.Color> { attr: rwGCNVertexAttribute.rwGCNVA_CLR0, entries: { } entries })
            {
                for (int k = 0; k < entries.Count; k++)
                {
                    var oldColor = entries[k];
                    var newColor = getColor(
                        new Vector4(oldColor.R / 255f, oldColor.G / 255f, oldColor.B / 255f, oldColor.A / 255f));
                    entries[k] = new RenderWareFile.Color(newColor.X, newColor.Y, newColor.Z, newColor.W);
                }
            }
    }

    public static void ApplyVertexColors(NativeDataPS2 nativeData, Func<Vector4, Vector4> getColor)
    {
        if (nativeData?.Batches == null || getColor == null)
            return;

        foreach (var batch in nativeData.Batches)
        {
            if (batch.Clusters == null)
                continue;

            foreach (var cluster in batch.Clusters)
                if (cluster is Cluster<RenderWareFile.Color> { entryList: { } entryList })
                {
                    for (int i = 0; i < entryList.Count; i++)
                    {
                        RenderWareFile.Color oldColor = entryList[i];
                        Vector4 newColor = getColor(new Vector4(oldColor.R / 255f, oldColor.G / 255f, oldColor.B / 255f, oldColor.A / 255f));
                        entryList[i] = new RenderWareFile.Color(newColor.X, newColor.Y, newColor.Z, newColor.W);
                    }
                }
        }
    }

    public static void ApplyVertexColors(Geometry_000F geometry, Func<Vector4, Vector4> getColor)
    {
        if (geometry?.geometryStruct?.vertexColors == null || getColor == null)
            return;

        for (int i = 0; i < geometry.geometryStruct.vertexColors.Length; i++)
        {
            var oldColor = geometry.geometryStruct.vertexColors[i];
            var newColor = getColor(new Vector4(oldColor.R / 255.0f, oldColor.G / 255.0f, oldColor.B / 255.0f, oldColor.A / 255.0f));
            geometry.geometryStruct.vertexColors[i] = new RenderWareFile.Color(newColor.X, newColor.Y, newColor.Z, newColor.W);
        }
    }
}
