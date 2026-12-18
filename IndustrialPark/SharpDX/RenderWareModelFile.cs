using IndustrialPark.Assets.Colors;
using IndustrialPark.Assets;
using IndustrialPark.RenderData;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Linq;
using BlendFactorType = IndustrialPark.Assets.BlendFactorType;

namespace IndustrialPark;

public class RenderWareModelFile : IDisposable
{
    private const string DefaultTexture = "default";
    public bool isNativeData = false;

    public static bool dontDrawInvisible = false;

    public readonly record struct AtomicBounds(BoundingBox BoundingBox, int TriangleStart, int TriangleCount, bool HasGeometry);

    public List<SharpMesh> meshList;
    public List<AtomicBounds> atomicBounds;
    internal void AddToMeshList(SharpMesh mesh, AtomicBounds bounds = default)
    {
        meshList.Add(mesh);
        atomicBounds.Add(bounds);
        if (mesh != null)
            meshRegistry?.Add(mesh);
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

    public BoundingBox ComputeBoundingBox() => BoundingBoxMath.ComputeBoundingBox(vertexListG);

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

    public static Matrix CreateMatrix(FrameList_000E frameList, int frameIndex)
    {
        Matrix transform = Matrix.Identity;

        Frame[] frames = frameList?.frameListStruct?.frames;
        if (frames == null || frameIndex < 0 || frameIndex >= frames.Length)
            return transform;

        Frame cf = frames[frameIndex];

        transform.M11 = cf.rotationMatrix.M11;
        transform.M12 = cf.rotationMatrix.M12;
        transform.M13 = cf.rotationMatrix.M13;
        transform.M21 = cf.rotationMatrix.M21;
        transform.M22 = cf.rotationMatrix.M22;
        transform.M23 = cf.rotationMatrix.M23;
        transform.M31 = cf.rotationMatrix.M31;
        transform.M32 = cf.rotationMatrix.M32;
        transform.M33 = cf.rotationMatrix.M33;

        transform *= Matrix.Translation(cf.position.X, cf.position.Y, cf.position.Z);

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

    private static void DrawDualTexturePass(SharpRenderer renderer, SharpMesh mesh, int subsetIndex, SharpShader dualShader, SharpShader baseShader, bool isJsp = false)
    {
        var subset = mesh.SubSets[subsetIndex];
        var dual = isJsp ? subset.JspDualTextureEffect : subset.DualTextureEffect;
        var texture = isJsp ? subset.JspDualTextureMap : subset.DualTextureMap;
        if (!renderer.device.RenderTextures || renderer.device.SelectionMaskMode || dual == null || texture == null || texture.IsDisposed)
            return;

        var samplerSettings = isJsp ? subset.JspDualTextureSamplerSettings : subset.DualTextureSamplerSettings;
        renderer.device.SetPixelShaderResource(1, texture);
        renderer.device.SetSamplerState(1, samplerSettings);
        dualShader.Apply();
        try
        {
            // PIPT and MatFX serialize the same RenderWare blend-function values.
            var source = PipeInfo.GetSharpBlendMode((BlendFactorType)(int)dual.SourceBlendMode, true);
            var destination = PipeInfo.GetSharpBlendMode((BlendFactorType)(int)dual.DestBlendMode, false);
            renderer.device.DrawDualPass(source, destination, mesh, subsetIndex);
        }
        finally
        {
            renderer.device.SetPixelShaderResource(1, null);
            baseShader.Apply();
        }
    }

    internal static bool ShouldSkipInvisibleAtomic(bool[] atomicFlags, int index) =>
        dontDrawInvisible && atomicFlags != null && index >= 0 && index < atomicFlags.Length && atomicFlags[index];

    public void Render(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected, bool[] atomicFlags)
    {
        var objectData = new FogLightObjectRenderData
        {
            worldViewProjection = world * renderer.viewProjection,
            world = world,
            UvAnimOffset = (Vector4)uvAnimOffset
        };
        renderer.fogLightObjectBuffer.UpdateValue(in objectData);

        renderer.device.SetBlendStateAlphaBlend();
        renderer.device.SetCullModeNone();
        renderer.device.SetDefaultDepthState();
        renderer.device.ApplyRasterState();

        renderer.device.SetVertexShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(1, renderer.fogLightObjectBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(2, renderer.fogLightSubsetBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(2, renderer.fogLightSubsetBuffer.Buffer);
        renderer.fogLightShader.Apply();
#if DEBUG
        SharpRenderer.TotalObjectsDrawn++;
#endif

        for (int i = meshList.Count - 1; i >= 0; i--)
        {
            if (meshList[i] == null || ShouldSkipInvisibleAtomic(atomicFlags, i))
                continue;

            meshList[i].Begin(renderer.device);
            for (int j = 0; j < meshList[i].SubSets.Count; j++)
            {
                var subset = meshList[i].SubSets[j];
                var subsetData = new FogLightSubsetRenderData
                {
                    MaterialColor = ApplyMaterialTint(subset.DiffuseColor, color),
                    SelectedObjectColor = (isSelected || highlightAtomic == i || (renderer.TextureProvider?.IsSelected(subset.DiffuseMapName) ?? false)) ? renderer.selectedObjectColor : Vector4.Zero,
                    DiffuseMult = subset.DiffuseMult,
                    AmbientMult = subset.AmbientMult,
                    AlphaDiscard = 0f,
                    VertexColorEnable = false,
                    LightingEnable = renderer.frameLighting.LightingAllowed && subset.EnableLights,
                    IgnoreFog = false
                };

                renderer.UpdateFogLightSubsetBuffer(in subsetData);

                renderer.device.SetSamplerState(subset.DiffuseSamplerSettings);
                renderer.device.UpdateAllStates();

                meshList[i].Draw(renderer.device, j);
                if (subsetData.SelectedObjectColor == Vector4.Zero)
                    DrawDualTexturePass(renderer, meshList[i], j, renderer.fogLightDualShader, renderer.fogLightShader);
            }
#if DEBUG
            SharpRenderer.TotalVerticesDrawn += meshList[i].VerticesAmount;
            SharpRenderer.TotalAtomicsDrawn++;
#endif
        }
    }

    internal struct JspPassState
    {
        internal bool DepthStateApplied;
        internal bool DisableDepthWrite;
        internal bool CullStateApplied;
        internal bool DisableBackFaceCulling;
    }

    internal static JspPassState BeginJspPass(SharpRenderer renderer, Matrix world)
    {
        var objectData = new JspObjectRenderData
        {
            worldViewProjection = world * renderer.viewProjection
        };
        renderer.UpdateJspObjectBuffer(in objectData);

        renderer.device.SetBlendStateAlphaBlend();
        renderer.device.ApplyBlendState();

        renderer.device.SetVertexShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(1, renderer.jspObjectBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(2, renderer.jspSubsetBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(2, renderer.jspSubsetBuffer.Buffer);
        renderer.jspShader.Apply();

        return default;
    }

    public void RenderJsp(SharpRenderer renderer, Matrix world, bool isSelected, bool[] atomicFlags, xJSPNodeInfo[] nodeinfos,
        int? atomicIndex = null)
    {
        JspPassState passState = BeginJspPass(renderer, world);

#if DEBUG
        if (atomicIndex == null)
            SharpRenderer.TotalObjectsDrawn++;
#endif

        RenderJspAtomics(renderer, isSelected, atomicFlags, nodeinfos, atomicIndex, ref passState);
    }

    internal void RenderJspAtomicInPass(SharpRenderer renderer, bool isSelected, bool[] atomicFlags, xJSPNodeInfo[] nodeinfos,
        int atomicIndex, ref JspPassState passState)
    {
        RenderJspAtomics(renderer, isSelected, atomicFlags, nodeinfos, atomicIndex, ref passState);
    }

    private void RenderJspAtomics(SharpRenderer renderer, bool isSelected, bool[] atomicFlags, xJSPNodeInfo[] nodeinfos,
        int? atomicIndex, ref JspPassState passState)
    {
        for (int i = atomicIndex ?? meshList.Count - 1; i >= (atomicIndex ?? 0); i--)
        {
            if (meshList[i] == null || ShouldSkipInvisibleAtomic(atomicFlags, i))
                continue;
            if (atomicIndex == null && !SharpRenderer.ShouldDrawAtomic(ref renderer.frustum, atomicBounds, i, isSelected))
                continue;

            bool disableDepthWrite = false;
            bool disableBackFaceCulling = false;
            float alphaDiscard = 0f;

            if (nodeinfos != null && nodeinfos.Length == meshList.Count)
            {
                disableDepthWrite = nodeinfos[i].DisableZBufferWrite;
                disableBackFaceCulling = nodeinfos[i].DisableBackFaceCulling;
                alphaDiscard = nodeinfos[i].AlphaDiscard / 255f;
            }

            if (!passState.DepthStateApplied || passState.DisableDepthWrite != disableDepthWrite)
            {
                if (disableDepthWrite)
                    renderer.device.DisableDepthBufferWrite();
                else
                    renderer.device.SetDefaultDepthState();
                renderer.device.ApplyDepthState();
                passState.DisableDepthWrite = disableDepthWrite;
                passState.DepthStateApplied = true;
            }

            if (!passState.CullStateApplied || passState.DisableBackFaceCulling != disableBackFaceCulling)
            {
                if (disableBackFaceCulling)
                    renderer.device.SetCullModeNone();
                else
                    renderer.device.SetCullModeDefault();
                renderer.device.ApplyRasterState();
                passState.DisableBackFaceCulling = disableBackFaceCulling;
                passState.CullStateApplied = true;
            }

            meshList[i].Begin(renderer.device);
            for (int j = 0; j < meshList[i].SubSets.Count; j++)
            {
                var subset = meshList[i].SubSets[j];
                bool lightmapEnable = renderer.RenderVertexColors && renderer.device.RenderTextures && subset.LightmapName != null;
                var subsetData = new JspSubsetRenderData
                {
                    MaterialColor = subset.DiffuseColor,
                    SelectedObjectColor = (isSelected || highlightAtomic == i || (renderer.TextureProvider?.IsSelected(subset.DiffuseMapName) ?? false)) ? renderer.selectedObjectColor : Vector4.Zero,
                    AlphaDiscard = alphaDiscard,
                    VertexColorEnable = renderer.RenderVertexColors && subset.EnablePrelight && (subset.LightmapName == null || renderer.device.RenderTextures),
                    LightmapEnable = lightmapEnable
                };

                renderer.UpdateJspSubsetBuffer(in subsetData);
                renderer.device.SetSamplerState(0, subset.DiffuseSamplerSettings);
                if (lightmapEnable)
                {
                    var lightmap = subset.Lightmap ?? renderer.whiteDefault;
                    var lightmapSamplerSettings = subset.Lightmap != null
                        ? subset.LightmapSamplerSettings
                        : ResolveSamplerSettings(renderer.whiteDefault);
                    renderer.device.SetPixelShaderResource(1, lightmap);
                    renderer.device.SetSamplerState(1, lightmapSamplerSettings);
                }

                meshList[i].Draw(renderer.device, j);
                if (!lightmapEnable && subsetData.SelectedObjectColor == Vector4.Zero)
                    DrawDualTexturePass(renderer, meshList[i], j, renderer.jspDualShader, renderer.jspShader, isJsp: true);
            }
#if DEBUG
            SharpRenderer.TotalVerticesDrawn += meshList[i].VerticesAmount;
            SharpRenderer.TotalAtomicsDrawn++;
#endif
        }
    }

    public void RenderPipt(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected, bool[] atomicFlags, Dictionary<uint, PipeInfo> pipeEntries)
    {
        var objectData = new FogLightObjectRenderData
        {
            worldViewProjection = world * renderer.viewProjection,
            world = world,
            UvAnimOffset = (Vector4)uvAnimOffset
        };
        renderer.fogLightObjectBuffer.UpdateValue(in objectData);

        renderer.device.SetVertexShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(1, renderer.fogLightObjectBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(2, renderer.fogLightSubsetBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(2, renderer.fogLightSubsetBuffer.Buffer);
        renderer.fogLightShader.Apply();

#if DEBUG
        SharpRenderer.TotalObjectsDrawn++;
#endif

        for (int i = meshList.Count - 1; i >= 0; i--)
        {
            if (meshList[i] == null || ShouldSkipInvisibleAtomic(atomicFlags, i))
                continue;

            float alphaDiscard = 0f;
            bool ignoreFog = false;
            renderer.device.SetDefaultDepthState();
            renderer.device.SetCullModeNone();

            bool drawTwice = false;
            if (pipeEntries.TryGetValue((uint)i, out PipeInfo pipe) || pipeEntries.TryGetValue(uint.MaxValue, out pipe))
            {
                alphaDiscard = pipe.AlphaDiscard / 255f;

                if (pipe.SourceBlend == BlendFactorType.None && pipe.DestinationBlend == BlendFactorType.None)
                {
                    renderer.device.SetDefaultBlendState();
                }
                else
                {
                    renderer.device.SetBlend(BlendOperation.Add, pipe.GetSharpBlendMode(true), pipe.GetSharpBlendMode(false));
                }

                if (pipe.ZWriteMode != ZWriteMode.Enabled)
                {
                    renderer.device.DisableDepthBufferWrite();
                    if (pipe.ZWriteMode == ZWriteMode.ZFirst)
                        drawTwice = true;
                }
                if (pipe.IgnoreFog)
                    ignoreFog = true;
                if (pipe.CullMode >= PiptCullMode.Back)
                {
                    renderer.device.SetCullModeNormal();
                    if (pipe.CullMode == PiptCullMode.BackThenFront)
                        drawTwice = true;
                }
            }
            else
            {
                renderer.device.SetDefaultBlendState();
            }
            renderer.device.ApplyRasterState();

        Draw:
            meshList[i].Begin(renderer.device);
            for (int j = 0; j < meshList[i].SubSets.Count; j++)
            {
                var subset = meshList[i].SubSets[j];
                var subsetData = new FogLightSubsetRenderData
                {
                    MaterialColor = ApplyMaterialTint(subset.DiffuseColor, color),
                    SelectedObjectColor = (isSelected || highlightAtomic == i || (renderer.TextureProvider?.IsSelected(subset.DiffuseMapName) ?? false)) ? renderer.selectedObjectColor : Vector4.Zero,
                    DiffuseMult = subset.DiffuseMult,
                    AmbientMult = subset.AmbientMult,
                    AlphaDiscard = alphaDiscard,
                    VertexColorEnable = renderer.RenderVertexColors &&
                        subset.EnablePrelight &&
                        ((pipe?.LightingMode == LightingMode.Prelight || pipe?.LightingMode == LightingMode.Both) ||
                        (pipe?.LightingMode == LightingMode.LightKit && !renderer.frameLighting.HasSceneLightKit)),
                    LightingEnable = renderer.frameLighting.LightingAllowed && subset.EnableLights && pipe?.LightingMode != LightingMode.Prelight,
                    IgnoreFog = ignoreFog
                };

                renderer.UpdateFogLightSubsetBuffer(in subsetData);

                renderer.device.SetSamplerState(subset.DiffuseSamplerSettings);

                renderer.device.UpdateAllStates();

                meshList[i].Draw(renderer.device, j);
                if (subsetData.SelectedObjectColor == Vector4.Zero)
                    DrawDualTexturePass(renderer, meshList[i], j, renderer.fogLightDualShader, renderer.fogLightShader);
            }
#if DEBUG
            SharpRenderer.TotalVerticesDrawn += meshList[i].VerticesAmount;
            SharpRenderer.TotalAtomicsDrawn++;
#endif
            if (drawTwice)
            {
                if (pipe.CullMode == PiptCullMode.BackThenFront)
                    renderer.device.SetCullModeReverse();
                if (pipe.ZWriteMode == ZWriteMode.ZFirst)
                    renderer.device.SetDefaultDepthState();
                renderer.device.ApplyRasterState();
                drawTwice = false;
                goto Draw;
            }
        }
    }

    public void Dispose()
    {
        if (meshList == null)
            return;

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
