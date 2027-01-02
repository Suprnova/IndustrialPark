using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

public partial class RenderWareModelFile : IDisposable
{
    private const string DefaultTexture = "default";
    public bool isNativeData = false;

    public static bool dontDrawInvisible = false;

    public readonly record struct AtomicBounds(BoundingBox BoundingBox, int TriangleStart, int TriangleCount, bool HasGeometry);

    public List<SharpMesh> meshList;
    public List<AtomicBounds> atomicBounds;

    private BoundingBox _cachedLocalBounds;
    private bool _cachedHasGeometry;
    private bool _localBoundsValid;
    private int _cachedVertexCount;
    private BoundingBox _atomicUnionBounds;
    private bool _hasAtomicUnionBounds;
    private int _atomicUnionVertexCount;
    private bool _atomicUnionIncomplete;

    internal int LocalBoundsComputeCount { get; private set; }

    private void InvalidateLocalBoundsCache()
    {
        _cachedLocalBounds = default;
        _cachedHasGeometry = false;
        _localBoundsValid = false;
        _cachedVertexCount = 0;
        _atomicUnionBounds = default;
        _hasAtomicUnionBounds = false;
        _atomicUnionVertexCount = 0;
        _atomicUnionIncomplete = false;
    }

    internal void AddToMeshList(SharpMesh mesh, AtomicBounds bounds = default)
    {
        meshList.Add(mesh);
        atomicBounds.Add(bounds);
        if (mesh != null)
            meshRegistry?.Add(mesh);

        if (bounds.HasGeometry)
        {
            if (_hasAtomicUnionBounds)
            {
                _atomicUnionBounds = BoundingBox.Merge(_atomicUnionBounds, bounds.BoundingBox);
            }
            else if (_localBoundsValid && _cachedVertexCount > 0)
            {
                _atomicUnionIncomplete = true;
            }
            else
            {
                _atomicUnionBounds = bounds.BoundingBox;
                _hasAtomicUnionBounds = true;
            }

            _atomicUnionVertexCount = vertexListG?.Count ?? 0;
            _localBoundsValid = false;
        }
    }

    public static AtomicBounds ComputeAtomicBounds(
        IReadOnlyList<Vector3> vertices,
        int vertexStart,
        int vertexCount,
        int triangleStart,
        int triangleCount)
    {
        BoundingBox box = BoundingBoxMath.ComputeBoundingBox(vertices, vertexStart, vertexCount, out bool hasGeometry);
        return new AtomicBounds(box, triangleStart, triangleCount, hasGeometry);
    }

    public BoundingBox ComputeBoundingBox()
    {
        TryComputeBoundingBox(out BoundingBox box);
        return box;
    }

    internal bool TryComputeBoundingBox(out BoundingBox localBox)
    {
        int currentVertexCount = vertexListG?.Count ?? 0;
        if (_localBoundsValid && _cachedVertexCount == currentVertexCount)
        {
            localBox = _cachedLocalBounds;
            return _cachedHasGeometry;
        }

        LocalBoundsComputeCount++;

        if (_hasAtomicUnionBounds && !_atomicUnionIncomplete && _atomicUnionVertexCount == currentVertexCount)
        {
            _cachedLocalBounds = _atomicUnionBounds;
            _cachedHasGeometry = true;
        }
        else
        {
            _cachedLocalBounds = BoundingBoxMath.ComputeBoundingBox(vertexListG, 0, currentVertexCount, out bool hasGeometry);
            _cachedHasGeometry = hasGeometry;
        }

        _cachedVertexCount = currentVertexCount;
        _localBoundsValid = true;
        localBox = _cachedLocalBounds;
        return _cachedHasGeometry;
    }

    public uint vertexAmount;
    public uint triangleAmount;

    public List<Vector3> vertexListG;
    public List<PickingTriangle> triangleList;
    private readonly ITextureProvider textureProvider;
    private readonly ISet<SharpMesh> meshRegistry;
    private readonly RenderWareGeometryBuilder geometryBuilder;
    public int highlightAtomic = -1;

    public RenderWareModelFile(
        SharpDevice device,
        RWSection[] rwSectionArray,
        ITextureProvider textureProvider = null,
        ISet<SharpMesh> meshRegistry = null)
        : this(device, rwSectionArray, textureProvider, meshRegistry, onBuild: null)
    {
    }

    internal RenderWareModelFile(
        SharpDevice device,
        RWSection[] rwSectionArray,
        ITextureProvider textureProvider,
        ISet<SharpMesh> meshRegistry,
        Action<RenderWareModelFile> onBuild)
    {
        this.textureProvider = textureProvider ?? device?.TextureProvider;
        this.meshRegistry = meshRegistry ?? device?.MeshRegistry;
        meshList = new List<SharpMesh>();
        atomicBounds = new List<AtomicBounds>();

        vertexListG = new List<Vector3>();
        triangleList = new List<PickingTriangle>();

        geometryBuilder = new RenderWareGeometryBuilder(this, this.textureProvider);
        try
        {
            if (onBuild != null)
                onBuild(this);
            else
                geometryBuilder.Build(device, rwSectionArray);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static Matrix CreateLocalMatrix(Frame frame) =>
        new Matrix(
            frame.rotationMatrix.M11, frame.rotationMatrix.M12, frame.rotationMatrix.M13, 0f,
            frame.rotationMatrix.M21, frame.rotationMatrix.M22, frame.rotationMatrix.M23, 0f,
            frame.rotationMatrix.M31, frame.rotationMatrix.M32, frame.rotationMatrix.M33, 0f,
            frame.position.X, frame.position.Y, frame.position.Z, 1f);

    public static Matrix CreateMatrix(FrameList_000E frameList, int frameIndex)
    {
        Frame[] frames = frameList?.frameListStruct?.frames;
        if (frames == null || (uint)frameIndex >= (uint)frames.Length)
            return Matrix.Identity;

        Frame cf = frames[frameIndex];
        if (cf == null)
            return Matrix.Identity;

        Matrix transform = CreateLocalMatrix(cf);
        int currentIndex = cf.parentFrame;
        if ((uint)currentIndex >= (uint)frames.Length || currentIndex == frameIndex)
            return transform;

        const int StackVisitedWords = 64; // 4096 frames on stack
        int wordCount = (frames.Length + 63) >> 6;
        Span<ulong> visited = wordCount <= StackVisitedWords
            ? stackalloc ulong[wordCount]
            : new ulong[wordCount];
        visited.Clear();
        visited[frameIndex >> 6] |= 1UL << (frameIndex & 63);

        while ((uint)currentIndex < (uint)frames.Length)
        {
            int wordIndex = currentIndex >> 6;
            ulong mask = 1UL << (currentIndex & 63);
            if ((visited[wordIndex] & mask) != 0)
                break;

            Frame parent = frames[currentIndex];
            if (parent == null)
                break;

            visited[wordIndex] |= mask;
            transform *= CreateLocalMatrix(parent);
            currentIndex = parent.parentFrame;
        }

        return transform;
    }

    public void AddPS2NativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> MaterialStream, Matrix transformMatrix, NativeDataPS2 nativeps2, RWSection geo) =>
        (geometryBuilder ?? new RenderWareGeometryBuilder(this, textureProvider))
            .AddPS2NativeData(device, extension, MaterialStream, transformMatrix, nativeps2, geo);

    public void AddGameCubeNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> MaterialStream, Matrix transformMatrix, NativeDataGC n, RWSection geo) =>
        (geometryBuilder ?? new RenderWareGeometryBuilder(this, textureProvider))
            .AddGameCubeNativeData(device, extension, MaterialStream, transformMatrix, n, geo);

    internal static void AppendGameCubeTriangleStrip<TVertex>(List<TVertex> target, int subsetStartIndex, IReadOnlyList<TVertex> strip) =>
        RenderWareGeometryBuilder.AppendGameCubeTriangleStrip(target, subsetStartIndex, strip);

    internal static void AppendNonDegenerateStripTriangles(
        List<PickingTriangle> target,
        IReadOnlyList<Vector3> positions,
        int startIndex,
        int vertexCount,
        int indexOffset = 0,
        int materialIndex = 0) =>
        RenderWareGeometryBuilder.AppendNonDegenerateStripTriangles(target, positions, startIndex, vertexCount, indexOffset, materialIndex);

    internal static string GetJspLightmapName(Material_0007 material, bool hasLightmapCoordinates) =>
        RenderWareGeometryBuilder.GetJspLightmapName(material, hasLightmapCoordinates);

    internal static (MaterialEffectDualTextures Model, MaterialEffectDualTextures Jsp) GetDualTextureEffects(Material_0007 material) =>
        RenderWareGeometryBuilder.GetDualTextureEffects(material);

    public static SharpDevice.SamplerSettings ResolveSamplerSettings(ShaderResourceView texture) =>
        texture?.Tag is SharpDevice.SamplerSettings settings
            ? settings
            : new SharpDevice.SamplerSettings(
                SharpDX.Direct3D11.TextureAddressMode.Wrap,
                SharpDX.Direct3D11.TextureAddressMode.Wrap);

    public void Dispose()
    {
        if (meshList == null)
        {
            InvalidateLocalBoundsCache();
            return;
        }

        foreach (SharpMesh m in meshList)
        {
            if (m != null)
            {
                meshRegistry?.Remove(m);
                m.Dispose();
            }
        }
        meshList.Clear();
        atomicBounds?.Clear();
        InvalidateLocalBoundsCache();
    }

    public static Vector4 ApplyMaterialTint(Vector4 diffuseColor, Vector4 tintColor) =>
        RenderWareGeometryBuilder.ApplyMaterialTint(diffuseColor, tintColor);

    public static bool IsDegenerate(int i1, int i2, int i3) =>
        RenderWareGeometryBuilder.IsDegenerate(i1, i2, i3);

    /// <summary>
    /// Create a list of 32-bit picking triangles from a raw triangle list indices array (like used in BinMesh PLG).
    /// </summary>
    /// <param name="indices">Raw indices array</param>
    /// <param name="materialIndex">Material index, default is 0</param>
    /// <param name="offset">Offset to apply to every index</param>
    /// <returns></returns>
    public static List<PickingTriangle> FilterTriangleList(int[] indices, int materialIndex = 0, int offset = 0) =>
        RenderWareGeometryBuilder.FilterTriangleList(indices, materialIndex, offset);

    /// <summary>
    /// Create a list of 32-bit picking triangles from a raw triangle strip indices array (like used in BinMesh PLG).
    /// </summary>
    /// <param name="indices">Raw indices array</param>
    /// <param name="materialIndex">Material index, default is 0</param>
    /// <param name="offset">Offset to apply to every index</param>
    /// <returns>List of 32-bit picking triangles excluding degenerated triangles</returns>
    public static List<PickingTriangle> FilterTriangleStrip(int[] indices, int materialIndex = 0, int offset = 0) =>
        RenderWareGeometryBuilder.FilterTriangleStrip(indices, materialIndex, offset);

    internal static List<Triangle>[] GroupTrianglesByMaterial(Triangle[] triangles, int materialCount) =>
        RenderWareGeometryBuilder.GroupTrianglesByMaterial(triangles, materialCount);

    internal static List<BinMesh>[] GroupBinMeshesByMaterial(BinMesh[] binmeshes, int materialCount) =>
        RenderWareGeometryBuilder.GroupBinMeshesByMaterial(binmeshes, materialCount);

    public static int[] GetIndicesFromTriangles(List<Triangle> triangles) =>
        RenderWareGeometryBuilder.GetIndicesFromTriangles(triangles);
}
