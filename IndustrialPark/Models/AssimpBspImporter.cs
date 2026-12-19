using Assimp;
using IndustrialPark.Archives;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Linq;

namespace IndustrialPark.Models;

internal static class AssimpBspImporter
{
    internal static RWSection CreateBSPFromAssimp(string fileName, ImportModelSettings settings = null)
    {
        ImportModelSettings bspSettings = NormalizeBspSettings(settings);
        Clump_0010 clump = (Clump_0010)AssimpDffImporter.CreateDFFFromAssimp(fileName, bspSettings);
        return BuildWorldFromClump(clump);
    }

    internal static RWSection BuildBSPFromScene(
        Scene scene,
        ImportModelSettings settings = null,
        Assimp_IO.TryGenerateStripsDelegate tryGenerateStrips = null)
    {
        ArgumentNullException.ThrowIfNull(scene);

        ImportModelSettings bspSettings = NormalizeBspSettings(settings);
        Clump_0010 clump = (Clump_0010)AssimpDffImporter.BuildDFFFromScene(scene, bspSettings, tryGenerateStrips);
        return BuildWorldFromClump(clump);
    }

    internal static World_000B BuildWorldFromClump(Clump_0010 clump)
    {
        Geometry_000F[] geometries = clump?.geometryList?.geometryList;
        if (geometries == null || geometries.Length == 0)
            throw new ArgumentException("Model contains no geometry to import as a BSP world.");
        if (geometries.Length > 1)
            throw new ArgumentException("BSP import requires a single combined geometry.");

        Geometry_000F geometry = geometries[0];
        GeometryStruct_0001 geometryStruct = geometry?.geometryStruct
            ?? throw new ArgumentException("Imported geometry is missing geometry structure data.");

        if (geometryStruct.morphTargets == null || geometryStruct.morphTargets.Length == 0)
            throw new ArgumentException("Imported geometry contains no morph targets.");

        MorphTarget morphTarget = geometryStruct.morphTargets[0];
        Vertex3[] vertices = morphTarget.vertices ?? [];
        RenderWareFile.Triangle[] triangles = geometryStruct.triangles ?? [];

        SharpDX.BoundingBox bounds = vertices.Length > 0
            ? SharpDX.BoundingBox.FromPoints(vertices.Select(v => new SharpDX.Vector3(v.X, v.Y, v.Z)).ToArray())
            : default;

        WorldFlags worldFlags = (WorldFlags)0x00010000 | WorldFlags.UseLighting | WorldFlags.WorldSectorsOverlap;
        if (geometryStruct.GeometryTristrip)
            worldFlags |= WorldFlags.UseTriangleStrips;
        if (geometryStruct.textCoords?.Length > 0)
            worldFlags |= WorldFlags.HasOneSetOfTextCoords;
        if (geometryStruct.vertexColors?.Length > 0)
            worldFlags |= WorldFlags.HasVertexColors;
        if (geometryStruct.GeometryNormals)
            worldFlags |= WorldFlags.HasNormals;
        if (geometryStruct.GeometryModulateMaterialColor)
            worldFlags |= WorldFlags.ModulateMaterialColors;

        BinMeshPLG_050E[] binMeshes = geometry.geometryExtension?.extensionSectionList?
            .OfType<BinMeshPLG_050E>()
            .ToArray() ?? [];

        return new World_000B()
        {
            worldStruct = new WorldStruct_0001()
            {
                rootIsWorldSector = 1,
                inverseOrigin = new Vertex3(-0f, -0f, -0f),
                numTriangles = (uint)triangles.Length,
                numVertices = (uint)vertices.Length,
                numPlaneSectors = 0,
                numAtomicSectors = 1,
                colSectorSize = 0,
                worldFlags = worldFlags,
                boxMaximum = new Vertex3(bounds.Maximum.X, bounds.Maximum.Y, bounds.Maximum.Z),
                boxMinimum = new Vertex3(bounds.Minimum.X, bounds.Minimum.Y, bounds.Minimum.Z),
            },
            materialList = geometry.materialList ?? new MaterialList_0008([]),
            firstWorldChunk = new AtomicSector_0009()
            {
                atomicSectorStruct = new AtomicSectorStruct_0001()
                {
                    matListWindowBase = 0,
                    numTriangles = triangles.Length,
                    numVertices = vertices.Length,
                    boxMaximum = new Vertex3(bounds.Maximum.X, bounds.Maximum.Y, bounds.Maximum.Z),
                    boxMinimum = new Vertex3(bounds.Minimum.X, bounds.Minimum.Y, bounds.Minimum.Z),
                    collSectorPresent = 0,
                    unused = 0,
                    vertexArray = vertices,
                    colorArray = geometryStruct.vertexColors ?? [],
                    uvArray = geometryStruct.textCoords ?? [],
                    triangleArray = triangles,
                },
                atomicSectorExtension = new Extension_0003(binMeshes),
            },
            worldExtension = new Extension_0003(),
        };
    }

    private static ImportModelSettings NormalizeBspSettings(ImportModelSettings settings)
    {
        // Reuse the DFF importer for Assimp processing, material creation, transforms,
        // triangle generation, and bin mesh generation. A BSP has one atomic sector,
        // so force the options that are required by the sector representation.
        ImportModelSettings bspSettings = settings == null ? new ImportModelSettings
        {
            IgnoreMeshColors = true,
            TexCoords = true,
            Normals = true,
        } : new ImportModelSettings
        {
            TriStrips = settings.TriStrips,
            FlipUVs = settings.FlipUVs,
            IgnoreMeshColors = settings.IgnoreMeshColors,
            VertexColors = settings.VertexColors,
            TexCoords = settings.TexCoords,
            Normals = settings.Normals,
            CollTree = settings.CollTree,
        };

        bspSettings.GeoTriangles = true;
        bspSettings.MultiAtomic = false;
        bspSettings.NativeData = false;
        bspSettings.BinMesh = true;
        return bspSettings;
    }
}
