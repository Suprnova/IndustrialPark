using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest;

public class Picking32BitTests
{
    private const int PastUInt16VertexCount = ushort.MaxValue + 1; // 65,536

    private sealed class StubModelAdapter : IModelResourceAdapter
    {
        private readonly RenderWareModelFile model;

        public StubModelAdapter(uint assetId, RenderWareModelFile model, Matrix? transform = null)
        {
            AssetID = assetId;
            this.model = model;
            TransformMatrix = transform ?? Matrix.Identity;
        }

        public uint AssetID { get; }
        public object TargetAsset => null;
        public string FileNameWithoutExtension => "model_32bit";
        public Matrix TransformMatrix { get; }
        public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected) { }
        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer assetRenderer) => model;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }
        public AssetMODL ResolveExportableModl(AssetRenderer renderer) => null;
    }

    private static T CreateStub<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static Material_0007 CreateDefaultMaterial()
    {
        return new Material_0007(
            new MaterialStruct_0001
            {
                color = new RenderWareFile.Color(255, 255, 255, 255),
                ambient = 1f,
                diffuse = 1f,
                specular = 0f,
                isTextured = 0,
            },
            null,
            new Extension_0003(Array.Empty<RWSection>()));
    }

    private static AtomicSector_0009 CreateWorldSector(Vertex3[] vertices, Triangle[] triangles)
    {
        var colors = new RenderWareFile.Color[vertices.Length];
        var uvs = new Vertex2[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            colors[i] = new RenderWareFile.Color(255, 255, 255, 255);
            uvs[i] = new Vertex2(0f, 0f);
        }

        var sectorStruct = CreateStub<AtomicSectorStruct_0001>();
        sectorStruct.vertexArray = vertices;
        sectorStruct.colorArray = colors;
        sectorStruct.uvArray = uvs;
        sectorStruct.triangleArray = triangles;

        var sector = CreateStub<AtomicSector_0009>();
        sector.atomicSectorStruct = sectorStruct;
        sector.atomicSectorExtension = new Extension_0003(Array.Empty<RWSection>());
        return sector;
    }

    private static Geometry_000F CreateClumpGeometry(
        Vertex3[] vertices,
        Triangle[] triangles = null,
        BinMesh[] binMeshes = null,
        bool isTriStrip = false)
    {
        var morphTarget = new MorphTarget
        {
            hasVertices = 1,
            hasNormals = 0,
            vertices = vertices,
            normals = Array.Empty<Vertex3>(),
        };

        var extensionSections = new List<RWSection>();
        if (binMeshes != null && binMeshes.Length > 0)
        {
            var binMeshSection = new BinMeshPLG_050E
            {
                binMeshHeaderFlags = isTriStrip ? BinMeshHeaderFlags.TriangleStrip : BinMeshHeaderFlags.TriangleList,
                numMeshes = binMeshes.Length,
                binMeshList = binMeshes,
            };
            typeof(RWSection)
                .GetProperty(nameof(RWSection.sectionIdentifier))!
                .SetValue(binMeshSection, Section.BinMeshPLG);
            extensionSections.Add(binMeshSection);
        }

        var flags = GeometryFlags.rpGEOMETRYPOSITIONS;
        if (isTriStrip)
            flags |= GeometryFlags.rpGEOMETRYTRISTRIP;

        var matList = CreateStub<MaterialList_0008>();
        matList.materialList = [CreateDefaultMaterial()];

        var geo = CreateStub<Geometry_000F>();
        geo.geometryStruct = new GeometryStruct_0001
        {
            geometryFlags = flags,
            numVertices = vertices.Length,
            numTriangles = triangles?.Length ?? 0,
            morphTargets = [morphTarget],
            triangles = triangles ?? Array.Empty<Triangle>(),
        };
        geo.materialList = matList;
        geo.geometryExtension = new Extension_0003(extensionSections.ToArray());
        return geo;
    }

    private static Clump_0010 CreateClump(params Geometry_000F[] geometries)
    {
        var frames = new Frame[geometries.Length];
        var atomics = new Atomic_0014[geometries.Length];
        for (int i = 0; i < geometries.Length; i++)
        {
            frames[i] = new Frame
            {
                rotationMatrix = new RenderWareFile.Sections.Matrix3x3
                {
                    M11 = 1f, M22 = 1f, M33 = 1f,
                },
                position = new Vertex3(0f, 0f, 0f),
                parentFrame = -1,
            };
            var atomicStruct = CreateStub<AtomicStruct_0001>();
            atomicStruct.frameIndex = i;
            atomicStruct.geometryIndex = i;
            atomics[i] = new Atomic_0014 { atomicStruct = atomicStruct };
        }

        var frameList = new FrameList_000E(frames, Array.Empty<Extension_0003>());

        var geoList = CreateStub<GeometryList_001A>();
        geoList.geometryList = geometries;

        var clump = CreateStub<Clump_0010>();
        clump.frameList = frameList;
        clump.geometryList = geoList;
        clump.atomicList = atomics;
        return clump;
    }

    private static SharpRenderer CreateHeadlessRenderer()
    {
        var renderer = new SharpRenderer(new AssetRenderer());
        renderer.Camera = new SharpCamera { FarPlane = 1000f };
        renderer.Camera.SetPosition(new Vector3(0f, 0f, 50f));
        renderer.frustum = new BoundingFrustum(Matrix.OrthoLH(1000f, 1000f, -1000f, 1000f));

        renderer.cubeVertices =
        [
            new(-0.5f, -0.5f, -0.5f), new( 0.5f, -0.5f, -0.5f),
            new( 0.5f,  0.5f, -0.5f), new(-0.5f,  0.5f, -0.5f),
            new(-0.5f, -0.5f,  0.5f), new( 0.5f, -0.5f,  0.5f),
            new( 0.5f,  0.5f,  0.5f), new(-0.5f,  0.5f,  0.5f),
        ];
        renderer.cubeTriangles =
        [
            new(0, 0, 1, 2), new(0, 0, 2, 3),
            new(0, 4, 6, 5), new(0, 4, 7, 6),
            new(0, 0, 4, 5), new(0, 0, 5, 1),
            new(0, 3, 2, 6), new(0, 3, 6, 7),
            new(0, 0, 3, 7), new(0, 0, 7, 4),
            new(0, 1, 5, 6), new(0, 1, 6, 2),
        ];

        renderer.pyramidVertices =
        [
            new(-0.5f, -0.5f, -0.5f),
            new( 0.5f, -0.5f, -0.5f),
            new( 0.5f,  0.5f, -0.5f),
            new(-0.5f,  0.5f, -0.5f),
            new( 0.0f,  0.0f,  0.5f),
        ];
        renderer.pyramidTriangles =
        [
            new(0, 0, 1, 2), new(0, 0, 2, 3),
            new(0, 0, 1, 4), new(0, 1, 2, 4),
            new(0, 2, 3, 4), new(0, 3, 0, 4),
        ];

        return renderer;
    }

    private static RenderWareModelFile CreateHighIndexQuadModel(float zPlane)
    {
        var model = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        var vertices = new List<Vector3>(PastUInt16VertexCount + 4);
        for (int i = 0; i < PastUInt16VertexCount; i++)
            vertices.Add(new Vector3(-500f, -500f, -500f));

        int baseIdx = vertices.Count;
        vertices.Add(new Vector3(-2f, -2f, zPlane));
        vertices.Add(new Vector3( 2f, -2f, zPlane));
        vertices.Add(new Vector3( 2f,  2f, zPlane));
        vertices.Add(new Vector3(-2f,  2f, zPlane));

        model.vertexListG = vertices;
        model.triangleList =
        [
            new PickingTriangle(0, baseIdx, baseIdx + 1, baseIdx + 2),
            new PickingTriangle(0, baseIdx, baseIdx + 2, baseIdx + 3),
        ];
        model.atomicBounds =
        [
            RenderWareModelFile.ComputeAtomicBounds(vertices, baseIdx, 4, 0, 2),
        ];
        return model;
    }

    [Fact]
    public void PickingTriangle_TryToRenderWareTriangle_ValidatesUInt16Bounds()
    {
        var valid = new PickingTriangle(5, 0, 100, ushort.MaxValue);
        Assert.True(valid.TryToRenderWareTriangle(out Triangle rwTri));
        Assert.Equal(new Triangle(5, 0, 100, ushort.MaxValue), rwTri);

        Assert.False(new PickingTriangle(0, 0, 1, ushort.MaxValue + 1).TryToRenderWareTriangle(out _));
        Assert.False(new PickingTriangle(0, -1, 1, 2).TryToRenderWareTriangle(out _));
        Assert.False(new PickingTriangle(ushort.MaxValue + 1, 0, 1, 2).TryToRenderWareTriangle(out _));
        Assert.False(new PickingTriangle(-1, 0, 1, 2).TryToRenderWareTriangle(out _));
    }

    [Fact]
    public void WorldSectorAssembly_Past65535Vertices_Produces32BitIndicesWithoutWrappingAndRaycastsAccurately()
    {
        // Sector 0: 65,536 vertices with a triangle at x = -100, z = -10
        var sector0Verts = new Vertex3[PastUInt16VertexCount];
        sector0Verts[0] = new Vertex3(-102f, -2f, -10f);
        sector0Verts[1] = new Vertex3( -98f, -2f, -10f);
        sector0Verts[2] = new Vertex3(-100f,  2f, -10f);
        for (int i = 3; i < sector0Verts.Length; i++)
            sector0Verts[i] = new Vertex3(-100f, 0f, -10f);

        AtomicSector_0009 sector0 = CreateWorldSector(sector0Verts, [new Triangle(0, 0, 1, 2)]);

        // Sector 1: 3 vertices at cumulative indices 65536..65538, located at x = +50, z = -10
        var sector1Verts = new[]
        {
            new Vertex3(48f, -2f, -10f),
            new Vertex3(52f, -2f, -10f),
            new Vertex3(50f,  2f, -10f),
        };
        AtomicSector_0009 sector1 = CreateWorldSector(sector1Verts, [new Triangle(0, 0, 1, 2)]);

        var matList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        matList.materialList = [CreateDefaultMaterial()];

        var plane = (PlaneSector_000A)RuntimeHelpers.GetUninitializedObject(typeof(PlaneSector_000A));
        plane.leftSection = sector0;
        plane.rightSection = sector1;

        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001
            {
                numVertices = (uint)(sector0Verts.Length + sector1Verts.Length),
                numTriangles = 2,
                worldFlags = WorldFlags.HasVertexColors,
            },
            materialList = matList,
            firstWorldChunk = plane,
        };

        using var model = new RenderWareModelFile(device: null, [world]);

        Assert.Equal(PastUInt16VertexCount + 3, model.vertexListG.Count);
        Assert.Equal(2, model.triangleList.Count);
        Assert.Equal(new PickingTriangle(0, 0, 1, 2), model.triangleList[0]);
        Assert.Equal(new PickingTriangle(0, PastUInt16VertexCount, PastUInt16VertexCount + 1, PastUInt16VertexCount + 2), model.triangleList[1]);

        BoundingBox wholeBounds = model.ComputeBoundingBox();

        // Ray at Sector 1 (x = 50) hits at distance 10 (would have missed or hit wrapped Sector 0 under 16-bit)
        var raySector1 = new Ray(new Vector3(50f, 0f, 0f), new Vector3(0f, 0f, -1f));
        float? hitSector1 = AssetJSP.RaycastAtomics(raySector1, ref wholeBounds, model.vertexListG, model.triangleList, model.atomicBounds);
        Assert.NotNull(hitSector1);
        Assert.Equal(10f, hitSector1.Value, precision: 4);

        // Ray at Sector 0 (x = -100) hits at distance 10
        var raySector0 = new Ray(new Vector3(-100f, 0f, 0f), new Vector3(0f, 0f, -1f));
        float? hitSector0 = AssetJSP.RaycastAtomics(raySector0, ref wholeBounds, model.vertexListG, model.triangleList, model.atomicBounds);
        Assert.NotNull(hitSector0);
        Assert.Equal(10f, hitSector0.Value, precision: 4);
    }

    [Fact]
    public void ClumpNonBinMeshAndBinMesh_Past65535Vertices_RetainAllPickingTriangles()
    {
        // Geometry 0: 65,536 vertices
        var fillerVerts = new Vertex3[PastUInt16VertexCount];
        fillerVerts[0] = new Vertex3(-50f, -1f, 0f);
        fillerVerts[1] = new Vertex3(-48f, -1f, 0f);
        fillerVerts[2] = new Vertex3(-49f,  1f, 0f);
        for (int i = 3; i < fillerVerts.Length; i++)
            fillerVerts[i] = new Vertex3(-50f, 0f, 0f);

        Geometry_000F geo0 = CreateClumpGeometry(fillerVerts, triangles: [new Triangle(0, 0, 1, 2)]);

        // Geometry 1: non-BinMesh triangle at x = +10, z = -5 (indices 65536..65538)
        Geometry_000F geo1NonBinMesh = CreateClumpGeometry(
            [
                new Vertex3( 8f, -2f, -5f),
                new Vertex3(12f, -2f, -5f),
                new Vertex3(10f,  2f, -5f),
            ],
            triangles: [new Triangle(0, 0, 1, 2)]);

        // Geometry 2: BinMesh TriangleStrip quad at x = +30, z = -8 (indices 65539..65542)
        Geometry_000F geo2BinMeshStrip = CreateClumpGeometry(
            [
                new Vertex3(28f, -2f, -8f),
                new Vertex3(32f, -2f, -8f),
                new Vertex3(28f,  2f, -8f),
                new Vertex3(32f,  2f, -8f),
            ],
            binMeshes: [new BinMesh { materialIndex = 0, indexCount = 4, vertexIndices = [0, 1, 2, 3] }],
            isTriStrip: true);

        // Geometry 3: BinMesh TriangleList triangle at x = +50, z = -12 (indices 65543..65545)
        Geometry_000F geo3BinMeshList = CreateClumpGeometry(
            [
                new Vertex3(48f, -2f, -12f),
                new Vertex3(52f, -2f, -12f),
                new Vertex3(50f,  2f, -12f),
            ],
            binMeshes: [new BinMesh { materialIndex = 0, indexCount = 3, vertexIndices = [0, 1, 2] }],
            isTriStrip: false);

        Clump_0010 clump = CreateClump(geo0, geo1NonBinMesh, geo2BinMeshStrip, geo3BinMeshList);
        using var model = new RenderWareModelFile(device: null, [clump]);

        Assert.Equal(PastUInt16VertexCount + 10, model.vertexListG.Count);
        Assert.Equal(5, model.triangleList.Count);
        Assert.Equal(new PickingTriangle(0, PastUInt16VertexCount, PastUInt16VertexCount + 1, PastUInt16VertexCount + 2), model.triangleList[1]);
        Assert.Equal(new PickingTriangle(0, PastUInt16VertexCount + 3, PastUInt16VertexCount + 4, PastUInt16VertexCount + 5), model.triangleList[2]);
        Assert.Equal(new PickingTriangle(0, PastUInt16VertexCount + 5, PastUInt16VertexCount + 4, PastUInt16VertexCount + 6), model.triangleList[3]);
        Assert.Equal(new PickingTriangle(0, PastUInt16VertexCount + 7, PastUInt16VertexCount + 8, PastUInt16VertexCount + 9), model.triangleList[4]);

        float? hitGeo1 = PickingMath.RaycastTransformedAtomics(
            new Ray(new Vector3(10f, 0f, 0f), new Vector3(0f, 0f, -1f)),
            Matrix.Identity, model.vertexListG, model.triangleList, model.atomicBounds);
        Assert.NotNull(hitGeo1);
        Assert.Equal(5f, hitGeo1.Value, precision: 4);

        float? hitGeo2 = PickingMath.RaycastTransformedAtomics(
            new Ray(new Vector3(31f, 1f, 0f), new Vector3(0f, 0f, -1f)),
            Matrix.Identity, model.vertexListG, model.triangleList, model.atomicBounds);
        Assert.NotNull(hitGeo2);
        Assert.Equal(8f, hitGeo2.Value, precision: 4);

        float? hitGeo3 = PickingMath.RaycastTransformedAtomics(
            new Ray(new Vector3(50f, 0f, 0f), new Vector3(0f, 0f, -1f)),
            Matrix.Identity, model.vertexListG, model.triangleList, model.atomicBounds);
        Assert.NotNull(hitGeo3);
        Assert.Equal(12f, hitGeo3.Value, precision: 4);
    }

    [Fact]
    public void PS2NativeData_Past65535Vertices_RetainsPickingTrianglesAndRaycasts()
    {
        var vertexListG = new List<Vector3>(PastUInt16VertexCount + 4);
        for (int i = 0; i < PastUInt16VertexCount; i++)
            vertexListG.Add(new Vector3(-100f, -100f, -100f));

        var triangleList = new List<PickingTriangle>();
        int offset = PastUInt16VertexCount;

        var nativePs2 = (NativeDataPS2)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPS2));
        nativePs2.Batches =
        [
            new Batch
            {
                Clusters =
                [
                    new Cluster
                    {
                        VIFCode4 = new VIFCode { VIFInstruct = VIFInstruction.UNPACK, UnpackDataType = DataType.V4_32 }
                    }.CreateDataCluster(new List<Vertex4>
                    {
                        new(-2f, -2f, -6f, 0),
                        new( 2f, -2f, -6f, 0),
                        new(-2f,  2f, -6f, 0),
                        new( 2f,  2f, -6f, 0),
                    }),
                ]
            }
        ];

        int vStart = vertexListG.Count;
        int tStart = triangleList.Count;
        RenderWareNativeDataDecoder.DecodePS2NativeGeometry(nativePs2, Matrix.Identity, vertexListG, triangleList, ref offset);
        var bounds = new List<RenderWareModelFile.AtomicBounds>
        {
            RenderWareModelFile.ComputeAtomicBounds(vertexListG, vStart, vertexListG.Count - vStart, tStart, triangleList.Count - tStart),
        };

        Assert.Equal(PastUInt16VertexCount + 4, offset);
        Assert.Equal(2, triangleList.Count);
        Assert.Equal(new PickingTriangle(0, PastUInt16VertexCount, PastUInt16VertexCount + 1, PastUInt16VertexCount + 2), triangleList[0]);
        Assert.Equal(new PickingTriangle(0, PastUInt16VertexCount + 2, PastUInt16VertexCount + 1, PastUInt16VertexCount + 3), triangleList[1]);

        float? hit = PickingMath.RaycastTransformedAtomics(
            new Ray(new Vector3(1f, 1f, 0f), new Vector3(0f, 0f, -1f)),
            Matrix.Identity, vertexListG, triangleList, bounds);
        Assert.NotNull(hit);
        Assert.Equal(6f, hit.Value, precision: 4);
    }

    [Fact]
    public void GameCubeNativeData_Past65535Vertices_RetainsPickingTrianglesAndRaycasts()
    {
        // Start with a 65,536-vertex non-native geometry so cumulative offset is 65,536
        var fillerVerts = new Vertex3[PastUInt16VertexCount];
        for (int i = 0; i < fillerVerts.Length; i++)
            fillerVerts[i] = new Vertex3(-200f, -200f, -200f);

        Clump_0010 clump = CreateClump(CreateClumpGeometry(fillerVerts, triangles: Array.Empty<Triangle>()));
        using var model = new RenderWareModelFile(device: null, [clump]);
        Assert.Equal(PastUInt16VertexCount, model.vertexListG.Count);

        var posAttr = CreateStub<VertexAttribute<Vertex3>>();
        posAttr.attr = rwGCNVertexAttribute.rwGCNVA_POS;
        posAttr.entries =
        [
            new Vertex3(-2f, -2f, -9f),
            new Vertex3( 2f, -2f, -9f),
            new Vertex3(-2f,  2f, -9f),
            new Vertex3( 2f,  2f, -9f),
        ];

        var strip = new TriangleStrip
        {
            indices =
            [
                [0], [1], [2], [3],
            ],
        };

        var nativeGc = new NativeDataGC
        {
            attr = [posAttr],
            displayList =
            [
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips = [strip],
                },
            ],
        };

        var geo = CreateStub<Geometry_000F>();
        geo.geometryStruct = new GeometryStruct_0001 { geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS };

        model.AddGameCubeNativeData(
            device: null,
            extension: new Extension_0003(Array.Empty<RWSection>()),
            MaterialStream: [CreateDefaultMaterial()],
            transformMatrix: Matrix.Identity,
            n: nativeGc,
            geo: geo);

        Assert.Equal(PastUInt16VertexCount + 4, model.vertexListG.Count);
        Assert.Equal(2, model.triangleList.Count);
        Assert.Equal(new PickingTriangle(0, PastUInt16VertexCount, PastUInt16VertexCount + 1, PastUInt16VertexCount + 2), model.triangleList[0]);
        Assert.Equal(new PickingTriangle(0, PastUInt16VertexCount + 2, PastUInt16VertexCount + 1, PastUInt16VertexCount + 3), model.triangleList[1]);

        float? hit = PickingMath.RaycastTransformedAtomics(
            new Ray(new Vector3(1f, 1f, 0f), new Vector3(0f, 0f, -1f)),
            Matrix.Identity, model.vertexListG, model.triangleList, model.atomicBounds);
        Assert.NotNull(hit);
        Assert.Equal(9f, hit.Value, precision: 4);
    }

    [Fact]
    public void RaycastHelpers_HitPast65535AndIgnoreNegativeAndOverflowingIndicesSafely()
    {
        var vertices = new List<Vector3>(PastUInt16VertexCount + 3);
        for (int i = 0; i < PastUInt16VertexCount; i++)
            vertices.Add(new Vector3(-999f, -999f, -999f));

        int v0 = vertices.Count;
        vertices.Add(new Vector3(-2f, -2f, -7f));
        vertices.Add(new Vector3( 2f, -2f, -7f));
        vertices.Add(new Vector3( 0f,  2f, -7f));

        var triangles = new List<PickingTriangle>
        {
            new(0, -1, 0, 1),
            new(0, 0, -5, 1),
            new(0, 0, 1, vertices.Count),
            new(0, int.MaxValue, 0, 1),
            new(0, v0, v0 + 1, v0 + 2),
        };

        var box = new BoundingBox(new Vector3(-2f, -2f, -7f), new Vector3(2f, 2f, -7f));
        var ray = new Ray(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, -1f));

        var overflowingBounds = new List<RenderWareModelFile.AtomicBounds>
        {
            new(box, int.MaxValue - 1, 100, true), // TriangleStart + TriangleCount overflows int
            new(box, -3, 10, true),                // Negative TriangleStart clamped safely
        };

        float? jspHit = AssetJSP.RaycastAtomics(ray, ref box, vertices, triangles, overflowingBounds);
        Assert.NotNull(jspHit);
        Assert.Equal(7f, jspHit.Value, precision: 4);

        float? jspFlatHit = AssetJSP.RaycastAtomics(ray, ref box, vertices, triangles, atomicBounds: null);
        Assert.NotNull(jspFlatHit);
        Assert.Equal(7f, jspFlatHit.Value, precision: 4);

        float? pickingHit = PickingMath.RaycastTransformedAtomics(ray, Matrix.Identity, vertices, triangles, overflowingBounds);
        Assert.NotNull(pickingHit);
        Assert.Equal(7f, pickingHit.Value, precision: 4);

        float? triHit = RenderGeometryMath.TriangleIntersection(ray, triangles, vertices, Matrix.Identity);
        Assert.NotNull(triHit);
        Assert.Equal(7f, triHit.Value, precision: 4);
    }

    [Fact]
    public void DynaAndEvilHopTeleportAdapters_PickBoth32BitModelsAndFallbackWidgets()
    {
        var renderer = CreateHeadlessRenderer();
        uint teleportModelId = new AssetID("teleportation_box_bind");
        uint ringModelId = 0x77770001u;
        renderer.SceneState.RingModelAssetId = ringModelId;

        var teleport = new DynaGObjectTeleport("TELEPORT_TEST", 0u);
        var teleportAdapter = new DynaTeleportRenderAdapter(teleport);

        var evilTeleport = new TeleportDynamicAsset { LaunchAngle = 0u };
        var evilHost = CreateStub<AssetHost>();
        var evilTeleportAdapter = new EvilHopTeleportDynaRenderAdapter(evilHost, evilTeleport);

        var ring = new DynaGObjectRing("RING_TEST", Vector3.Zero);
        var ringAdapter = new DynaRingRenderAdapter(ring);

        var ray = new Ray(new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, -1f));

        // 1. Without registered models -> fallback pyramid/cube widgets are picked
        teleportAdapter.CalculateTransformation(renderer);
        evilTeleportAdapter.CalculateTransformation(renderer);
        ringAdapter.CalculateTransformation(renderer);

        float? teleportFallbackHit = teleportAdapter.GetIntersectionPosition(renderer, ray);
        float? evilFallbackHit = evilTeleportAdapter.GetIntersectionPosition(renderer, ray);
        float? ringFallbackHit = ringAdapter.GetIntersectionPosition(renderer, ray);

        Assert.NotNull(teleportFallbackHit);
        Assert.NotNull(evilFallbackHit);
        Assert.NotNull(ringFallbackHit);
        Assert.Equal(9.75f, teleportFallbackHit.Value, precision: 3);
        Assert.Equal(9.75f, evilFallbackHit.Value, precision: 3);
        Assert.Equal(9.75f, ringFallbackHit.Value, precision: 3);

        // 2. With registered 32-bit models (>65,535 vertices) at z = +2 -> ray hits at distance 8
        RenderWareModelFile highIndexModel = CreateHighIndexQuadModel(zPlane: 2f);
        renderer.Assets.AddModelAdapter(new StubModelAdapter(teleportModelId, highIndexModel));
        renderer.Assets.AddModelAdapter(new StubModelAdapter(ringModelId, highIndexModel));

        teleportAdapter.CalculateTransformation(renderer);
        evilTeleportAdapter.CalculateTransformation(renderer);
        ringAdapter.CalculateTransformation(renderer);

        float? teleportModelHit = teleportAdapter.GetIntersectionPosition(renderer, ray);
        float? evilModelHit = evilTeleportAdapter.GetIntersectionPosition(renderer, ray);
        float? ringModelHit = ringAdapter.GetIntersectionPosition(renderer, ray);

        Assert.NotNull(teleportModelHit);
        Assert.NotNull(evilModelHit);
        Assert.NotNull(ringModelHit);
        Assert.Equal(8f, teleportModelHit.Value, precision: 3);
        Assert.Equal(8f, evilModelHit.Value, precision: 3);
        Assert.Equal(8f, ringModelHit.Value, precision: 3);
    }
}
