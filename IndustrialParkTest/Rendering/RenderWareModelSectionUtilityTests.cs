using IndustrialPark.Archives;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest.Rendering
{
    [Collection("Asset reference display")]
    public class RenderWareModelSectionUtilityTests
    {
        private const int TestRwVersion = 0x0310;

        private static byte[] BuildTestClumpBytes(
            RenderWareFile.Color[] vertexColors = null,
            string diffuseTextureName = null,
            RenderWareFile.Color? materialColor = null)
        {
            var matColor = materialColor ?? new RenderWareFile.Color(100, 150, 200, 255);
            var texture = diffuseTextureName != null
                ? new Texture_0006
                {
                    textureStruct = new TextureStruct_0001(),
                    diffuseTextureName = new String_0002(diffuseTextureName),
                    alphaTextureName = new String_0002(string.Empty),
                    textureExtension = new Extension_0003()
                }
                : null;

            var mat = new Material_0007(
                materialStruct: new MaterialStruct_0001
                {
                    unusedFlags = 0,
                    color = matColor,
                    unusedInt2 = 0,
                    isTextured = diffuseTextureName != null ? 1 : 0,
                    ambient = 1f,
                    specular = 0f,
                    diffuse = 1f
                },
                texture: texture,
                materialExtension: new Extension_0003());

            int vertexCount = vertexColors?.Length ?? 3;
            var vertices = new Vertex3[vertexCount];
            for (int i = 0; i < vertexCount; i++)
                vertices[i] = new Vertex3(i, 0, 0);

            var geoFlags = GeometryFlags.rpGEOMETRYPOSITIONS;
            if (vertexColors != null)
                geoFlags |= GeometryFlags.rpGEOMETRYPRELIT;

            var geo = new Geometry_000F(
                materialList: new MaterialList_0008([mat]),
                geometryStruct: new GeometryStruct_0001
                {
                    geometryFlags = geoFlags,
                    numTriangles = 0,
                    numVertices = vertexCount,
                    numMorphTargets = 1,
                    ambient = 1f,
                    specular = 0f,
                    diffuse = 1f,
                    vertexColors = vertexColors,
                    triangles = Array.Empty<Triangle>(),
                    morphTargets =
                    [
                        new MorphTarget
                        {
                            sphereCenter = new Vertex3(0f, 0f, 0f),
                            radius = 1f,
                            hasVertices = 1,
                            hasNormals = 0,
                            vertices = vertices
                        }
                    ]
                },
                geometryExtension: new Extension_0003());

            var atomic = new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.Render),
                atomicExtension = new Extension_0003()
            };

            var clump = new Clump_0010(
                frameList: new FrameList_000E([new Frame { parentFrame = -1 }], [new Extension_0003()]),
                geometryList: new GeometryList_001A([geo]),
                atomicList: [atomic],
                clumpExtension: new Extension_0003());

            return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public void ExecuteWithTreatStuffAsByteArray_RestoresPreviousValue_OnSuccess(bool initialValue, bool scopedValue)
        {
            bool savedOuter = ReadFileMethods.treatStuffAsByteArray;
            try
            {
                ReadFileMethods.treatStuffAsByteArray = initialValue;

                bool observedInside = RenderWareModelSectionUtility.ExecuteWithTreatStuffAsByteArray(
                    scopedValue,
                    () => ReadFileMethods.treatStuffAsByteArray);

                Assert.Equal(scopedValue, observedInside);
                Assert.Equal(initialValue, ReadFileMethods.treatStuffAsByteArray);
            }
            finally
            {
                ReadFileMethods.treatStuffAsByteArray = savedOuter;
            }
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void ExecuteWithTreatStuffAsByteArray_RestoresPreviousValue_OnException(bool initialValue, bool scopedValue)
        {
            bool savedOuter = ReadFileMethods.treatStuffAsByteArray;
            try
            {
                ReadFileMethods.treatStuffAsByteArray = initialValue;

                Assert.Throws<InvalidOperationException>(() =>
                    RenderWareModelSectionUtility.ExecuteWithTreatStuffAsByteArray<int>(
                        scopedValue,
                        () =>
                        {
                            Assert.Equal(scopedValue, ReadFileMethods.treatStuffAsByteArray);
                            throw new InvalidOperationException("boom");
                        }));

                Assert.Equal(initialValue, ReadFileMethods.treatStuffAsByteArray);
            }
            finally
            {
                ReadFileMethods.treatStuffAsByteArray = savedOuter;
            }
        }

        [Fact]
        public async Task ExecuteWithTreatStuffAsByteArray_IsThreadSafeUnderConcurrentCalls()
        {
            bool savedOuter = ReadFileMethods.treatStuffAsByteArray;
            try
            {
                ReadFileMethods.treatStuffAsByteArray = false;
                var exceptions = new System.Collections.Concurrent.ConcurrentBag<Exception>();

                var tasks = Enumerable.Range(0, 8).Select(workerId => Task.Run(() =>
                {
                    bool desired = (workerId & 1) == 0;
                    for (int i = 0; i < 100; i++)
                    {
                        try
                        {
                            RenderWareModelSectionUtility.ExecuteWithTreatStuffAsByteArray(desired, () =>
                            {
                                if (ReadFileMethods.treatStuffAsByteArray != desired)
                                    throw new InvalidOperationException($"Expected {desired}, got {ReadFileMethods.treatStuffAsByteArray}");
                                Thread.SpinWait(50);
                                if (ReadFileMethods.treatStuffAsByteArray != desired)
                                    throw new InvalidOperationException($"State mutated concurrently from {desired}");
                                return 0;
                            });
                        }
                        catch (Exception ex)
                        {
                            exceptions.Add(ex);
                        }
                    }
                })).ToArray();

                await Task.WhenAll(tasks);

                Assert.Empty(exceptions);
                Assert.False(ReadFileMethods.treatStuffAsByteArray);
            }
            finally
            {
                ReadFileMethods.treatStuffAsByteArray = savedOuter;
            }
        }

        [Fact]
        public void ReadValidatedSections_ThrowsInvalidDataException_OnEmptyData()
        {
            var ct = TestContext.Current.CancellationToken;
            Assert.Throws<InvalidDataException>(() => RenderWareModelSectionUtility.ReadValidatedSections(Array.Empty<byte>(), cancellationToken: ct));
            Assert.Throws<InvalidDataException>(() => RenderWareModelSectionUtility.ReadValidatedSections(null, cancellationToken: ct));
        }

        [Fact]
        public void ExtractTextureNames_ExtractsDeduplicatedDiffuseTextures_AndReturnsEmptyOnCorruptData()
        {
            var ct = TestContext.Current.CancellationToken;
            byte[] clumpBytes = BuildTestClumpBytes(diffuseTextureName: "token_tex_01");
            string[] names = RenderWareModelSectionUtility.ExtractTextureNames(clumpBytes, ct);

            Assert.Single(names);
            Assert.Equal("token_tex_01", names[0]);

            Assert.Empty(RenderWareModelSectionUtility.ExtractTextureNames(new byte[] { 1, 2, 3 }, ct));
        }

        [Fact]
        public void TryApplyMaterialColors_UpdatesColorAndPreservesAlpha()
        {
            byte[] clumpBytes = BuildTestClumpBytes(materialColor: new RenderWareFile.Color(10, 20, 30, 128));

            bool applied = RenderWareModelSectionUtility.TryApplyMaterialColors(
                clumpBytes,
                () => new Vector3(1f, 0.5f, 0f),
                out byte[] updatedBytes);

            Assert.True(applied);
            Assert.NotNull(updatedBytes);

            var sections = RenderWareModelSectionUtility.ReadSections(updatedBytes, out int _, treatStuffAsByteArray: false);
            var clump = Assert.IsType<Clump_0010>(sections[0]);
            var updatedColor = clump.geometryList.geometryList[0].materialList.materialList[0].materialStruct.color;

            Assert.Equal(255, updatedColor.R);
            Assert.Equal(127, updatedColor.G);
            Assert.Equal(0, updatedColor.B);
            Assert.Equal(128, updatedColor.A);
        }

        [Fact]
        public void ApplyVertexColors_RewritesClumpVertexColors()
        {
            byte[] clumpBytes = BuildTestClumpBytes(
                vertexColors: [new RenderWareFile.Color(0, 0, 0, 255), new RenderWareFile.Color(10, 20, 30, 128)]);

            var (updatedBytes, _) = RenderWareModelSectionUtility.ApplyVertexColors(
                clumpBytes,
                oldColor => new Vector4(1f, 0f, 0.5f, oldColor.W),
                TestContext.Current.CancellationToken);

            var sections = RenderWareModelSectionUtility.ReadSections(updatedBytes, out RWVersion _, treatStuffAsByteArray: false);
            var clump = Assert.IsType<Clump_0010>(sections[0]);
            var colors = clump.geometryList.geometryList[0].geometryStruct.vertexColors;

            Assert.Equal(2, colors.Length);
            Assert.Equal(255, colors[0].R);
            Assert.Equal(0, colors[0].G);
            Assert.Equal(255, colors[0].A);
            Assert.Equal(128, colors[1].A);
        }

        private sealed class ExportSafeMaterialList_0008 : MaterialList_0008
        {
            public ExportSafeMaterialList_0008(Material_0007[] materials)
                : base(materials.Where(m => m?.materialStruct != null).ToArray())
            {
                materialList = materials;
            }

            public override void SetListBytes(RWVersion fileVersion, ref List<byte> listBytes)
            {
                var original = materialList;
                try
                {
                    materialList = original.Where(m => m?.materialStruct != null).ToArray();
                    base.SetListBytes(fileVersion, ref listBytes);
                }
                finally
                {
                    materialList = original;
                }
            }
        }

        private static (Clump_0010 Clump, int RenderWareVersion) BuildClumpWithMaterials(Material_0007[] materials, bool exportSafe = false)
        {
            byte[] baseClumpBytes = BuildTestClumpBytes();
            RWSection[] parsed = RenderWareModelSectionUtility.ReadSections(baseClumpBytes, out int rwVersion, treatStuffAsByteArray: true);
            var clump = Assert.IsType<Clump_0010>(parsed[0]);
            clump.geometryList.geometryList[0].materialList = exportSafe
                ? new ExportSafeMaterialList_0008(materials)
                : new MaterialList_0008(materials);
            return (clump, rwVersion);
        }

        [Fact]
        public void ReadSections_IntVersion_ReturnsEmptyAndZero_OnNullOrEmptyData()
        {
            RWSection[] fromNull = RenderWareModelSectionUtility.ReadSections(null, out int versionFromNull, treatStuffAsByteArray: true);
            Assert.Empty(fromNull);
            Assert.Equal(0, versionFromNull);

            RWSection[] fromEmpty = RenderWareModelSectionUtility.ReadSections(Array.Empty<byte>(), out int versionFromEmpty, treatStuffAsByteArray: true);
            Assert.Empty(fromEmpty);
            Assert.Equal(0, versionFromEmpty);
        }

        [Fact]
        public void TryApplyMaterialColors_ThrowsArgumentNullException_WhenDelegatesAreNull()
        {
            Assert.Throws<ArgumentNullException>(() =>
            {
                RenderWareModelSectionUtility.TryApplyMaterialColors(
                    Array.Empty<byte>(),
                    null,
                    out _);
            });

            Assert.Throws<ArgumentNullException>(() =>
            {
                RenderWareModelSectionUtility.TryApplyMaterialColors(
                    Array.Empty<byte>(),
                    null,
                    _ => (Array.Empty<RWSection>(), TestRwVersion),
                    out _);
            });

            Assert.Throws<ArgumentNullException>(() =>
            {
                RenderWareModelSectionUtility.TryApplyMaterialColors(
                    Array.Empty<byte>(),
                    () => Vector3.One,
                    null,
                    out _);
            });
        }

        [Fact]
        public void TryApplyMaterialColors_ReturnsFalseAndNullData_WhenParseModelReturnsNullOrEmptySections()
        {
            int colorCalls = 0;

            bool fromNull = RenderWareModelSectionUtility.TryApplyMaterialColors(
                Array.Empty<byte>(),
                () =>
                {
                    colorCalls++;
                    return Vector3.One;
                },
                _ => (null, TestRwVersion),
                out byte[] updatedFromNull);

            Assert.False(fromNull);
            Assert.Null(updatedFromNull);

            bool fromEmpty = RenderWareModelSectionUtility.TryApplyMaterialColors(
                Array.Empty<byte>(),
                () =>
                {
                    colorCalls++;
                    return Vector3.One;
                },
                _ => (Array.Empty<RWSection>(), TestRwVersion),
                out byte[] updatedFromEmpty);

            Assert.False(fromEmpty);
            Assert.Null(updatedFromEmpty);
            Assert.Equal(0, colorCalls);
        }

        [Fact]
        public void TryApplyMaterialColors_SkipsNullMaterialAndNullStruct_WithoutConsumingColorVectors()
        {
            var validMat1 = new Material_0007(
                materialStruct: new MaterialStruct_0001
                {
                    color = new RenderWareFile.Color(10, 20, 30, 111),
                    isTextured = 0,
                    ambient = 1f,
                    specular = 0f,
                    diffuse = 1f
                },
                texture: null,
                materialExtension: new Extension_0003());

            var nullStructMat = new Material_0007(
                materialStruct: null,
                texture: null,
                materialExtension: new Extension_0003());

            var validMat2 = new Material_0007(
                materialStruct: new MaterialStruct_0001
                {
                    color = new RenderWareFile.Color(40, 50, 60, 222),
                    isTextured = 0,
                    ambient = 1f,
                    specular = 0f,
                    diffuse = 1f
                },
                texture: null,
                materialExtension: new Extension_0003());

            var (clump, rwVersion) = BuildClumpWithMaterials([validMat1, null, nullStructMat, validMat2], exportSafe: true);
            var palette = new Queue<Vector3>([new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0.5f)]);
            int colorCalls = 0;

            bool applied = RenderWareModelSectionUtility.TryApplyMaterialColors(
                Array.Empty<byte>(),
                () =>
                {
                    colorCalls++;
                    return palette.Dequeue();
                },
                _ => ([clump], rwVersion),
                out byte[] updatedBytes);

            Assert.True(applied);
            Assert.NotNull(updatedBytes);
            Assert.Equal(2, colorCalls);
            Assert.Empty(palette);

            Assert.Equal(255, validMat1.materialStruct.color.R);
            Assert.Equal(0, validMat1.materialStruct.color.G);
            Assert.Equal(0, validMat1.materialStruct.color.B);
            Assert.Equal(111, validMat1.materialStruct.color.A);

            Assert.Equal(0, validMat2.materialStruct.color.R);
            Assert.Equal(255, validMat2.materialStruct.color.G);
            Assert.Equal(127, validMat2.materialStruct.color.B);
            Assert.Equal(222, validMat2.materialStruct.color.A);

            var exportedSections = RenderWareModelSectionUtility.ReadSections(updatedBytes, out int _, treatStuffAsByteArray: false);
            var exportedClump = Assert.IsType<Clump_0010>(exportedSections[0]);
            var exportedMaterials = exportedClump.geometryList.geometryList[0].materialList.materialList;
            Assert.Equal(2, exportedMaterials.Length);
            Assert.Equal(111, exportedMaterials[0].materialStruct.color.A);
            Assert.Equal(222, exportedMaterials[1].materialStruct.color.A);
        }

        [Fact]
        public void TryApplyMaterialColors_ReturnsFalseAndNullData_WhenAllMaterialsAreNullOrMissingStruct()
        {
            var nullStructMat = new Material_0007(
                materialStruct: null,
                texture: null,
                materialExtension: new Extension_0003());

            var (clump, rwVersion) = BuildClumpWithMaterials([null, nullStructMat]);
            int colorCalls = 0;

            bool applied = RenderWareModelSectionUtility.TryApplyMaterialColors(
                Array.Empty<byte>(),
                () =>
                {
                    colorCalls++;
                    return Vector3.One;
                },
                _ => ([clump], rwVersion),
                out byte[] updatedBytes);

            Assert.False(applied);
            Assert.Null(updatedBytes);
            Assert.Equal(0, colorCalls);
        }
    }
}
