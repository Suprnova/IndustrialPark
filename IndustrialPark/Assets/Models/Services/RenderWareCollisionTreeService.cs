using IndustrialPark.Archives;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Linq;
using System.Threading;
using IndustrialPark.Models.CollisionTree;

namespace IndustrialPark.Assets;

public static class RenderWareCollisionTreeService
{
    public static (byte[] Data, RWVersion RenderWareVersion) RemoveCollisionTreeData(
        byte[] data,
        CancellationToken cancellationToken = default)
    {
        var (sections, renderWareVersion) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(data, treatStuffAsByteArray: true, cancellationToken);

        foreach (RWSection rws in sections)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (rws is Clump_0010 clump && clump.geometryList?.geometryList != null)
            {
                foreach (Geometry_000F geom in clump.geometryList.geometryList)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (geom?.geometryExtension?.extensionSectionList != null)
                        geom.geometryExtension.RemoveAll(ex => ex != null && ex.sectionIdentifier == RenderWareFile.Section.CollisionPLG);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return (RenderWareModelSectionUtility.ExportSections(sections, renderWareVersion, treatStuffAsByteArray: true), renderWareVersion);
    }

    public static (byte[] Data, RWVersion RenderWareVersion) BuildCollisionTreeData(
        byte[] data,
        GameVersion game,
        bool isNativeData,
        CollTreeVersion ver = CollTreeVersion.NONE,
        CancellationToken cancellationToken = default)
    {
        var (sections, renderWareVersion) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(data, cancellationToken);

        if (ver == CollTreeVersion.NONE)
            ver = (renderWareVersion >= (3, 6, 0, 1)) ? CollTreeVersion.COLLTREE_36 : CollTreeVersion.COLLTREE_31;

        if (game <= GameVersion.BFBB && ver > CollTreeVersion.COLLTREE_31)
            throw new NotSupportedException("Scooby/BFBB only support version 3.1 collision plg's");

        if (isNativeData)
            throw new Exception("Native Data");

        foreach (RWSection rws in sections)
            if (rws is Clump_0010 clump)
            {
                Geometry_000F[] geometries = clump.geometryList?.geometryList;
                if (geometries == null || geometries.All(g => g?.geometryStruct?.triangles == null || g.geometryStruct.triangles.Length == 0))
                    throw new Exception("No geometry faces");
            }

        foreach (RWSection rws in sections)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (rws is Clump_0010 clump && clump.geometryList?.geometryList != null)
                foreach (Geometry_000F geom in clump.geometryList.geometryList)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (geom == null)
                        continue;

                    if (geom.geometryExtension?.extensionSectionList != null)
                        geom.geometryExtension.RemoveAll(ex => ex != null && ex.sectionIdentifier == RenderWareFile.Section.CollisionPLG);

                    if (geom.geometryStruct?.triangles == null || geom.geometryStruct.triangles.Length == 0)
                        continue;

                    CollisionMeshValidator.ValidateGeometry(geom, out _, out _);

                    if (geom.geometryExtension == null)
                        geom.geometryExtension = new Extension_0003();
                    else if (geom.geometryExtension.extensionSectionList == null)
                        geom.geometryExtension.extensionSectionList = Array.Empty<RWSection>();

                    if (ver == CollTreeVersion.COLLTREE_31)
                        geom.geometryExtension.Add(new Collis_31().RpCollisionGeometryBuildData(geom));
                    else
                        geom.geometryExtension.Add(new Collis_36().RpCollisionGeometryBuildData(geom, ver != CollTreeVersion.COLLTREE_36));
                }
            else if (rws is World_000B world)
                BuildCollisionTree(ver, world.firstWorldChunk, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return (RenderWareModelSectionUtility.ExportSections(sections, renderWareVersion, treatStuffAsByteArray: false), renderWareVersion);
    }

    public static void BuildCollisionTree(CollTreeVersion ver, RWSection firstWorldChunk, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (firstWorldChunk is PlaneSector_000A plane)
        {
            BuildCollisionTree(ver, plane.leftSection, cancellationToken);
            BuildCollisionTree(ver, plane.rightSection, cancellationToken);
        }
        else if (firstWorldChunk is AtomicSector_0009 atomic)
        {
            if (atomic.atomicSectorExtension?.extensionSectionList != null)
                atomic.atomicSectorExtension.RemoveAll(ex => ex != null && ex.sectionIdentifier == RenderWareFile.Section.CollisionPLG);

            if (atomic.atomicSectorStruct?.triangleArray == null || atomic.atomicSectorStruct.triangleArray.Length == 0)
                return;

            CollisionMeshValidator.ValidateAtomicSector(atomic, out _, out _);

            if (atomic.atomicSectorExtension == null)
                atomic.atomicSectorExtension = new Extension_0003();
            else if (atomic.atomicSectorExtension.extensionSectionList == null)
                atomic.atomicSectorExtension.extensionSectionList = Array.Empty<RWSection>();

            if (ver == CollTreeVersion.COLLTREE_31)
                atomic.atomicSectorExtension.Add(new Collis_31().RpCollisionAtomicBuildData(atomic));
            else
                atomic.atomicSectorExtension.Add(new Collis_36().RpCollisionAtomicBuildData(atomic, ver != CollTreeVersion.COLLTREE_36));
        }
    }
}
