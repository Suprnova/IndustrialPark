using IndustrialPark.Archives;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX.Text;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace IndustrialPark.Assets;

public static class RenderWareSectionMetadataService
{
    public static (RWSection[] Sections, RWVersion RenderWareVersion) ReadValidatedRenderWareSections(
        byte[] data,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (data == null || data.Length == 0)
            throw new InvalidDataException("Model data is empty or contains no RenderWare sections.");

        RWSection[] sections;
        try
        {
            ReadFileMethods.treatStuffAsByteArray = false;
            sections = ReadFileMethods.ReadRenderWareFile(data);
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

    public static bool ExtractHasCollisionPLG(RWSection[] sections)
    {
        if (sections == null || sections.Length == 0)
            return false;

        foreach (RWSection rws in sections)
            if (HasCollPlg(rws))
                return true;

        return false;
    }

    private static bool HasCollPlg(Clump_0010 clump)
    {
        if (clump.geometryList?.geometryList == null)
            return false;

        foreach (Geometry_000F geo in clump.geometryList.geometryList)
            if (geo?.geometryExtension?.extensionSectionList != null)
                foreach (var ext in geo.geometryExtension.extensionSectionList)
                    if (ext != null && ext.sectionIdentifier == RenderWareFile.Section.CollisionPLG)
                        return true;
        return false;
    }

    private static bool HasCollPlg(AtomicSector_0009 atomic)
    {
        if (atomic.atomicSectorExtension?.extensionSectionList == null)
            return false;

        foreach (var ext in atomic.atomicSectorExtension.extensionSectionList)
            if (ext != null && ext.sectionIdentifier == RenderWareFile.Section.CollisionPLG)
                return true;
        return false;
    }

    private static bool HasCollPlg(PlaneSector_000A plane) =>
        HasCollPlg(plane.leftSection) || HasCollPlg(plane.rightSection);

    private static bool HasCollPlg(RWSection section)
    {
        if (section is Clump_0010 clump)
            return HasCollPlg(clump);
        if (section is AtomicSector_0009 atomic)
            return HasCollPlg(atomic);
        if (section is PlaneSector_000A plane)
            return HasCollPlg(plane);
        return false;
    }

    public static bool ExtractIsCollisionModel(RWSection[] sections)
    {
        if (sections == null || sections.Length == 0)
            return false;

        foreach (RWSection rws in sections)
            if (rws is Clump_0010 clump && clump.clumpExtension?.extensionSectionList != null)
                foreach (RWSection section in clump.clumpExtension.extensionSectionList)
                    if (section != null &&
                        section.sectionIdentifier == RenderWareFile.Section.String &&
                        section is GenericSection genericSection &&
                        genericSection.data != null &&
                        genericSection.data.Length >= 4 &&
                        Encoding.ASCII.GetString(genericSection.data, 0, 4).Contains("COLL"))
                        return true;
        return false;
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
            ReadFileMethods.treatStuffAsByteArray = false;
            RWSection[] sections = ReadFileMethods.ReadRenderWareFile(data);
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

    public static uint[] BuildTextureHierarchyHashes(string[] textures)
    {
        if (textures == null || textures.Length == 0)
            return Array.Empty<uint>();

        int count = textures.Length;
        uint[] hashes = new uint[count * 2];
        for (int i = 0; i < count; i++)
        {
            string name = textures[i];
            hashes[i] = BKDRHash.Calculate(name + ".RW3");
            hashes[count + i] = BKDRHash.Calculate(name ?? "");
        }
        return hashes;
    }

    public static AtomicFlags[] ExtractAtomicFlags(RWSection[] sections)
    {
        if (sections == null || sections.Length == 0)
            return Array.Empty<AtomicFlags>();

        var flags = new List<AtomicFlags>();
        foreach (RWSection rws in sections)
            if (rws is Clump_0010 clump && clump.atomicList != null)
                foreach (var atomic in clump.atomicList)
                    if (atomic?.atomicStruct != null)
                        flags.Add(atomic.atomicStruct.flags);

        return flags.ToArray();
    }

    public static bool[] BuildDontDrawMeshFlags(AtomicFlags[] flags, int meshCount)
    {
        if (meshCount < 0)
            meshCount = 0;

        int flagCount = flags?.Length ?? 0;
        int length = Math.Max(flagCount, meshCount);
        bool[] result = new bool[length];

        for (int j = 0; j < flagCount; j++)
            result[j] = (flags[j] & AtomicFlags.Render) == 0;

        return result;
    }

    public static (byte[] Data, RWVersion RenderWareVersion) ApplyAtomicFlagsData(
        byte[] data,
        AtomicFlags[] flags,
        CancellationToken cancellationToken = default)
    {
        var (newData, newVersion, _) = ApplyAtomicFlagsCore(data, flags, cancellationToken);
        return (newData, newVersion);
    }

    internal static (byte[] Data, RWVersion RenderWareVersion, RWSection[] Sections) ApplyAtomicFlagsCore(
        byte[] data,
        AtomicFlags[] flags,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(flags);
        var (sections, renderWareVersion) = ReadValidatedRenderWareSections(data, cancellationToken);

        ApplyAtomicFlagsToSections(sections, flags, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        return (ReadFileMethods.ExportRenderWareFile(sections, renderWareVersion), renderWareVersion, sections);
    }

    public static void ApplyAtomicFlagsToSections(
        RWSection[] sections,
        AtomicFlags[] flags,
        CancellationToken cancellationToken = default)
    {
        if (sections == null || flags == null)
            return;

        int i = 0;
        foreach (RWSection rws in sections)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (rws is Clump_0010 clump && clump.atomicList != null)
            {
                foreach (var atomic in clump.atomicList)
                {
                    if (atomic?.atomicStruct == null)
                        continue;

                    if (i >= flags.Length)
                        continue;

                    atomic.atomicStruct.flags = flags[i];
                    i++;
                }
            }
        }
    }
}
