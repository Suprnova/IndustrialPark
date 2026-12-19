using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading;

namespace IndustrialPark.Archives;

/// <summary>
/// Shared, SharpDX-free, WinForms-free utility for reading, transforming, and exporting
/// RenderWare model sections with synchronized save-and-restore protection around
/// <see cref="ReadFileMethods.treatStuffAsByteArray"/>.
/// </summary>
public static class RenderWareModelSectionUtility
{
    private static readonly object TreatStuffSync = new();

    public static T ExecuteWithTreatStuffAsByteArray<T>(bool treatStuffAsByteArray, Func<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        lock (TreatStuffSync)
        {
            bool previous = ReadFileMethods.treatStuffAsByteArray;
            ReadFileMethods.treatStuffAsByteArray = treatStuffAsByteArray;
            try
            {
                return action();
            }
            finally
            {
                ReadFileMethods.treatStuffAsByteArray = previous;
            }
        }
    }

    public static RWSection[] ReadSections(byte[] data, out RWVersion renderWareVersion, bool treatStuffAsByteArray = false)
    {
        RWSection[] sections = ExecuteWithTreatStuffAsByteArray(
            treatStuffAsByteArray,
            () => ReadFileMethods.ReadRenderWareFile(data));

        renderWareVersion = sections != null && sections.Length > 0
            ? sections[0].renderWareVersion
            : default;

        return sections ?? Array.Empty<RWSection>();
    }

    public static RWSection[] ReadSections(byte[] data, out int renderWareVersion, bool treatStuffAsByteArray = true)
    {
        if (data == null || data.Length == 0)
        {
            renderWareVersion = 0;
            return Array.Empty<RWSection>();
        }

        RWSection[] sections = ExecuteWithTreatStuffAsByteArray(
            treatStuffAsByteArray,
            () => ReadFileMethods.ReadRenderWareFile(data));

        renderWareVersion = sections != null && sections.Length > 0 && sections[0] != null
            ? sections[0].renderWareVersion
            : 0;

        return sections ?? Array.Empty<RWSection>();
    }

    public static (RWSection[] Sections, RWVersion RenderWareVersion) ReadValidatedSections(
        byte[] data,
        bool treatStuffAsByteArray = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (data == null || data.Length == 0)
            throw new InvalidDataException("Model data is empty or contains no RenderWare sections.");

        RWSection[] sections;
        try
        {
            sections = ExecuteWithTreatStuffAsByteArray(
                treatStuffAsByteArray,
                () => ReadFileMethods.ReadRenderWareFile(data));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"Failed to parse RenderWare model data: {ex.Message}", ex);
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (sections == null || sections.Length == 0)
            throw new InvalidDataException("Model data does not contain any valid RenderWare sections.");

        return (sections, sections[0].renderWareVersion);
    }

    public static byte[] ExportSections(RWSection[] sections, RWVersion renderWareVersion, bool treatStuffAsByteArray = false) =>
        ExecuteWithTreatStuffAsByteArray(
            treatStuffAsByteArray,
            () => ReadFileMethods.ExportRenderWareFile(sections, renderWareVersion));

    public static byte[] ExportSections(RWSection[] sections, int renderWareVersion, bool treatStuffAsByteArray = true) =>
        ExecuteWithTreatStuffAsByteArray(
            treatStuffAsByteArray,
            () => ReadFileMethods.ExportRenderWareFile(sections, renderWareVersion));

    public static (byte[] Data, RWVersion RenderWareVersion) ApplyVertexColors(
        byte[] data,
        Func<Vector4, Vector4> getColor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(getColor);
        var (sections, renderWareVersion) = ReadValidatedSections(data, treatStuffAsByteArray: false, cancellationToken);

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
        return (ExportSections(sections, renderWareVersion, treatStuffAsByteArray: false), renderWareVersion);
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

    public static string[] ExtractTextureNames(RWSection[] sections)
    {
        if (sections == null || sections.Length == 0)
            return Array.Empty<string>();

        var names = new List<string>();
        var seen = new HashSet<string>();

        foreach (RWSection rws in sections)
            if (rws is Clump_0010 clump && clump.geometryList?.geometryList != null)
            {
                foreach (Geometry_000F geo in clump.geometryList.geometryList)
                    if (geo?.materialList?.materialList != null)
                        foreach (Material_0007 mat in geo.materialList.materialList)
                            if (mat?.texture?.diffuseTextureName != null)
                            {
                                string textureName = mat.texture.diffuseTextureName.stringString;
                                if (seen.Add(textureName))
                                    names.Add(textureName);
                            }
            }
            else if (rws is World_000B world)
            {
                if (world.materialList?.materialList != null)
                    foreach (Material_0007 mat in world.materialList.materialList)
                        if (mat?.texture?.diffuseTextureName != null)
                        {
                            string textureName = mat.texture.diffuseTextureName.stringString;
                            if (seen.Add(textureName))
                                names.Add(textureName);
                        }
            }

        return names.Count == 0 ? Array.Empty<string>() : names.ToArray();
    }

    public static string[] ExtractTextureNames(byte[] data, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (data == null || data.Length == 0)
            return Array.Empty<string>();

        try
        {
            RWSection[] sections = ReadSections(data, out RWVersion _, treatStuffAsByteArray: false);
            cancellationToken.ThrowIfCancellationRequested();
            return ExtractTextureNames(sections);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public static bool TryApplyMaterialColors(
        byte[] data,
        Func<Vector3> nextColorVector,
        out byte[] updatedData)
        => TryApplyMaterialColors(data, nextColorVector, ParseModelSectionsWithByteArray, out updatedData);

    public static bool TryApplyMaterialColors(
        byte[] data,
        Func<Vector3> nextColorVector,
        Func<byte[], (RWSection[] Sections, int RenderWareVersion)> parseModel,
        out byte[] updatedData)
    {
        ArgumentNullException.ThrowIfNull(nextColorVector);
        ArgumentNullException.ThrowIfNull(parseModel);

        const float max = 255f;
        var (sections, renderWareVersion) = parseModel(data);
        if (sections == null || sections.Length == 0)
        {
            updatedData = null;
            return false;
        }

        bool hasMaterials = false;

        foreach (RWSection rws in sections)
            if (rws is Clump_0010 clump && clump.geometryList?.geometryList != null)
                foreach (Geometry_000F geo in clump.geometryList.geometryList)
                    if (geo?.materialList?.materialList != null)
                        foreach (Material_0007 mat in geo.materialList.materialList)
                        {
                            if (mat?.materialStruct == null)
                                continue;

                            var color = nextColorVector();
                            mat.materialStruct.color = new RenderWareFile.Color(
                                (byte)(color.X * max),
                                (byte)(color.Y * max),
                                (byte)(color.Z * max),
                                mat.materialStruct.color.A);
                            hasMaterials = true;
                        }

        if (!hasMaterials)
        {
            updatedData = null;
            return false;
        }

        updatedData = ExportSections(sections, renderWareVersion, treatStuffAsByteArray: true);
        return true;
    }

    private static (RWSection[] Sections, int RenderWareVersion) ParseModelSectionsWithByteArray(byte[] data)
    {
        RWSection[] sections = ReadSections(data, out int renderWareVersion, treatStuffAsByteArray: true);
        return (sections, renderWareVersion);
    }
}
