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
            public AssetFOG Fog { get; set; }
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

        private static Frame CreateFrame(float tx, float ty, float tz, float m11 = 1f, float m22 = 1f, float m33 = 1f)
        {
            return new Frame
            {
                rotationMatrix = new RenderWareFile.Sections.Matrix3x3
                {
                    M11 = m11,
                    M22 = m22,
                    M33 = m33
                },
                position = new Vertex3(tx, ty, tz)
            };
        }

        [Fact]
        public void CreateMatrix_ValidFrameIndex_ReturnsExpectedTransform()
        {
            var frameList = new FrameList_000E(
                [
                    CreateFrame(1f, 2f, 3f),
                    CreateFrame(10f, 20f, 30f, m11: 2f, m22: 3f, m33: 4f)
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
                [CreateFrame(1f, 2f, 3f), CreateFrame(4f, 5f, 6f)],
                Array.Empty<Extension_0003>());

            Assert.Equal(Matrix.Identity, RenderWareModelFile.CreateMatrix(frameList, frameIndex));
        }

        [Fact]
        public void CreateMatrix_NullOrEmptyFrames_ReturnsIdentity()
        {
            Assert.Equal(Matrix.Identity, RenderWareModelFile.CreateMatrix(null, 0));

            var emptyFrameList = new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>());
            Assert.Equal(Matrix.Identity, RenderWareModelFile.CreateMatrix(emptyFrameList, 0));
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
