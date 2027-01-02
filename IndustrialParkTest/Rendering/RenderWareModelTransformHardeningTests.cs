using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using CollTreeVersion = IndustrialPark.Models.CollisionTree.CollTreeVersion;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest.Rendering;

[Collection("Asset reference display")]
public class RenderWareModelTransformHardeningTests
{
    private static readonly RWVersion TestVersion = new RWVersion(3, 5, 0, 0);

    private sealed class StubRenderWareModel : AssetRenderWareModel
    {
        private readonly RWSection[] _overrideSections;

        public StubRenderWareModel(byte[] data, RWSection[] overrideSections = null)
            : base("TEST_MODEL", AssetType.Model, data)
        {
            _overrideSections = overrideSections;
        }

        protected override RWSection[] ReadModelSections(bool treatStuffAsByteArray)
        {
            return _overrideSections ?? base.ReadModelSections(treatStuffAsByteArray);
        }
    }

    private static Material_0007 CreateMaterial(byte r = 255, byte g = 255, byte b = 255, byte a = 255, Extension_0003 extension = null)
    {
        return new Material_0007(
            new MaterialStruct_0001
            {
                color = new RenderWareFile.Color(r, g, b, a),
                ambient = 1f,
                specular = 1f,
                diffuse = 1f
            },
            texture: null,
            materialExtension: extension ?? new Extension_0003(Array.Empty<RWSection>()));
    }

    private static MaterialList_0008 CreateMaterialList(params Material_0007[] materials)
    {
        return new MaterialList_0008(materials);
    }

    private static FrameList_000E CreateSingleFrameList()
    {
        return new FrameList_000E([new Frame()], [new Extension_0003()]);
    }

    private static Clump_0010 CreateClump(Geometry_000F geometry, AtomicFlags flags = AtomicFlags.Render)
    {
        var atomic = new Atomic_0014
        {
            atomicStruct = new AtomicStruct_0001(0, 0, flags),
            atomicExtension = new Extension_0003()
        };

        return new Clump_0010(
            CreateSingleFrameList(),
            new GeometryList_001A([geometry]),
            [atomic],
            new Extension_0003());
    }

    private static byte[] ExportSections(params RWSection[] sections) =>
        RenderWareModelSectionUtility.ExportSections(sections, TestVersion, treatStuffAsByteArray: false);

    private static World_000B CreateWorldWithAtomicSector(AtomicSector_0009 sector)
    {
        return new World_000B
        {
            worldStruct = new WorldStruct_0001
            {
                rootIsWorldSector = 1,
                inverseOrigin = new Vertex3(0f, 0f, 0f),
                numTriangles = (uint)(sector.atomicSectorStruct?.numTriangles ?? 0),
                numVertices = (uint)(sector.atomicSectorStruct?.numVertices ?? 0),
                numPlaneSectors = 0,
                numAtomicSectors = 1,
                colSectorSize = 0,
                worldFlags = WorldFlags.HasVertexPositions,
                boxMaximum = sector.atomicSectorStruct?.boxMaximum ?? new Vertex3(1f, 1f, 1f),
                boxMinimum = sector.atomicSectorStruct?.boxMinimum ?? new Vertex3(-1f, -1f, -1f)
            },
            materialList = CreateMaterialList(CreateMaterial()),
            firstWorldChunk = sector,
            worldExtension = new Extension_0003(Array.Empty<RWSection>())
        };
    }

    private static Func<float, float, float, Vertex3> ScaleTransform(Vector3 factor)
    {
        var matrix = Matrix.Scaling(factor);
        return (x, y, z) =>
        {
            var v = Vector3.Transform(new Vector3(x, y, z), matrix);
            return new Vertex3(v.X, v.Y, v.Z);
        };
    }

    private static void AssertFinite(Vertex3 v)
    {
        Assert.False(float.IsNaN(v.X) || float.IsInfinity(v.X), $"Expected finite X, got {v.X}");
        Assert.False(float.IsNaN(v.Y) || float.IsInfinity(v.Y), $"Expected finite Y, got {v.Y}");
        Assert.False(float.IsNaN(v.Z) || float.IsInfinity(v.Z), $"Expected finite Z, got {v.Z}");
    }

    [Fact]
    public void ApplyScaleAndRotationData_EmptyAtomicSector_PreservesExistingFiniteBounds()
    {
        var ct = TestContext.Current.CancellationToken;
        var expectedMin = new Vertex3(-10f, -20f, -30f);
        var expectedMax = new Vertex3(15f, 25f, 35f);

        var emptySector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                numTriangles = 0,
                numVertices = 0,
                boxMinimum = expectedMin,
                boxMaximum = expectedMax,
                vertexArray = Array.Empty<Vertex3>(),
                colorArray = Array.Empty<RenderWareFile.Color>(),
                uvArray = Array.Empty<Vertex2>(),
                triangleArray = Array.Empty<Triangle>()
            },
            atomicSectorExtension = new Extension_0003(Array.Empty<RWSection>())
        };

        byte[] worldBytes = ExportSections(CreateWorldWithAtomicSector(emptySector));

        var (scaledBytes, _) = AssetRenderWareModel.ApplyScaleData(worldBytes, new Vector3(2f, 3f, 4f), ct);
        var scaledWorld = Assert.IsType<World_000B>(AssetRenderWareModel.ReadValidatedRenderWareSections(scaledBytes, ct).Sections[0]);
        var scaledSector = Assert.IsType<AtomicSector_0009>(scaledWorld.firstWorldChunk);
        AssertFinite(scaledSector.atomicSectorStruct.boxMinimum);
        AssertFinite(scaledSector.atomicSectorStruct.boxMaximum);
        Assert.Equal(expectedMin, scaledSector.atomicSectorStruct.boxMinimum);
        Assert.Equal(expectedMax, scaledSector.atomicSectorStruct.boxMaximum);

        var (rotatedBytes, _) = AssetRenderWareModel.ApplyRotationData(worldBytes, MathF.PI / 2f, 0.25f, 0.5f, ct);
        var rotatedWorld = Assert.IsType<World_000B>(AssetRenderWareModel.ReadValidatedRenderWareSections(rotatedBytes, ct).Sections[0]);
        var rotatedSector = Assert.IsType<AtomicSector_0009>(rotatedWorld.firstWorldChunk);
        AssertFinite(rotatedSector.atomicSectorStruct.boxMinimum);
        AssertFinite(rotatedSector.atomicSectorStruct.boxMaximum);
        Assert.Equal(expectedMin, rotatedSector.atomicSectorStruct.boxMinimum);
        Assert.Equal(expectedMax, rotatedSector.atomicSectorStruct.boxMaximum);
    }

    [Fact]
    public void ApplyTransformation_Ps2NativeAndMalformedAtomicSectors_PreserveBoundsWithoutCrashing()
    {
        var expectedMin = new Vertex3(-5f, -6f, -7f);
        var expectedMax = new Vertex3(8f, 9f, 10f);

        // PS2 native atomic sector (isNativeData = true, vertexArray = null, PS2 NativeDataPLG)
        var ps2Struct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        ps2Struct.nativeDataType = NativeDataType.PS2;
        ps2Struct.nativeDataPs2 = (NativeDataPS2)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPS2));

        var ps2Plg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        ps2Plg.nativeDataStruct = ps2Struct;

        var ps2SectorStruct = new AtomicSectorStruct_0001
        {
            numTriangles = 2,
            numVertices = 4,
            boxMinimum = expectedMin,
            boxMaximum = expectedMax,
            vertexArray = null
        };
        typeof(AtomicSectorStruct_0001).GetProperty(nameof(AtomicSectorStruct_0001.isNativeData))!
            .SetValue(ps2SectorStruct, true);

        var ps2Sector = new AtomicSector_0009
        {
            atomicSectorStruct = ps2SectorStruct,
            atomicSectorExtension = new Extension_0003([ps2Plg])
        };

        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(2f, 2f, 2f)), ps2Sector);
        Assert.Equal(expectedMin, ps2Sector.atomicSectorStruct.boxMinimum);
        Assert.Equal(expectedMax, ps2Sector.atomicSectorStruct.boxMaximum);

        // Native atomic sector with null extensionSectionList
        var nullExtSectorStruct = new AtomicSectorStruct_0001
        {
            boxMinimum = expectedMin,
            boxMaximum = expectedMax
        };
        typeof(AtomicSectorStruct_0001).GetProperty(nameof(AtomicSectorStruct_0001.isNativeData))!
            .SetValue(nullExtSectorStruct, true);
        var nullExtSector = new AtomicSector_0009
        {
            atomicSectorStruct = nullExtSectorStruct,
            atomicSectorExtension = new Extension_0003((RWSection[])null)
        };

        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(2f, 2f, 2f)), nullExtSector);
        Assert.Equal(expectedMin, nullExtSector.atomicSectorStruct.boxMinimum);
        Assert.Equal(expectedMax, nullExtSector.atomicSectorStruct.boxMaximum);

        // Non-native atomic sector with null vertexArray and null atomicSectorStruct
        var nullVertsSector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                boxMinimum = expectedMin,
                boxMaximum = expectedMax,
                vertexArray = null
            }
        };
        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(2f, 2f, 2f)), nullVertsSector);
        Assert.Equal(expectedMin, nullVertsSector.atomicSectorStruct.boxMinimum);
        Assert.Equal(expectedMax, nullVertsSector.atomicSectorStruct.boxMaximum);

        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(2f, 2f, 2f)), new AtomicSector_0009());
        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(2f, 2f, 2f)), (AtomicSector_0009)null);
    }

    [Fact]
    public void ApplyScaleData_NonEmptyStandardAndGameCubeAtomicSectors_UpdatesVerticesAndBounds()
    {
        var ct = TestContext.Current.CancellationToken;
        var standardSector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                numTriangles = 1,
                numVertices = 3,
                boxMinimum = new Vertex3(0f, 0f, 0f),
                boxMaximum = new Vertex3(1f, 1f, 1f),
                vertexArray = [new Vertex3(1f, 0f, 0f), new Vertex3(0f, 2f, 0f), new Vertex3(0f, 0f, 3f)],
                colorArray = [new RenderWareFile.Color(255, 255, 255, 255), new RenderWareFile.Color(255, 255, 255, 255), new RenderWareFile.Color(255, 255, 255, 255)],
                uvArray = [new Vertex2(0f, 0f), new Vertex2(1f, 0f), new Vertex2(0f, 1f)],
                triangleArray = [new Triangle { materialIndex = 0, vertex1 = 0, vertex2 = 1, vertex3 = 2 }]
            },
            atomicSectorExtension = new Extension_0003(Array.Empty<RWSection>())
        };

        byte[] worldBytes = ExportSections(CreateWorldWithAtomicSector(standardSector));
        var (scaledBytes, _) = AssetRenderWareModel.ApplyScaleData(worldBytes, new Vector3(2f, 3f, 4f), ct);
        var scaledWorld = Assert.IsType<World_000B>(AssetRenderWareModel.ReadValidatedRenderWareSections(scaledBytes, ct).Sections[0]);
        var scaledSector = Assert.IsType<AtomicSector_0009>(scaledWorld.firstWorldChunk);

        Assert.Equal(new Vertex3(0f, 0f, 0f), scaledSector.atomicSectorStruct.boxMinimum);
        Assert.Equal(new Vertex3(2f, 6f, 12f), scaledSector.atomicSectorStruct.boxMaximum);

        // GameCube native atomic sector with valid POS vertices
        var gcPosAttr = new VertexAttribute<Vertex3>(
            [new Vertex3(1f, -1f, 0f), new Vertex3(2f, 3f, 4f)],
            rwGCNVertexAttribute.rwGCNVA_POS);
        var gcNativeStruct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        gcNativeStruct.nativeDataType = NativeDataType.GameCube;
        gcNativeStruct.nativeData = new NativeDataGC { attr = [gcPosAttr] };

        var gcPlg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        gcPlg.nativeDataStruct = gcNativeStruct;

        var gcSectorStruct = new AtomicSectorStruct_0001();
        typeof(AtomicSectorStruct_0001).GetProperty(nameof(AtomicSectorStruct_0001.isNativeData))!
            .SetValue(gcSectorStruct, true);
        var gcSector = new AtomicSector_0009
        {
            atomicSectorStruct = gcSectorStruct,
            atomicSectorExtension = new Extension_0003([gcPlg])
        };

        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(2f, 2f, 2f)), gcSector);
        Assert.Equal(new Vertex3(2f, -2f, 0f), gcSector.atomicSectorStruct.boxMinimum);
        Assert.Equal(new Vertex3(4f, 6f, 8f), gcSector.atomicSectorStruct.boxMaximum);
    }

    [Fact]
    public void ApplyScaleAndRotationData_EmptyMorphTargetVertices_NeverWritesNaNOrInfinity()
    {
        var ct = TestContext.Current.CancellationToken;
        var emptyGeoStruct = new GeometryStruct_0001
        {
            geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
            numTriangles = 0,
            numVertices = 0,
            numMorphTargets = 1,
            triangles = Array.Empty<Triangle>(),
            morphTargets =
            [
                new MorphTarget
                {
                    sphereCenter = new Vertex3(1f, 2f, 3f),
                    radius = 5f,
                    hasVertices = 1,
                    hasNormals = 0,
                    vertices = Array.Empty<Vertex3>()
                }
            ]
        };

        var geometry = new Geometry_000F(
            CreateMaterialList(CreateMaterial()),
            emptyGeoStruct,
            new Extension_0003(Array.Empty<RWSection>()));

        byte[] clumpBytes = ExportSections(CreateClump(geometry));

        var (scaledBytes, _) = AssetRenderWareModel.ApplyScaleData(clumpBytes, new Vector3(2f, 2f, 2f), ct);
        var scaledClump = Assert.IsType<Clump_0010>(AssetRenderWareModel.ReadValidatedRenderWareSections(scaledBytes, ct).Sections[0]);
        var scaledMorph = scaledClump.geometryList.geometryList[0].geometryStruct.morphTargets[0];
        AssertFinite(scaledMorph.sphereCenter);
        Assert.False(float.IsNaN(scaledMorph.radius) || float.IsInfinity(scaledMorph.radius));
        Assert.Equal(new Vertex3(0f, 0f, 0f), scaledMorph.sphereCenter);
        Assert.Equal(0f, scaledMorph.radius);

        var (rotatedBytes, _) = AssetRenderWareModel.ApplyRotationData(clumpBytes, 0.5f, 0.25f, 0.1f, ct);
        var rotatedClump = Assert.IsType<Clump_0010>(AssetRenderWareModel.ReadValidatedRenderWareSections(rotatedBytes, ct).Sections[0]);
        var rotatedMorph = rotatedClump.geometryList.geometryList[0].geometryStruct.morphTargets[0];
        AssertFinite(rotatedMorph.sphereCenter);
        Assert.False(float.IsNaN(rotatedMorph.radius) || float.IsInfinity(rotatedMorph.radius));

        // Direct in-memory guard checks: null morphTargets and null vertices
        var allVerts = new List<Vector3>();
        var nullMorphTargets = new GeometryStruct_0001 { morphTargets = null };
        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(2f)), nullMorphTargets, ref allVerts);
        Assert.Empty(allVerts);

        var nullVerticesMorph = new GeometryStruct_0001
        {
            morphTargets = [new MorphTarget { hasVertices = 1, vertices = null }]
        };
        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(2f)), nullVerticesMorph, ref allVerts);
        AssertFinite(nullVerticesMorph.morphTargets[0].sphereCenter);
        Assert.Equal(0f, nullVerticesMorph.morphTargets[0].radius);
    }

    [Fact]
    public void ApplyTransformation_NativePs2AndMalformedNativeGeometry_PreservesSphereBoundsWithoutCrashing()
    {
        var ps2Struct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        ps2Struct.nativeDataType = NativeDataType.PS2;
        ps2Struct.nativeDataPs2 = (NativeDataPS2)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPS2));

        var ps2Plg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        ps2Plg.nativeDataStruct = ps2Struct;

        var ps2GeoStruct = new GeometryStruct_0001
        {
            geometryFlags = GeometryFlags.rpGEOMETRYNATIVE,
            sphereCenterX = 3f,
            sphereCenterY = 4f,
            sphereCenterZ = 5f,
            sphereRadius = 12.5f
        };
        var ps2Geo = new Geometry_000F(
            CreateMaterialList(CreateMaterial()),
            ps2GeoStruct,
            new Extension_0003([ps2Plg]));

        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(3f, 3f, 3f)), ps2Geo);
        Assert.Equal(3f, ps2Geo.geometryStruct.sphereCenterX);
        Assert.Equal(4f, ps2Geo.geometryStruct.sphereCenterY);
        Assert.Equal(5f, ps2Geo.geometryStruct.sphereCenterZ);
        Assert.Equal(12.5f, ps2Geo.geometryStruct.sphereRadius);

        // Malformed GC native data: null extension, null nativeDataStruct, null attr, wrong attr type, null entries
        var wrongTypePosAttr = new VertexAttribute<Vertex2>([new Vertex2(1f, 2f)], rwGCNVertexAttribute.rwGCNVA_POS);
        var nullEntriesPosAttr = new VertexAttribute<Vertex3>(0, rwGCNVertexAttribute.rwGCNVA_POS, 0xC, rwGCNAttrType.INDEX8)
        {
            entries = null
        };
        var malformedGcStruct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        malformedGcStruct.nativeDataType = NativeDataType.GameCube;
        malformedGcStruct.nativeData = new NativeDataGC { attr = [null, wrongTypePosAttr, nullEntriesPosAttr] };

        var malformedGcPlg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        malformedGcPlg.nativeDataStruct = malformedGcStruct;

        var nullStructPlg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        nullStructPlg.nativeDataStruct = null;

        var nullAttrGcStruct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        nullAttrGcStruct.nativeDataType = NativeDataType.GameCube;
        nullAttrGcStruct.nativeData = new NativeDataGC { attr = null };
        var nullAttrPlg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        nullAttrPlg.nativeDataStruct = nullAttrGcStruct;

        var malformedGeo = new Geometry_000F(
            CreateMaterialList(CreateMaterial()),
            new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYNATIVE,
                sphereCenterX = 1f,
                sphereCenterY = 2f,
                sphereCenterZ = 3f,
                sphereRadius = 7f
            },
            new Extension_0003([null, nullStructPlg, nullAttrPlg, malformedGcPlg]));

        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(2f)), malformedGeo);
        Assert.Equal(1f, malformedGeo.geometryStruct.sphereCenterX);
        Assert.Equal(2f, malformedGeo.geometryStruct.sphereCenterY);
        Assert.Equal(3f, malformedGeo.geometryStruct.sphereCenterZ);
        Assert.Equal(7f, malformedGeo.geometryStruct.sphereRadius);

        // Null geometryExtension / null extensionSectionList / null geometryStruct / null geo
        var nullExtGeo = new Geometry_000F(
            null,
            new GeometryStruct_0001 { geometryFlags = GeometryFlags.rpGEOMETRYNATIVE, sphereRadius = 4f },
            null);
        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(2f)), nullExtGeo);
        Assert.Equal(4f, nullExtGeo.geometryStruct.sphereRadius);

        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(2f)), new Geometry_000F(null, null, null));
        AssetRenderWareModel.ApplyTransformation(ScaleTransform(new Vector3(2f)), (Geometry_000F)null);
    }

    [Fact]
    public void GetClump_RejectsNullEmptyCorruptAndNonClumpPayloads_AndReturnsValidClump()
    {
        Assert.Throws<InvalidDataException>(() => new StubRenderWareModel(null).GetClump());
        Assert.Throws<InvalidDataException>(() => new StubRenderWareModel(Array.Empty<byte>()).GetClump());
        Assert.Throws<InvalidDataException>(() => new StubRenderWareModel([0x10, 0x00, 0xFF]).GetClump());

        // Valid RenderWare payload whose first section is World_000B instead of Clump_0010
        var emptySector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                vertexArray = Array.Empty<Vertex3>(),
                colorArray = Array.Empty<RenderWareFile.Color>(),
                uvArray = Array.Empty<Vertex2>(),
                triangleArray = Array.Empty<Triangle>()
            },
            atomicSectorExtension = new Extension_0003(Array.Empty<RWSection>())
        };
        byte[] worldBytes = ExportSections(CreateWorldWithAtomicSector(emptySector));
        Assert.Throws<InvalidDataException>(() => new StubRenderWareModel(worldBytes).GetClump());

        // Valid Clump_0010 succeeds
        var validGeo = new Geometry_000F(
            CreateMaterialList(CreateMaterial()),
            new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                numTriangles = 0,
                numVertices = 0,
                numMorphTargets = 0,
                triangles = Array.Empty<Triangle>(),
                morphTargets = Array.Empty<MorphTarget>()
            },
            new Extension_0003(Array.Empty<RWSection>()));
        byte[] clumpBytes = ExportSections(CreateClump(validGeo));

        Clump_0010 clump = new StubRenderWareModel(clumpBytes).GetClump();
        Assert.NotNull(clump);
        Assert.Single(clump.geometryList.geometryList);
    }

    [Fact]
    public void MaterialsAndApplyMaterials_PartialSectionTrees_DoNotThrowNullReferenceException()
    {
        var validMat = CreateMaterial(10, 20, 30, 255);
        var partialGeoList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        var nullMatList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        nullMatList.materialList = null;
        partialGeoList.geometryList =
        [
            null,
            new Geometry_000F(null, null, null),
            new Geometry_000F(nullMatList, null, null),
            new Geometry_000F(CreateMaterialList(validMat), null, null)
        ];
        var partialClump = new Clump_0010(
            null,
            partialGeoList,
            Array.Empty<Atomic_0014>(),
            null);
        var nullGeoListClump = new Clump_0010(null, null, Array.Empty<Atomic_0014>(), null);
        var nullMatWorld = new World_000B { materialList = null };

        var model = new StubRenderWareModel(Array.Empty<byte>(), [null, nullGeoListClump, partialClump, nullMatWorld]);
        Material_0007[] mats = model.Materials;
        Assert.Single(mats);
        Assert.Same(validMat, mats[0]);

        // ApplyMaterials with null extensionSectionList (adding MaterialEffectsPLG and removing without effects)
        var targetList = CreateMaterialList(CreateMaterial());
        var nullExtSections = new Extension_0003((RWSection[])null);
        var matWithFx = CreateMaterial(extension: new Extension_0003([new MaterialEffectsPLG_0120 { value = MaterialEffectType.BumpMap }]));

        int k = 0;
        AssetRenderWareModel.ApplyMaterials(targetList, nullExtSections, [matWithFx], ref k);
        Assert.Equal(1, k);
        Assert.NotNull(nullExtSections.extensionSectionList);
        Assert.Contains(nullExtSections.extensionSectionList, s => s is MaterialEffectsPLG_0120);

        var nullExtSectionsRemove = new Extension_0003((RWSection[])null);
        k = 0;
        AssetRenderWareModel.ApplyMaterials(targetList, nullExtSectionsRemove, [CreateMaterial()], ref k);
        Assert.Equal(1, k);
        Assert.Null(nullExtSectionsRemove.extensionSectionList);
    }

    [Fact]
    public void BuildCollisionTree_PartialSectionsAndEmptyWorld_DoNotThrowNullReferenceException()
    {
        var ct = TestContext.Current.CancellationToken;

        // World with empty atomic sector completes via BuildCollisionTreeData
        var emptySector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                vertexArray = Array.Empty<Vertex3>(),
                colorArray = Array.Empty<RenderWareFile.Color>(),
                uvArray = Array.Empty<Vertex2>(),
                triangleArray = Array.Empty<Triangle>()
            },
            atomicSectorExtension = new Extension_0003(Array.Empty<RWSection>())
        };
        byte[] worldBytes = ExportSections(CreateWorldWithAtomicSector(emptySector));
        var (builtBytes, _) = AssetRenderWareModel.BuildCollisionTreeData(worldBytes, GameVersion.BFBB, isNativeData: false, cancellationToken: ct);
        Assert.NotEmpty(builtBytes);

        // Partial in-memory AtomicSector with null extension, null extensionSectionList, null struct, null triangleArray
        AssetRenderWareModel.BuildCollisionTree(CollTreeVersion.COLLTREE_31, null, ct);
        AssetRenderWareModel.BuildCollisionTree(CollTreeVersion.COLLTREE_31, new AtomicSector_0009(), ct);
        AssetRenderWareModel.BuildCollisionTree(
            CollTreeVersion.COLLTREE_31,
            new AtomicSector_0009
            {
                atomicSectorStruct = new AtomicSectorStruct_0001 { triangleArray = null },
                atomicSectorExtension = new Extension_0003((RWSection[])null)
            },
            ct);
    }

    [Fact]
    public void ApplyVertexColors_PartialAndMalformedNativeData_DoNotThrowNullReferenceException()
    {
        Func<Vector4, Vector4> invert = c => new Vector4(1f - c.X, 1f - c.Y, 1f - c.Z, c.W);

        // Standard geometry with null geometryStruct or null vertexColors
        AssetRenderWareModel.ApplyVertexColors((Geometry_000F)null, invert);
        AssetRenderWareModel.ApplyVertexColors(new Geometry_000F(null, null, null), invert);
        AssetRenderWareModel.ApplyVertexColors(new Geometry_000F(null, new GeometryStruct_0001 { vertexColors = null }, null), invert);

        // GameCube native data with null attr, wrong attr type, null entries, and valid CLR0
        var validClrAttr = new VertexAttribute<RenderWareFile.Color>(
            [new RenderWareFile.Color(0, 255, 0, 255)],
            rwGCNVertexAttribute.rwGCNVA_CLR0);
        var wrongClrAttr = new VertexAttribute<Vertex3>([new Vertex3(1f, 2f, 3f)], rwGCNVertexAttribute.rwGCNVA_CLR0);
        var nullEntriesClrAttr = new VertexAttribute<RenderWareFile.Color>(0, rwGCNVertexAttribute.rwGCNVA_CLR0, 0x4, rwGCNAttrType.INDEX8)
        {
            entries = null
        };

        AssetRenderWareModel.ApplyVertexColors((NativeDataGC)null, invert);
        AssetRenderWareModel.ApplyVertexColors(new NativeDataGC { attr = null }, invert);
        AssetRenderWareModel.ApplyVertexColors(new NativeDataGC { attr = [null, wrongClrAttr, nullEntriesClrAttr, validClrAttr] }, invert);
        Assert.Equal(255, validClrAttr.entries[0].R);
        Assert.Equal(0, validClrAttr.entries[0].G);
        Assert.Equal(255, validClrAttr.entries[0].B);

        // PS2 native data with null Batches, null Clusters, and null entryList
        AssetRenderWareModel.ApplyVertexColors((NativeDataPS2)null, invert);
        var ps2NullBatches = (NativeDataPS2)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPS2));
        ps2NullBatches.Batches = null;
        AssetRenderWareModel.ApplyVertexColors(ps2NullBatches, invert);

        var batchWithNullClusters = new Batch { Clusters = null };
        var nullEntriesCluster = (Cluster<RenderWareFile.Color>)RuntimeHelpers.GetUninitializedObject(typeof(Cluster<RenderWareFile.Color>));
        nullEntriesCluster.entryList = null;
        var batchWithNullEntryCluster = new Batch { Clusters = [null, nullEntriesCluster] };

        var ps2Partial = (NativeDataPS2)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPS2));
        ps2Partial.Batches = [batchWithNullClusters, batchWithNullEntryCluster];
        AssetRenderWareModel.ApplyVertexColors(ps2Partial, invert);
    }

    [Fact]
    public void ExtractAtomicFlags_ApplyAtomicFlags_AndStripClump_PartialSections_DoNotThrow()
    {
        var ct = TestContext.Current.CancellationToken;
        var validAtomic = new Atomic_0014
        {
            atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.Render)
        };
        var nullStructAtomic = new Atomic_0014 { atomicStruct = null };
        var partialFrameList = (FrameList_000E)RuntimeHelpers.GetUninitializedObject(typeof(FrameList_000E));
        partialFrameList.extensions = [null, new Extension_0003((RWSection[])null), new Extension_0003([null])];
        var partialGeoList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        partialGeoList.geometryList = [null, new Geometry_000F(null, null, null), new Geometry_000F(null, null, new Extension_0003((RWSection[])null))];

        var partialClump = new Clump_0010(
            partialFrameList,
            partialGeoList,
            [null, nullStructAtomic, validAtomic],
            null);

        AtomicFlags[] extracted = AssetRenderWareModel.ExtractAtomicFlags([null, partialClump]);
        Assert.Single(extracted);
        Assert.Equal(AtomicFlags.Render, extracted[0]);

        AssetRenderWareModel.ApplyAtomicFlagsToSections([null, partialClump], [AtomicFlags.None], ct);
        Assert.Equal(AtomicFlags.None, validAtomic.atomicStruct.flags);

        AssetRenderWareModel.StripClump(null);
        AssetRenderWareModel.StripClump(partialClump);
    }
}
