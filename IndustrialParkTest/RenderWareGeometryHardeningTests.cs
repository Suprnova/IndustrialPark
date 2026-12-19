using IndustrialPark;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest;

public class RenderWareGeometryHardeningTests
{
    private static SharpDevice CreateStubDevice() =>
        (SharpDevice)RuntimeHelpers.GetUninitializedObject(typeof(SharpDevice));

    private static Material_0007 CreateMaterial(
        MaterialStruct_0001 materialStruct,
        string diffuseTextureName = null)
    {
        Texture_0006 texture = null;
        if (diffuseTextureName != null)
        {
            texture = new Texture_0006
            {
                textureStruct = new TextureStruct_0001(),
                diffuseTextureName = new String_0002(diffuseTextureName),
                alphaTextureName = new String_0002(string.Empty),
                textureExtension = new Extension_0003(Array.Empty<RWSection>())
            };
        }

        return new Material_0007(materialStruct, texture, new Extension_0003(Array.Empty<RWSection>()));
    }

    private static Clump_0010 CreateNativeGeometryClump(Extension_0003 geometryExtension)
    {
        var materialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        materialList.materialList = [CreateMaterial(new MaterialStruct_0001())];

        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYNATIVE;

        var geometry = new Geometry_000F(materialList, geoStruct, geometryExtension);
        var geometryList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        geometryList.geometryList = [geometry];

        return new Clump_0010(null, geometryList, Array.Empty<Atomic_0014>(), new Extension_0003(Array.Empty<RWSection>()));
    }

    [Fact]
    public void AddNativeData_NullExtensionOrMissingPayload_ThrowsInvalidDataException()
    {
        // Null geometryExtension
        Clump_0010 nullExtensionClump = CreateNativeGeometryClump(null);
        Assert.Throws<InvalidDataException>(() => new RenderWareModelFile(device: null, [nullExtensionClump]));

        // Extension with null extensionSectionList
        var nullSectionListExtension = (Extension_0003)RuntimeHelpers.GetUninitializedObject(typeof(Extension_0003));
        nullSectionListExtension.extensionSectionList = null;
        Clump_0010 nullSectionListClump = CreateNativeGeometryClump(nullSectionListExtension);
        Assert.Throws<InvalidDataException>(() => new RenderWareModelFile(device: null, [nullSectionListClump]));

        // NativeDataPLG_0510 with null nativeDataStruct
        var nullNativeStructPlg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        nullNativeStructPlg.nativeDataStruct = null;
        Clump_0010 nullNativeStructClump = CreateNativeGeometryClump(new Extension_0003([nullNativeStructPlg]));
        Assert.Throws<InvalidDataException>(() => new RenderWareModelFile(device: null, [nullNativeStructClump]));
    }

    [Fact]
    public void DecodeGameCubeNativeVertices_NullOrWrongTypeAttributesAndStrips_DoesNotCrash()
    {
        // Null attr and null displayList
        var emptyGc = new NativeDataGC { attr = null, displayList = null };
        var positions = new List<Vector3>();
        var triangles = new List<PickingTriangle>();
        int offset = 0;

        var verts = RenderWareNativeDataDecoder.DecodeGameCubeNativeVertices(
            emptyGc,
            Matrix.Identity,
            positions,
            triangles,
            ref offset,
            out var subsets,
            out bool hasLightmap);

        Assert.Empty(verts);
        Assert.Empty(positions);
        Assert.Empty(triangles);
        Assert.Empty(subsets);
        Assert.False(hasLightmap);
        Assert.Equal(0, offset);

        // Wrong-type attributes, null attribute slot, null/empty strips mixed with a valid strip
        var malformedGc = new NativeDataGC
        {
            attr =
            [
                null,
                new VertexAttribute<Vertex2>([new Vertex2(1f, 2f)], rwGCNVertexAttribute.rwGCNVA_POS), // wrong generic type for POS
                new VertexAttribute<Vertex3>([new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f), new Vertex3(0f, 0f, 1f)], rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>([new Vertex3(0f, 1f, 0f)], rwGCNVertexAttribute.rwGCNVA_TEX0), // wrong generic type for TEX0
            ],
            displayList =
            [
                null,
                new TriangleDeclaration { MaterialIndex = 0, strips = null },
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips =
                    [
                        null,
                        new TriangleStrip { indices = null },
                        new TriangleStrip { indices = [] },
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 3,
                            indices =
                            [
                                [0, 0, 0, 0],
                                [0, 0, 1, 0],
                                [0, 0, 2, 0]
                            ]
                        }
                    ]
                }
            ]
        };

        verts = RenderWareNativeDataDecoder.DecodeGameCubeNativeVertices(
            malformedGc,
            Matrix.Identity,
            positions,
            triangles,
            ref offset,
            out subsets,
            out hasLightmap);

        Assert.Equal(3, verts.Count);
        Assert.Equal(3, positions.Count);
        Assert.Single(triangles);
        Assert.Single(subsets);
        Assert.Equal(new Vector3(1f, 0f, 0f), (Vector3)verts[0].Position);
        Assert.Equal(new Vector3(0f, 1f, 0f), (Vector3)verts[1].Position);
        Assert.Equal(new Vector3(0f, 0f, 1f), (Vector3)verts[2].Position);
        Assert.Equal(Vector2.Zero, verts[0].TextureCoordinate);
    }

    [Fact]
    public void DecodeGameCubeNativeVertices_OutOfRangeIndicesAndNullObjectList_UsesDefaultsAndPreservesStripParity()
    {
        // Strip of 4 vertices:
        //   v0: valid pos (1, 0, 0), valid color (10, 20, 30, 255), valid uv (0.25, 0.5), valid normal (0, 1, 0)
        //   v1: out-of-range indices for all attributes + extra slot beyond attributes.Length -> defaults
        //   v2: valid pos (0, 1, 0), valid color (40, 50, 60, 255), out-of-range uv -> default uv
        //   v3: valid pos (1, 1, 0)
        // Strip parity check:
        //   localIndex 2 (even): (v0, v1, v2) -> (0, 1, 2)
        //   localIndex 3 (odd):  (v2, v1, v3) -> (2, 1, 3)
        // If v1 had been dropped mid-strip, only 3 vertices would remain and winding would be wrong.
        var gc = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f), new Vertex3(1f, 1f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<RenderWareFile.Color>(
                    [new RenderWareFile.Color(10, 20, 30, 255), new RenderWareFile.Color(40, 50, 60, 255)],
                    rwGCNVertexAttribute.rwGCNVA_CLR0),
                new VertexAttribute<Vertex2>(
                    [new Vertex2(0.25f, 0.5f)],
                    rwGCNVertexAttribute.rwGCNVA_TEX0),
                new VertexAttribute<Vertex3>(
                    [new Vertex3(0f, 1f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_NRM),
            ],
            displayList =
            [
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 4,
                            indices =
                            [
                                [0, 0, 0, 0],
                                [99, 99, 99, 99, 123], // out-of-range + extra slot index
                                [1, 1, 77, 88],
                                [2, 0, 0, 0],
                            ]
                        }
                    ]
                }
            ]
        };

        var gpuPositions = new List<Vector3>();
        var gpuTriangles = new List<PickingTriangle>();
        int offset = 0;

        var verts = RenderWareNativeDataDecoder.DecodeGameCubeNativeVertices(
            gc,
            Matrix.Identity,
            gpuPositions,
            gpuTriangles,
            ref offset,
            out var subsets,
            out _);

        Assert.Equal(4, verts.Count);
        Assert.Equal(4, gpuPositions.Count);
        Assert.Single(subsets);
        Assert.Equal((0, 0, 4), subsets[0]);

        // v1 fell back to defaults instead of being dropped
        Assert.Equal(Vector3.Zero, (Vector3)verts[1].Position);
        Assert.Equal(new SharpDX.Color(255, 255, 255, 255), verts[1].Color);
        Assert.Equal(Vector2.Zero, verts[1].TextureCoordinate);
        Assert.Equal(Vector3.Zero, verts[1].Normal);

        // v2 kept valid position/color and defaulted out-of-range UV/normal
        Assert.Equal(new Vector3(0f, 1f, 0f), (Vector3)verts[2].Position);
        Assert.Equal(new SharpDX.Color(40, 50, 60, 255), verts[2].Color);
        Assert.Equal(Vector2.Zero, verts[2].TextureCoordinate);
        Assert.Equal(Vector3.Zero, verts[2].Normal);

        // Both triangles preserve strip parity (even: 0,1,2; odd: 2,1,3)
        Assert.Equal(2, gpuTriangles.Count);
        Assert.Equal(new PickingTriangle(0, 0, 1, 2), gpuTriangles[0]);
        Assert.Equal(new PickingTriangle(0, 2, 1, 3), gpuTriangles[1]);

        // Headless single-POS-slot path must match GPU positions and triangles identically
        var materials = new List<Material_0007> { CreateMaterial(new MaterialStruct_0001()) };
        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYNATIVE;
        var matList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        matList.materialList = materials.ToArray();
        var geo = new Geometry_000F(matList, geoStruct, new Extension_0003(Array.Empty<RWSection>()));

        using var headlessSinglePosModel = new RenderWareModelFile(device: null, Array.Empty<RWSection>());
        headlessSinglePosModel.AddGameCubeNativeData(null, geo.geometryExtension, materials, Matrix.Identity, gc, geo);

        Assert.Equal(gpuPositions, headlessSinglePosModel.vertexListG);
        Assert.Equal(gpuTriangles, headlessSinglePosModel.triangleList);

        // Also test headless multi-POS-slot path and null objectList entry
        var multiPosGc = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>([new Vertex3(1f, 0f, 0f)], rwGCNVertexAttribute.rwGCNVA_POS),
                null,
                new VertexAttribute<Vertex3>([new Vertex3(0f, 1f, 0f), new Vertex3(1f, 1f, 0f)], rwGCNVertexAttribute.rwGCNVA_POS),
            ],
            displayList =
            [
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 4,
                            indices =
                            [
                                [0, 0, 99],
                                null,
                                [99, 0, 1, 42], // extra slot beyond attr.Length
                                [99, 0, 2],
                            ]
                        }
                    ]
                }
            ]
        };

        using var headlessMultiPosModel = new RenderWareModelFile(device: null, Array.Empty<RWSection>());
        headlessMultiPosModel.AddGameCubeNativeData(null, geo.geometryExtension, materials, Matrix.Identity, multiPosGc, geo);

        Assert.Equal(4, headlessMultiPosModel.vertexListG.Count);
        Assert.Equal(new Vector3(1f, 0f, 0f), headlessMultiPosModel.vertexListG[0]);
        Assert.Equal(Vector3.Zero, headlessMultiPosModel.vertexListG[1]);
        Assert.Equal(new Vector3(0f, 1f, 0f), headlessMultiPosModel.vertexListG[2]);
        Assert.Equal(new Vector3(1f, 1f, 0f), headlessMultiPosModel.vertexListG[3]);
        Assert.Equal(2, headlessMultiPosModel.triangleList.Count);
        Assert.Equal(new PickingTriangle(0, 0, 1, 2), headlessMultiPosModel.triangleList[0]);
        Assert.Equal(new PickingTriangle(0, 2, 1, 3), headlessMultiPosModel.triangleList[1]);
    }

    [Fact]
    public void ResolveMaterialSubsetProperties_HandlesNullMaterialAndNullMaterialStruct()
    {
        var nullMat = RenderWareGeometryBuilder.ResolveMaterialSubsetProperties(null, modulateMaterialColor: true);
        Assert.Equal(Vector4.One, nullMat.DiffuseColor);
        Assert.Equal(RenderWareGeometryBuilder.DefaultTexture, nullMat.DiffuseTextureName);
        Assert.Equal(1f, nullMat.DiffuseMult);
        Assert.Equal(1f, nullMat.AmbientMult);

        Material_0007 missingStruct = CreateMaterial(materialStruct: null, diffuseTextureName: "wood_tex");
        var missingStructProps = RenderWareGeometryBuilder.ResolveMaterialSubsetProperties(
            missingStruct,
            modulateMaterialColor: true,
            requireTextureForColor: true);
        Assert.Equal(Vector4.One, missingStructProps.DiffuseColor);
        Assert.Equal("wood_tex", missingStructProps.DiffuseTextureName);
        Assert.Equal(1f, missingStructProps.DiffuseMult);
        Assert.Equal(1f, missingStructProps.AmbientMult);

        var validStruct = new MaterialStruct_0001
        {
            color = new RenderWareFile.Color(128, 64, 255, 192),
            diffuse = 0.75f,
            ambient = 0.25f
        };
        Material_0007 untexturedValid = CreateMaterial(validStruct, diffuseTextureName: null);
        var modulatedUntextured = RenderWareGeometryBuilder.ResolveMaterialSubsetProperties(
            untexturedValid,
            modulateMaterialColor: true,
            requireTextureForColor: false);
        Assert.Equal(128f / 255f, modulatedUntextured.DiffuseColor.X, 4);
        Assert.Equal(64f / 255f, modulatedUntextured.DiffuseColor.Y, 4);
        Assert.Equal(1f, modulatedUntextured.DiffuseColor.Z, 4);
        Assert.Equal(192f / 255f, modulatedUntextured.DiffuseColor.W, 4);
        Assert.Equal(RenderWareGeometryBuilder.DefaultTexture, modulatedUntextured.DiffuseTextureName);
        Assert.Equal(0.75f, modulatedUntextured.DiffuseMult);
        Assert.Equal(0.25f, modulatedUntextured.AmbientMult);

        // World/Atomic requires texture for color modulation
        var requireTex = RenderWareGeometryBuilder.ResolveMaterialSubsetProperties(
            untexturedValid,
            modulateMaterialColor: true,
            requireTextureForColor: true);
        Assert.Equal(Vector4.One, requireTex.DiffuseColor);
        Assert.Equal(0.75f, requireTex.DiffuseMult);
        Assert.Equal(0.25f, requireTex.AmbientMult);
    }

    [Fact]
    public void AddAtomicAndAddGeometry_EmptyVerticesOrNullMaterialStruct_RecordsNullMeshWithoutCallingSharpMeshCreate()
    {
        SharpDevice stubDevice = CreateStubDevice();

        // 1. AddAtomic with non-null device, triangles present (so subsetList.Count > 0), null materialStruct, and empty vertices
        Material_0007 nullStructMaterial = CreateMaterial(materialStruct: null, diffuseTextureName: "atomic_tex");
        var worldMaterialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        worldMaterialList.materialList = [nullStructMaterial];

        var atomicSectorStruct = (AtomicSectorStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(AtomicSectorStruct_0001));
        atomicSectorStruct.vertexArray = Array.Empty<Vertex3>();
        atomicSectorStruct.triangleArray = [new Triangle(0, 0, 1, 2)];

        var atomicSector = (AtomicSector_0009)RuntimeHelpers.GetUninitializedObject(typeof(AtomicSector_0009));
        atomicSector.atomicSectorStruct = atomicSectorStruct;

        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001(),
            materialList = worldMaterialList,
            firstWorldChunk = atomicSector
        };

        using (var atomicModel = new RenderWareModelFile(stubDevice, [world]))
        {
            Assert.Single(atomicModel.meshList);
            Assert.Null(atomicModel.meshList[0]);
            Assert.Single(atomicModel.atomicBounds);
            Assert.False(atomicModel.atomicBounds[0].HasGeometry);
        }

        // 2. AddGeometry with non-null device, triangles present (so subsetList.Count > 0), null materialStruct, and empty vertices
        var geoStruct = (GeometryStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(GeometryStruct_0001));
        geoStruct.geometryFlags = GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR | GeometryFlags.rpGEOMETRYTRISTRIP;
        geoStruct.morphTargets = [new MorphTarget { hasVertices = 1, vertices = Array.Empty<Vertex3>() }];
        geoStruct.triangles = [new Triangle(0, 0, 1, 2)];

        var geoMaterialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        geoMaterialList.materialList = [nullStructMaterial];

        var geometry = new Geometry_000F(geoMaterialList, geoStruct, new Extension_0003(Array.Empty<RWSection>()));
        var geoList = (GeometryList_001A)RuntimeHelpers.GetUninitializedObject(typeof(GeometryList_001A));
        geoList.geometryList = [geometry];
        var clump = new Clump_0010(null, geoList, Array.Empty<Atomic_0014>(), new Extension_0003(Array.Empty<RWSection>()));

        using (var geoModel = new RenderWareModelFile(stubDevice, [clump]))
        {
            Assert.Single(geoModel.meshList);
            Assert.Null(geoModel.meshList[0]);
            Assert.Single(geoModel.atomicBounds);
            Assert.False(geoModel.atomicBounds[0].HasGeometry);
        }

        // 3. AddPS2NativeData with non-null device, empty PS2 batches, and null materialStruct
        var emptyPs2 = (NativeDataPS2)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPS2));
        emptyPs2.Batches = [];
        using (var ps2Model = new RenderWareModelFile(device: null, Array.Empty<RWSection>()))
        {
            ps2Model.AddPS2NativeData(
                stubDevice,
                geometry.geometryExtension,
                [nullStructMaterial],
                Matrix.Identity,
                emptyPs2,
                geometry);

            Assert.Single(ps2Model.meshList);
            Assert.Null(ps2Model.meshList[0]);
            Assert.Single(ps2Model.atomicBounds);
            Assert.False(ps2Model.atomicBounds[0].HasGeometry);
        }

        // 4. AddGameCubeNativeData with non-null device, empty GC displayList, and null materialStruct
        var emptyGc = new NativeDataGC { attr = null, displayList = null };
        using (var gcModel = new RenderWareModelFile(device: null, Array.Empty<RWSection>()))
        {
            gcModel.AddGameCubeNativeData(
                stubDevice,
                geometry.geometryExtension,
                [nullStructMaterial],
                Matrix.Identity,
                emptyGc,
                geometry);

            Assert.Single(gcModel.meshList);
            Assert.Null(gcModel.meshList[0]);
            Assert.Single(gcModel.atomicBounds);
            Assert.False(gcModel.atomicBounds[0].HasGeometry);
        }
    }

    [Fact]
    public void SharpMeshCreate_NullOrEmptyBuffers_ThrowsManagedArgumentExceptions()
    {
        SharpDevice stubDevice = CreateStubDevice();
        Vector3[] validVertices = [Vector3.Zero, Vector3.UnitX, Vector3.UnitY];
        int[] validIndices = [0, 1, 2];
        var subsets = new List<SharpSubSet>();

        // Indexed with subsets
        var ex = Assert.Throws<ArgumentNullException>(() => SharpMesh.Create<Vector3>(null, validVertices, validIndices, subsets));
        Assert.Equal("device", ex.ParamName);
        ex = Assert.Throws<ArgumentNullException>(() => SharpMesh.Create<Vector3>(stubDevice, null, validIndices, subsets));
        Assert.Equal("vertices", ex.ParamName);
        ex = Assert.Throws<ArgumentNullException>(() => SharpMesh.Create(stubDevice, validVertices, null, subsets));
        Assert.Equal("indices", ex.ParamName);

        var argEx = Assert.Throws<ArgumentException>(() => SharpMesh.Create(stubDevice, Array.Empty<Vector3>(), validIndices, subsets));
        Assert.Equal("vertices", argEx.ParamName);
        argEx = Assert.Throws<ArgumentException>(() => SharpMesh.Create(stubDevice, validVertices, Array.Empty<int>(), subsets));
        Assert.Equal("indices", argEx.ParamName);

        // Unindexed with subsets
        ex = Assert.Throws<ArgumentNullException>(() => SharpMesh.Create<Vector3>(null, validVertices, subsets));
        Assert.Equal("device", ex.ParamName);
        ex = Assert.Throws<ArgumentNullException>(() => SharpMesh.Create<Vector3>(stubDevice, null, subsets));
        Assert.Equal("vertices", ex.ParamName);
        argEx = Assert.Throws<ArgumentException>(() => SharpMesh.Create(stubDevice, Array.Empty<Vector3>(), subsets));
        Assert.Equal("vertices", argEx.ParamName);

        // Indexed without subsets
        ex = Assert.Throws<ArgumentNullException>(() => SharpMesh.Create<Vector3>(null, validVertices, validIndices));
        Assert.Equal("device", ex.ParamName);
        ex = Assert.Throws<ArgumentNullException>(() => SharpMesh.Create<Vector3>(stubDevice, null, validIndices));
        Assert.Equal("vertices", ex.ParamName);
        ex = Assert.Throws<ArgumentNullException>(() => SharpMesh.Create(stubDevice, validVertices, (int[])null));
        Assert.Equal("indices", ex.ParamName);
        argEx = Assert.Throws<ArgumentException>(() => SharpMesh.Create(stubDevice, Array.Empty<Vector3>(), validIndices));
        Assert.Equal("vertices", argEx.ParamName);
        argEx = Assert.Throws<ArgumentException>(() => SharpMesh.Create(stubDevice, validVertices, Array.Empty<int>()));
        Assert.Equal("indices", argEx.ParamName);
    }

    [Theory]
    [InlineData(false, false, PrimitiveTopology.TriangleList)]
    [InlineData(false, true, PrimitiveTopology.TriangleList)]
    [InlineData(true, false, PrimitiveTopology.TriangleList)]
    [InlineData(true, true, PrimitiveTopology.TriangleStrip)]
    public void SelectGeometryTopology_UsesTriangleStripOnlyForBinMeshTriStrips(
        bool hasBinMeshes,
        bool isTriStrip,
        PrimitiveTopology expected)
    {
        Assert.Equal(expected, RenderWareGeometryBuilder.SelectGeometryTopology(hasBinMeshes, isTriStrip));
    }
}
