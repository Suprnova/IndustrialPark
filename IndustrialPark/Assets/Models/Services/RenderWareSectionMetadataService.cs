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
        CancellationToken cancellationToken = default) =>
        ReadValidatedRenderWareSections(data, treatStuffAsByteArray: false, cancellationToken);

    public static (RWSection[] Sections, RWVersion RenderWareVersion) ReadValidatedRenderWareSections(
        byte[] data,
        bool treatStuffAsByteArray,
        CancellationToken cancellationToken = default) =>
        RenderWareModelSectionUtility.ReadValidatedSections(data, treatStuffAsByteArray, cancellationToken);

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

    public static string[] ExtractTextureNames(RWSection[] sections) =>
        RenderWareModelSectionUtility.ExtractTextureNames(sections);

    public static string[] ExtractTextureNames(byte[] data, CancellationToken cancellationToken = default) =>
        RenderWareModelSectionUtility.ExtractTextureNames(data, cancellationToken);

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
        var (sections, renderWareVersion) = ReadValidatedRenderWareSections(data, treatStuffAsByteArray: true, cancellationToken);

        ApplyAtomicFlagsToSections(sections, flags, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        return (RenderWareModelSectionUtility.ExportSections(sections, renderWareVersion, treatStuffAsByteArray: true), renderWareVersion, sections);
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
