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

namespace IndustrialParkTest
{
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
    }
}
