using System;
using System.Collections.Generic;
using HipHopFile;
using IndustrialPark;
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
            uint sharedHash = Functions.BKDRHash(lowerName);
            Assert.Equal(sharedHash, Functions.BKDRHash(upperName));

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
            uint sharedHash = Functions.BKDRHash(firstName);
            Assert.Equal(sharedHash, Functions.BKDRHash(secondName));

            manager.ReplaceTexture(firstName, firstTex);
            manager.ReplaceTexture(secondName, secondTex);

            firstTex.Dispose();
            Assert.Same(secondTex, manager.GetTextureFromDictionary(sharedHash));

            manager.DisposeTextures();
            Assert.True(secondTex.IsDisposed);
            Assert.False(manager.TryGetTexture(sharedHash, out _));
            Assert.Null(manager.GetTextureFromDictionary(sharedHash));
        }
    }
}
