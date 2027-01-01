using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using IndustrialPark;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using Xunit;

namespace IndustrialParkTest
{
    public class RendererLookupAndMeshLoadTests
    {
        private sealed class FakeShaderResourceView : ShaderResourceView
        {
            public FakeShaderResourceView(int id) : base(new IntPtr(id))
            {
                GC.SuppressFinalize(this);
            }

            protected override void Dispose(bool disposing)
            {
                NativePointer = IntPtr.Zero;
            }
        }

        private sealed class FakeRenderContext : IRenderContext
        {
            public SharpDevice Device { get; set; }
            public ShaderResourceView WhiteDefault { get; set; }
            public ITextureProvider TextureProvider { get; set; }
            public ISet<SharpMesh> TrackedMeshes { get; } = new HashSet<SharpMesh>();
            public SceneFogState? ActiveFogState { get; set; }
            public SharpMesh Cone { get; set; }
            public SharpMesh Pyramid { get; set; }
            public SharpMesh Torus { get; set; }
            public SharpMesh Cube { get; set; }
            public List<Vector3> ConeVertices { get; set; }
            public List<Triangle> ConeTriangles { get; set; }
            public List<Vector3> PyramidVertices { get; set; }
            public List<Triangle> PyramidTriangles { get; set; }
            public List<Vector3> TorusVertices { get; set; }
            public List<Triangle> TorusTriangles { get; set; }
            public List<Vector3> CubeVertices { get; set; }
            public List<Triangle> CubeTriangles { get; set; }
            public void CalculateTransformation(IRenderableAsset asset) { }
            public void SetupAsset(ISetupableAsset asset) { }
        }

        private static Frame CreateFrame(
            float tx,
            float ty,
            float tz,
            float m11 = 1f,
            float m22 = 1f,
            float m33 = 1f,
            int parentFrame = -1)
        {
            return new Frame
            {
                rotationMatrix = new RenderWareFile.Sections.Matrix3x3
                {
                    M11 = m11,
                    M22 = m22,
                    M33 = m33
                },
                position = new Vertex3(tx, ty, tz),
                parentFrame = parentFrame
            };
        }

        private static Frame CreateFrame(Matrix rotation, Vector3 position, int parentFrame = -1)
        {
            return new Frame
            {
                rotationMatrix = new RenderWareFile.Sections.Matrix3x3
                {
                    M11 = rotation.M11,
                    M12 = rotation.M12,
                    M13 = rotation.M13,
                    M21 = rotation.M21,
                    M22 = rotation.M22,
                    M23 = rotation.M23,
                    M31 = rotation.M31,
                    M32 = rotation.M32,
                    M33 = rotation.M33
                },
                position = new Vertex3(position.X, position.Y, position.Z),
                parentFrame = parentFrame
            };
        }

        private static void AssertMatrixClose(Matrix expected, Matrix actual, float tolerance = 1e-5f)
        {
            Assert.True(MathF.Abs(expected.M11 - actual.M11) <= tolerance, $"M11 expected {expected.M11}, actual {actual.M11}");
            Assert.True(MathF.Abs(expected.M12 - actual.M12) <= tolerance, $"M12 expected {expected.M12}, actual {actual.M12}");
            Assert.True(MathF.Abs(expected.M13 - actual.M13) <= tolerance, $"M13 expected {expected.M13}, actual {actual.M13}");
            Assert.True(MathF.Abs(expected.M14 - actual.M14) <= tolerance, $"M14 expected {expected.M14}, actual {actual.M14}");
            Assert.True(MathF.Abs(expected.M21 - actual.M21) <= tolerance, $"M21 expected {expected.M21}, actual {actual.M21}");
            Assert.True(MathF.Abs(expected.M22 - actual.M22) <= tolerance, $"M22 expected {expected.M22}, actual {actual.M22}");
            Assert.True(MathF.Abs(expected.M23 - actual.M23) <= tolerance, $"M23 expected {expected.M23}, actual {actual.M23}");
            Assert.True(MathF.Abs(expected.M24 - actual.M24) <= tolerance, $"M24 expected {expected.M24}, actual {actual.M24}");
            Assert.True(MathF.Abs(expected.M31 - actual.M31) <= tolerance, $"M31 expected {expected.M31}, actual {actual.M31}");
            Assert.True(MathF.Abs(expected.M32 - actual.M32) <= tolerance, $"M32 expected {expected.M32}, actual {actual.M32}");
            Assert.True(MathF.Abs(expected.M33 - actual.M33) <= tolerance, $"M33 expected {expected.M33}, actual {actual.M33}");
            Assert.True(MathF.Abs(expected.M34 - actual.M34) <= tolerance, $"M34 expected {expected.M34}, actual {actual.M34}");
            Assert.True(MathF.Abs(expected.M41 - actual.M41) <= tolerance, $"M41 expected {expected.M41}, actual {actual.M41}");
            Assert.True(MathF.Abs(expected.M42 - actual.M42) <= tolerance, $"M42 expected {expected.M42}, actual {actual.M42}");
            Assert.True(MathF.Abs(expected.M43 - actual.M43) <= tolerance, $"M43 expected {expected.M43}, actual {actual.M43}");
            Assert.True(MathF.Abs(expected.M44 - actual.M44) <= tolerance, $"M44 expected {expected.M44}, actual {actual.M44}");
        }

        private static void AssertVector3Close(Vector3 expected, Vector3 actual, float tolerance = 1e-5f)
        {
            Assert.True(MathF.Abs(expected.X - actual.X) <= tolerance, $"X expected {expected.X}, actual {actual.X}");
            Assert.True(MathF.Abs(expected.Y - actual.Y) <= tolerance, $"Y expected {expected.Y}, actual {actual.Y}");
            Assert.True(MathF.Abs(expected.Z - actual.Z) <= tolerance, $"Z expected {expected.Z}, actual {actual.Z}");
        }

        [Fact]
        public void CreateMatrix_ValidFrameIndex_ReturnsExpectedTransform()
        {
            var frameList = new FrameList_000E(
                [
                    CreateFrame(1f, 2f, 3f, parentFrame: -1),
                    CreateFrame(10f, 20f, 30f, m11: 2f, m22: 3f, m33: 4f, parentFrame: -1)
                ],
                Array.Empty<Extension_0003>());

            Matrix first = RenderWareModelFile.CreateMatrix(frameList, 0);
            Assert.Equal(Matrix.Translation(1f, 2f, 3f), first);

            Matrix second = RenderWareModelFile.CreateMatrix(frameList, 1);
            Matrix expectedSecond = Matrix.Scaling(2f, 3f, 4f) * Matrix.Translation(10f, 20f, 30f);
            Assert.Equal(expectedSecond, second);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(-100)]
        [InlineData(2)]
        [InlineData(99)]
        public void CreateMatrix_OutOfRangeFrameIndex_ReturnsIdentity(int frameIndex)
        {
            var frameList = new FrameList_000E(
                [CreateFrame(1f, 2f, 3f, parentFrame: -1), CreateFrame(4f, 5f, 6f, parentFrame: -1)],
                Array.Empty<Extension_0003>());

            Assert.Equal(Matrix.Identity, RenderWareModelFile.CreateMatrix(frameList, frameIndex));
        }

        [Fact]
        public void CreateMatrix_NullOrEmptyFrames_ReturnsIdentity()
        {
            Assert.Equal(Matrix.Identity, RenderWareModelFile.CreateMatrix(null, 0));

            var emptyFrameList = new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>());
            Assert.Equal(Matrix.Identity, RenderWareModelFile.CreateMatrix(emptyFrameList, 0));

            var nullEntryFrameList = new FrameList_000E([null], Array.Empty<Extension_0003>());
            Assert.Equal(Matrix.Identity, RenderWareModelFile.CreateMatrix(nullEntryFrameList, 0));
        }

        [Fact]
        public void CreateMatrix_MultiLevelRotationAndTranslationChain_ComposesInRowVectorOrder()
        {
            Matrix rootRot = Matrix.RotationY(MathUtil.PiOverTwo);
            Vector3 rootPos = new(10f, 0f, 0f);
            Matrix parentRot = Matrix.RotationZ(MathUtil.PiOverTwo);
            Vector3 parentPos = new(0f, 0f, 5f);
            Matrix childRot = Matrix.RotationX(MathUtil.PiOverTwo);
            Vector3 childPos = new(2f, 0f, 0f);

            var frameList = new FrameList_000E(
                [
                    CreateFrame(rootRot, rootPos, parentFrame: -1),
                    CreateFrame(parentRot, parentPos, parentFrame: 0),
                    CreateFrame(childRot, childPos, parentFrame: 1)
                ],
                Array.Empty<Extension_0003>());

            Matrix rootLocal = rootRot * Matrix.Translation(rootPos);
            Matrix parentLocal = parentRot * Matrix.Translation(parentPos);
            Matrix childLocal = childRot * Matrix.Translation(childPos);

            Matrix actualRoot = RenderWareModelFile.CreateMatrix(frameList, 0);
            Matrix actualParent = RenderWareModelFile.CreateMatrix(frameList, 1);
            Matrix actualChild = RenderWareModelFile.CreateMatrix(frameList, 2);

            AssertMatrixClose(rootLocal, actualRoot);
            AssertMatrixClose(parentLocal * rootLocal, actualParent);
            AssertMatrixClose(childLocal * parentLocal * rootLocal, actualChild);

            // Rotating parent by 90 deg around Y rotates child offset (0, 0, 5) into world space
            Vector3 parentOriginWorld = Vector3.TransformCoordinate(Vector3.Zero, actualParent);
            Vector3 expectedParentOrigin = Vector3.TransformCoordinate(parentPos, rootLocal);
            AssertVector3Close(expectedParentOrigin, parentOriginWorld);

            // Verify child local point undergoes child -> parent -> root in row-vector order
            Vector3 sampleLocal = new(1f, 3f, -2f);
            Vector3 expectedWorld = Vector3.TransformCoordinate(
                Vector3.TransformCoordinate(
                    Vector3.TransformCoordinate(sampleLocal, childLocal),
                    parentLocal),
                rootLocal);
            Vector3 actualWorld = Vector3.TransformCoordinate(sampleLocal, actualChild);
            AssertVector3Close(expectedWorld, actualWorld);
        }

        [Fact]
        public void CreateMatrix_CyclesAndInvalidParentLinks_TerminateCleanlyWithoutDuplicateMultiplications()
        {
            // Self-cycle: frame 0 -> frame 0
            var selfCycle = new FrameList_000E(
                [CreateFrame(3f, 4f, 5f, parentFrame: 0)],
                Array.Empty<Extension_0003>());
            Assert.Equal(Matrix.Translation(3f, 4f, 5f), RenderWareModelFile.CreateMatrix(selfCycle, 0));

            // Two-node cycle: frame 0 -> frame 1 -> frame 0
            var twoNodeCycle = new FrameList_000E(
                [
                    CreateFrame(1f, 0f, 0f, parentFrame: 1),
                    CreateFrame(0f, 2f, 0f, parentFrame: 0)
                ],
                Array.Empty<Extension_0003>());
            Assert.Equal(
                Matrix.Translation(1f, 0f, 0f) * Matrix.Translation(0f, 2f, 0f),
                RenderWareModelFile.CreateMatrix(twoNodeCycle, 0));

            // Multi-node lasso cycle: frame 2 -> frame 1 -> frame 0 -> frame 1
            var lassoCycle = new FrameList_000E(
                [
                    CreateFrame(10f, 0f, 0f, parentFrame: 1),
                    CreateFrame(0f, 20f, 0f, parentFrame: 0),
                    CreateFrame(0f, 0f, 30f, parentFrame: 1)
                ],
                Array.Empty<Extension_0003>());
            Assert.Equal(
                Matrix.Translation(0f, 0f, 30f) * Matrix.Translation(0f, 20f, 0f) * Matrix.Translation(10f, 0f, 0f),
                RenderWareModelFile.CreateMatrix(lassoCycle, 2));

            // Negative parent (< -1), out-of-bounds parent, and null parent
            var invalidParents = new FrameList_000E(
                [
                    CreateFrame(1f, 2f, 3f, parentFrame: -42),
                    CreateFrame(4f, 5f, 6f, parentFrame: 99),
                    null,
                    CreateFrame(7f, 8f, 9f, parentFrame: 2)
                ],
                Array.Empty<Extension_0003>());
            Assert.Equal(Matrix.Translation(1f, 2f, 3f), RenderWareModelFile.CreateMatrix(invalidParents, 0));
            Assert.Equal(Matrix.Translation(4f, 5f, 6f), RenderWareModelFile.CreateMatrix(invalidParents, 1));
            Assert.Equal(Matrix.Translation(7f, 8f, 9f), RenderWareModelFile.CreateMatrix(invalidParents, 3));
        }

        [Fact]
        public void CreateMatrix_DeepFrameChainExceedingStackBitset_ComposesIteratively()
        {
            const int frameCount = 4105; // > 4096 (64 ulong words) to exercise heap fallback without recursion
            var frames = new Frame[frameCount];
            for (int i = 0; i < frameCount; i++)
                frames[i] = CreateFrame(1f, 0f, 0f, parentFrame: i - 1);

            var frameList = new FrameList_000E(frames, Array.Empty<Extension_0003>());
            Matrix result = RenderWareModelFile.CreateMatrix(frameList, frameCount - 1);

            AssertMatrixClose(Matrix.Translation(frameCount, 0f, 0f), result);
        }

        [Fact]
        public void RenderWareGeometryBuilder_HierarchicalClump_ComposesVertexListGAndAtomicBoundsHeadless()
        {
            Matrix rootRot = Matrix.RotationY(MathUtil.PiOverTwo);
            Vector3 rootPos = new(10f, 0f, 0f);
            Vector3 childPos = new(0f, 2f, 5f);

            var frameList = new FrameList_000E(
                [
                    CreateFrame(rootRot, rootPos, parentFrame: -1),
                    CreateFrame(Matrix.Identity, childPos, parentFrame: 0)
                ],
                [new Extension_0003(), new Extension_0003()]);

            Vertex3[] localVerts =
            [
                new Vertex3(0f, 0f, 0f),
                new Vertex3(1f, 0f, 0f),
                new Vertex3(0f, 3f, 0f)
            ];

            var material = new Material_0007(
                materialStruct: new MaterialStruct_0001
                {
                    color = new RenderWareFile.Color(255, 255, 255, 255),
                    ambient = 1f,
                    specular = 1f,
                    diffuse = 1f
                },
                texture: null,
                materialExtension: new Extension_0003());

            var geometry = new Geometry_000F(
                materialList: new MaterialList_0008([material]),
                geometryStruct: new GeometryStruct_0001
                {
                    geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                    numTriangles = 1,
                    numVertices = localVerts.Length,
                    numMorphTargets = 1,
                    triangles = [new Triangle(0, 0, 1, 2)],
                    morphTargets = [new MorphTarget { hasVertices = 1, vertices = localVerts }]
                },
                geometryExtension: new Extension_0003());

            var clump = new Clump_0010(
                frameList: frameList,
                geometryList: new GeometryList_001A([geometry]),
                atomicList:
                [
                    new Atomic_0014
                    {
                        atomicStruct = new AtomicStruct_0001(frameIndex: 1, geometryIndex: 0, AtomicFlags.CollisionTestAndRender),
                        atomicExtension = new Extension_0003()
                    }
                ],
                clumpExtension: new Extension_0003());

            Matrix expectedTransform = Matrix.Translation(childPos) * (rootRot * Matrix.Translation(rootPos));

            using var model = new RenderWareModelFile(device: null, [clump]);

            Assert.Equal(3, model.vertexListG.Count);
            Vector3 expectedMin = new(float.PositiveInfinity);
            Vector3 expectedMax = new(float.NegativeInfinity);
            for (int i = 0; i < localVerts.Length; i++)
            {
                Vector3 expected = Vector3.TransformCoordinate(new Vector3(localVerts[i].X, localVerts[i].Y, localVerts[i].Z), expectedTransform);
                AssertVector3Close(expected, model.vertexListG[i]);
                expectedMin = Vector3.Min(expectedMin, expected);
                expectedMax = Vector3.Max(expectedMax, expected);
            }

            var bounds = Assert.Single(model.atomicBounds);
            Assert.True(bounds.HasGeometry);
            Assert.Equal(0, bounds.TriangleStart);
            Assert.Equal(1, bounds.TriangleCount);
            AssertVector3Close(expectedMin, bounds.BoundingBox.Minimum);
            AssertVector3Close(expectedMax, bounds.BoundingBox.Maximum);
        }

        [Fact]
        public void AssimpClumpSceneBuilder_HierarchicalClump_ComposesVerticesAndNormalsWithWorldTransform()
        {
            Matrix rootRot = Matrix.RotationY(MathUtil.PiOverTwo);
            Vector3 rootPos = new(10f, 0f, 0f);
            Matrix childRot = Matrix.RotationZ(MathUtil.PiOverTwo);
            Vector3 childPos = new(0f, 0f, 5f);
            Matrix worldTransform = Matrix.RotationX(MathUtil.PiOverTwo) * Matrix.Translation(0f, 100f, 0f);

            var frameList = new FrameList_000E(
                [
                    CreateFrame(rootRot, rootPos, parentFrame: -1),
                    CreateFrame(childRot, childPos, parentFrame: 0)
                ],
                [new Extension_0003(), new Extension_0003()]);

            Vertex3[] localVerts =
            [
                new Vertex3(0f, 0f, 0f),
                new Vertex3(2f, 0f, 0f),
                new Vertex3(0f, 1f, 0f)
            ];
            Vertex3[] localNormals =
            [
                new Vertex3(1f, 0f, 0f),
                new Vertex3(0f, 1f, 0f),
                new Vertex3(0f, 0f, 1f)
            ];

            var material = new Material_0007(
                materialStruct: new MaterialStruct_0001
                {
                    color = new RenderWareFile.Color(255, 255, 255, 255),
                    ambient = 1f,
                    specular = 1f,
                    diffuse = 1f
                },
                texture: null,
                materialExtension: new Extension_0003());

            var geometry = new Geometry_000F(
                materialList: new MaterialList_0008([material]),
                geometryStruct: new GeometryStruct_0001
                {
                    geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYNORMALS,
                    numTriangles = 1,
                    numVertices = localVerts.Length,
                    numMorphTargets = 1,
                    triangles = [new Triangle(0, 0, 1, 2)],
                    morphTargets =
                    [
                        new MorphTarget
                        {
                            hasVertices = 1,
                            hasNormals = 1,
                            vertices = localVerts,
                            normals = localNormals
                        }
                    ]
                },
                geometryExtension: new Extension_0003());

            var clump = new Clump_0010(
                frameList: frameList,
                geometryList: new GeometryList_001A([geometry]),
                atomicList:
                [
                    new Atomic_0014
                    {
                        atomicStruct = new AtomicStruct_0001(frameIndex: 1, geometryIndex: 0, AtomicFlags.CollisionTestAndRender),
                        atomicExtension = new Extension_0003()
                    }
                ],
                clumpExtension: new Extension_0003());

            var scene = new Assimp.Scene();
            IndustrialPark.Models.AssimpClumpSceneBuilder.ClumpToScene(scene, clump, ".png", worldTransform);

            Assimp.Mesh mesh = Assert.Single(scene.Meshes);
            Assert.Equal(3, mesh.VertexCount);
            Assert.Equal(3, mesh.Normals.Count);

            Matrix composedFrameTransform = (childRot * Matrix.Translation(childPos)) * (rootRot * Matrix.Translation(rootPos));
            Matrix expectedCombined = composedFrameTransform * worldTransform;

            for (int i = 0; i < localVerts.Length; i++)
            {
                Vector3 expectedPos = Vector3.TransformCoordinate(new Vector3(localVerts[i].X, localVerts[i].Y, localVerts[i].Z), expectedCombined);
                System.Numerics.Vector3 actualPos = mesh.Vertices[i];
                AssertVector3Close(expectedPos, new Vector3(actualPos.X, actualPos.Y, actualPos.Z));

                Vector3 expectedNormal = Vector3.TransformNormal(new Vector3(localNormals[i].X, localNormals[i].Y, localNormals[i].Z), expectedCombined);
                expectedNormal.Normalize();
                System.Numerics.Vector3 actualNormal = mesh.Normals[i];
                AssertVector3Close(expectedNormal, new Vector3(actualNormal.X, actualNormal.Y, actualNormal.Z));
            }
        }

        [Fact]
        public void GetIndicesFromTriangles_ReturnsEmptyForNullOrEmpty()
        {
            Assert.Empty(RenderWareModelFile.GetIndicesFromTriangles(null));
            Assert.Empty(RenderWareModelFile.GetIndicesFromTriangles(new List<Triangle>()));
        }

        [Fact]
        public void GetIndicesFromTriangles_FlattensVerticesInOrder()
        {
            var triangles = new List<Triangle>
            {
                new(0, 1, 2, 3),
                new(1, 10, 20, 30),
                new(0, 4, 5, 6)
            };

            int[] indices = RenderWareModelFile.GetIndicesFromTriangles(triangles);

            Assert.Equal(new[] { 1, 2, 3, 10, 20, 30, 4, 5, 6 }, indices);
        }

        [Fact]
        public void GroupTrianglesByMaterial_PreservesOrderAndSkipsOutOfRange()
        {
            Triangle[] triangles =
            [
                new(2, 0, 1, 2),
                new(0, 3, 4, 5),
                new(5, 6, 7, 8),
                new(2, 9, 10, 11),
                new(0, 12, 13, 14)
            ];

            List<Triangle>[] grouped = RenderWareModelFile.GroupTrianglesByMaterial(triangles, 3);

            Assert.Equal(3, grouped.Length);
            Assert.Equal(new[] { new Triangle(0, 3, 4, 5), new Triangle(0, 12, 13, 14) }, grouped[0]);
            Assert.Null(grouped[1]);
            Assert.Equal(new[] { new Triangle(2, 0, 1, 2), new Triangle(2, 9, 10, 11) }, grouped[2]);
        }

        [Fact]
        public void GroupBinMeshesByMaterial_PreservesOrderAndSkipsOutOfRange()
        {
            BinMesh[] binMeshes =
            [
                new() { materialIndex = 1, indexCount = 3, vertexIndices = [1, 2, 3] },
                new() { materialIndex = -1, indexCount = 3, vertexIndices = [99, 98, 97] },
                new() { materialIndex = 0, indexCount = 3, vertexIndices = [4, 5, 6] },
                new() { materialIndex = 3, indexCount = 3, vertexIndices = [50, 51, 52] },
                new() { materialIndex = 1, indexCount = 3, vertexIndices = [7, 8, 9] }
            ];

            List<BinMesh>[] grouped = RenderWareModelFile.GroupBinMeshesByMaterial(binMeshes, 2);

            Assert.Equal(2, grouped.Length);
            Assert.Single(grouped[0]);
            Assert.Equal(new[] { 4, 5, 6 }, grouped[0][0].vertexIndices);
            Assert.Equal(2, grouped[1].Count);
            Assert.Equal(new[] { 1, 2, 3 }, grouped[1][0].vertexIndices);
            Assert.Equal(new[] { 7, 8, 9 }, grouped[1][1].vertexIndices);
        }

        [Fact]
        public void TextureManager_HashIndexLookupHandlesCollisionsReplacementsAndRemovals()
        {
            var manager = new TextureManager();
            using var lowerTex = new FakeShaderResourceView(101);
            using var lowerTexReplacement = new FakeShaderResourceView(102);
            using var upperTex = new FakeShaderResourceView(103);

            const string lowerName = "crate_diffuse";
            const string upperName = "CRATE_DIFFUSE";
            uint sharedHash = EvilHop.Common.BKDRHash.Calculate(lowerName);
            Assert.Equal(sharedHash, EvilHop.Common.BKDRHash.Calculate(upperName));

            manager.ReplaceTexture(lowerName, lowerTex);
            Assert.Same(lowerTex, manager.GetTextureFromDictionary(sharedHash));

            manager.ReplaceTexture(lowerName, lowerTexReplacement);
            Assert.Same(lowerTexReplacement, manager.GetTextureFromDictionary(sharedHash));
            Assert.True(lowerTex.IsDisposed);

            manager.ReplaceTexture(upperName, upperTex);
            Assert.Same(lowerTexReplacement, manager.GetTextureFromDictionary(sharedHash));

            manager.DisposeTexture(lowerName);
            Assert.Same(upperTex, manager.GetTextureFromDictionary(sharedHash));

            manager.DisposeTexture(upperName);
            Assert.False(manager.TryGetTexture(sharedHash, out _));
            Assert.Null(manager.GetTextureFromDictionary(sharedHash));
        }

        [Fact]
        public void TextureManager_HashIndexSkipsDisposedTexturesAndClearsOnDisposeTextures()
        {
            var manager = new TextureManager();
            using var firstTex = new FakeShaderResourceView(201);
            using var secondTex = new FakeShaderResourceView(202);

            const string firstName = "ui_icon";
            const string secondName = "UI_ICON";
            uint sharedHash = EvilHop.Common.BKDRHash.Calculate(firstName);
            Assert.Equal(sharedHash, EvilHop.Common.BKDRHash.Calculate(secondName));

            manager.ReplaceTexture(firstName, firstTex);
            manager.ReplaceTexture(secondName, secondTex);

            firstTex.Dispose();
            Assert.Same(secondTex, manager.GetTextureFromDictionary(sharedHash));

            manager.DisposeTextures();
            Assert.True(secondTex.IsDisposed);
            Assert.False(manager.TryGetTexture(sharedHash, out _));
            Assert.Null(manager.GetTextureFromDictionary(sharedHash));
        }

        [Fact]
        public void AppendGameCubeTriangleStrip_PreservesWindingForEvenAndOddStripLengths()
        {
            // Strip 1: odd length (3 vertices -> 1 triangle: (A, B, C))
            Vector3[] strip1 = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)];
            // Strip 2: even length (4 vertices -> 2 triangles: (D, E, F) and (F, E, G))
            Vector3[] strip2 = [new(10, 0, 0), new(11, 0, 0), new(10, 1, 0), new(11, 1, 0)];
            // Strip 3: odd length (3 vertices -> 1 triangle: (H, I, J))
            Vector3[] strip3 = [new(20, 0, 0), new(21, 0, 0), new(20, 1, 0)];

            var stitched = new List<Vector3>();
            RenderWareModelFile.AppendGameCubeTriangleStrip(stitched, 0, strip1);
            // Odd count (3) before strip2 requires 3 bridge vertices: [last, last, first]
            RenderWareModelFile.AppendGameCubeTriangleStrip(stitched, 0, strip2);
            Assert.Equal(3 + 3 + 4, stitched.Count);
            // Even count (10) before strip3 requires 2 bridge vertices: [last, first]
            RenderWareModelFile.AppendGameCubeTriangleStrip(stitched, 0, strip3);
            Assert.Equal(10 + 2 + 3, stitched.Count);

            var expectedTriangles = new List<(Vector3, Vector3, Vector3)>();
            foreach (var strip in new[] { strip1, strip2, strip3 })
            {
                var tris = new List<PickingTriangle>();
                RenderWareModelFile.AppendNonDegenerateStripTriangles(tris, strip, 0, strip.Length);
                foreach (var t in tris)
                    expectedTriangles.Add((strip[t.Vertex1], strip[t.Vertex2], strip[t.Vertex3]));
            }

            var actualTriangles = new List<PickingTriangle>();
            RenderWareModelFile.AppendNonDegenerateStripTriangles(actualTriangles, stitched, 0, stitched.Count);

            Assert.Equal(expectedTriangles.Count, actualTriangles.Count);
            for (int i = 0; i < expectedTriangles.Count; i++)
            {
                var tri = actualTriangles[i];
                var actual = (stitched[tri.Vertex1], stitched[tri.Vertex2], stitched[tri.Vertex3]);
                Assert.Equal(expectedTriangles[i], actual);
            }
        }

        [Fact]
        public void AppendNonDegenerateStripTriangles_FiltersBridgeTrianglesAndAppliesOffset()
        {
            Vector3 p0 = new(0, 0, 0);
            Vector3 p1 = new(1, 0, 0);
            Vector3 p2 = new(0, 1, 0);
            Vector3 p3 = new(5, 0, 0);
            Vector3 p4 = new(6, 0, 0);
            Vector3 p5 = new(5, 1, 0);

            var positions = new List<Vector3> { new(99, 99, 99), new(98, 98, 98) };
            int subsetStart = positions.Count;
            RenderWareModelFile.AppendGameCubeTriangleStrip(positions, subsetStart, [p0, p1, p2]);
            RenderWareModelFile.AppendGameCubeTriangleStrip(positions, subsetStart, [p3, p4, p5]);

            var triangles = new List<PickingTriangle>();
            RenderWareModelFile.AppendNonDegenerateStripTriangles(
                triangles,
                positions,
                subsetStart,
                positions.Count - subsetStart,
                indexOffset: 10,
                materialIndex: 2);

            Assert.Equal(2, triangles.Count);
            Assert.Equal(new PickingTriangle(2, 12, 13, 14), triangles[0]);
            // After 3 vertices + 3 bridge vertices, second strip starts at subsetStart + 6 = 8
            Assert.Equal(new PickingTriangle(2, 18, 19, 20), triangles[1]);
        }

        [Fact]
        public void TextureManager_SecondarySrvs_RefreshAcrossReplaceBatchAndReapply()
        {
            var renderContext = new FakeRenderContext();
            var manager = new TextureManager(renderContext, () => []);
            using var lightmapV1 = new FakeShaderResourceView(301);
            using var lightmapV2 = new FakeShaderResourceView(302);
            using var dualV1 = new FakeShaderResourceView(303);
            using var dualV2 = new FakeShaderResourceView(304);
            using var jspDualV1 = new FakeShaderResourceView(305);
            using var jspDualV2 = new FakeShaderResourceView(306);

            var dualEffect = new MaterialEffectDualTextures();
            dualEffect.Texture.DiffuseTextureName = "detail_tex";
            var jspDualEffect = new MaterialEffectDualTextures();
            jspDualEffect.Texture.DiffuseTextureName = "jsp_detail_tex";

            var subset = new SharpSubSet(0, 3, null, Vector4.One, "base_tex")
            {
                LightmapName = "lm_tex",
                DualTextureEffect = dualEffect,
                JspDualTextureEffect = jspDualEffect
            };

            var mesh = (SharpMesh)RuntimeHelpers.GetUninitializedObject(typeof(SharpMesh));
            typeof(SharpMesh)
                .GetProperty(nameof(SharpMesh.SubSets), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
                .SetValue(mesh, new List<SharpSubSet> { subset });

            renderContext.TrackedMeshes.Add(mesh);
            try
            {
                // Direct ReplaceTexture resolves missing secondary SRVs
                manager.ReplaceTexture("lm_tex", lightmapV1);
                manager.ReplaceTexture("detail_tex", dualV1);
                manager.ReplaceTexture("jsp_detail_tex", jspDualV1);
                Assert.Same(lightmapV1, subset.Lightmap);
                Assert.Same(dualV1, subset.DualTextureMap);
                Assert.Same(jspDualV1, subset.JspDualTextureMap);

                // Batched updates defer until EndTextureUpdates and replace cached secondary SRVs
                manager.BeginTextureUpdates();
                manager.ReplaceTexture("lm_tex", lightmapV2);
                manager.ReplaceTexture("detail_tex", dualV2);
                manager.ReplaceTexture("jsp_detail_tex", jspDualV2);
                Assert.Same(lightmapV1, subset.Lightmap);
                Assert.Same(dualV1, subset.DualTextureMap);
                Assert.Same(jspDualV1, subset.JspDualTextureMap);

                manager.EndTextureUpdates();
                Assert.Same(lightmapV2, subset.Lightmap);
                Assert.Same(dualV2, subset.DualTextureMap);
                Assert.Same(jspDualV2, subset.JspDualTextureMap);
                Assert.True(lightmapV1.IsDisposed);
                Assert.True(dualV1.IsDisposed);
                Assert.True(jspDualV1.IsDisposed);

                // Disposing textures and calling ReapplyTextures clears removed secondary SRVs
                manager.DisposeTexture("lm_tex");
                manager.DisposeTexture("detail_tex");
                manager.DisposeTexture("jsp_detail_tex");
                manager.ReapplyTextures();
                Assert.Null(subset.Lightmap);
                Assert.Null(subset.DualTextureMap);
                Assert.Null(subset.JspDualTextureMap);
            }
            finally
            {
                renderContext.TrackedMeshes.Remove(mesh);
            }
        }

        [Fact]
        public void TextureManager_IsSelected_FastPathsEmptySetAndMatchesSelectedNames()
        {
            var manager = new TextureManager();
            Assert.False(manager.IsSelected("crate"));
            Assert.False(manager.IsSelected(null));

            manager.SelectedTextures.Add("crate");
            Assert.True(manager.IsSelected("crate"));
            Assert.False(manager.IsSelected("other"));
        }
    }
}
