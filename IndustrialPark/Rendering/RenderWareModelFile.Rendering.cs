using IndustrialPark.Assets;
using IndustrialPark.Rendering.RenderData;
using SharpDX;
using SharpDX.Direct3D11;
using System.Collections.Generic;
using BlendFactorType = IndustrialPark.Assets.BlendFactorType;

namespace IndustrialPark.Rendering;

public partial class RenderWareModelFile
{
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
        dontDrawInvisible && IsInvisibleAtomic(atomicFlags, index);

    /// <summary>Whether the games never draw this atomic, such as an invisible wall.</summary>
    internal static bool IsInvisibleAtomic(bool[] atomicFlags, int index) =>
        atomicFlags != null && index >= 0 && index < atomicFlags.Length && atomicFlags[index];

    private const float InvisibleAtomicAlpha = 0.3f;

    public void Render(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected, bool[] atomicFlags)
    {
        var objectData = new FogLightObjectRenderData
        {
            worldViewProjection = world * renderer.viewProjection,
            world = world,
            UvAnimOffset = (Vector4)uvAnimOffset
        };
        renderer.UpdateFogLightObjectBuffer(in objectData);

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

    internal static void EndJspPass(SharpRenderer renderer)
    {
        renderer.device.SetPixelShaderResource(1, null);
        renderer.device.SetDefaultDepthState();
        renderer.device.ApplyDepthState();
        renderer.device.SetCullModeDefault();
        renderer.device.ApplyRasterState();
    }

    public void RenderJsp(SharpRenderer renderer, Matrix world, bool isSelected, bool[] atomicFlags, xJSPNodeInfo[] nodeinfos,
        int? atomicIndex = null)
    {
        JspPassState passState = BeginJspPass(renderer, world);

#if DEBUG
        if (atomicIndex == null)
            SharpRenderer.TotalObjectsDrawn++;
#endif

        try
        {
            RenderJspAtomics(renderer, isSelected, atomicFlags, nodeinfos, atomicIndex, ref passState);
        }
        finally
        {
            EndJspPass(renderer);
        }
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

            bool isInvisible = IsInvisibleAtomic(atomicFlags, i);
            bool disableDepthWrite = false;
            bool disableBackFaceCulling = false;
            float alphaDiscard = 0f;

            if (nodeinfos != null && nodeinfos.Length == meshList.Count)
            {
                disableDepthWrite = nodeinfos[i].DisableZBufferWrite;
                disableBackFaceCulling = nodeinfos[i].DisableBackFaceCulling;
                alphaDiscard = nodeinfos[i].AlphaDiscard / 255f;
            }

            if (isInvisible)
            {
                disableDepthWrite = true;
                alphaDiscard = 0f;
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
                Vector4 materialColor = subset.DiffuseColor;
                if (isInvisible)
                    materialColor.W *= InvisibleAtomicAlpha;
                var subsetData = new JspSubsetRenderData
                {
                    MaterialColor = materialColor,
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
                if (!isInvisible && !lightmapEnable && subsetData.SelectedObjectColor == Vector4.Zero)
                    DrawDualTexturePass(renderer, meshList[i], j, renderer.jspDualShader, renderer.jspShader, isJsp: true);
            }
#if DEBUG
            SharpRenderer.TotalVerticesDrawn += meshList[i].VerticesAmount;
            SharpRenderer.TotalAtomicsDrawn++;
#endif
        }
    }

    private static void SetPiptBlendState(SharpDevice device, PipeInfo pipe)
    {
        if (pipe == null || (pipe.SourceBlend == BlendFactorType.None && pipe.DestinationBlend == BlendFactorType.None))
            device.SetDefaultBlendState();
        else
            device.SetBlend(BlendOperation.Add, pipe.GetSharpBlendMode(true), pipe.GetSharpBlendMode(false));
    }

    private void DrawPiptSubsets(
        SharpRenderer renderer,
        SharpMesh mesh,
        int atomicIndex,
        Vector4 color,
        bool isSelected,
        PipeInfo pipe,
        float alphaDiscard,
        bool ignoreFog,
        bool drawDualTexturePass)
    {
        mesh.Begin(renderer.device);
        for (int j = 0; j < mesh.SubSets.Count; j++)
        {
            var subset = mesh.SubSets[j];
            var subsetData = new FogLightSubsetRenderData
            {
                MaterialColor = ApplyMaterialTint(subset.DiffuseColor, color),
                SelectedObjectColor = (isSelected || highlightAtomic == atomicIndex || (renderer.TextureProvider?.IsSelected(subset.DiffuseMapName) ?? false)) ? renderer.selectedObjectColor : Vector4.Zero,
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

            mesh.Draw(renderer.device, j);
            if (drawDualTexturePass && subsetData.SelectedObjectColor == Vector4.Zero)
                DrawDualTexturePass(renderer, mesh, j, renderer.fogLightDualShader, renderer.fogLightShader);
        }
#if DEBUG
        SharpRenderer.TotalVerticesDrawn += mesh.VerticesAmount;
        SharpRenderer.TotalAtomicsDrawn++;
#endif
    }

    public void RenderPipt(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected, bool[] atomicFlags, Dictionary<uint, PipeInfo> pipeEntries)
    {
        var objectData = new FogLightObjectRenderData
        {
            worldViewProjection = world * renderer.viewProjection,
            world = world,
            UvAnimOffset = (Vector4)uvAnimOffset
        };
        renderer.UpdateFogLightObjectBuffer(in objectData);

        renderer.device.SetVertexShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(1, renderer.fogLightObjectBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(2, renderer.fogLightSubsetBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(2, renderer.fogLightSubsetBuffer.Buffer);
        renderer.fogLightShader.Apply();

#if DEBUG
        SharpRenderer.TotalObjectsDrawn++;
#endif

        try
        {
            for (int i = meshList.Count - 1; i >= 0; i--)
            {
                if (meshList[i] == null || ShouldSkipInvisibleAtomic(atomicFlags, i))
                    continue;

                bool hasPipe = pipeEntries.TryGetValue((uint)i, out PipeInfo pipe) || pipeEntries.TryGetValue(uint.MaxValue, out pipe);
                if (!renderer.IsDrawingPass(pipe?.DrawPass ?? DrawPasses.Opaque))
                    continue;

                float alphaDiscard = 0f;
                bool ignoreFog = false;
                renderer.device.SetDefaultDepthState();
                renderer.device.SetCullModeNone();

                bool backThenFront = hasPipe && pipe.CullMode == PiptCullMode.BackThenFront;
                bool zFirst = hasPipe && pipe.ZWriteMode == ZWriteMode.ZFirst;

                if (hasPipe)
                {
                    alphaDiscard = pipe.AlphaDiscard / 255f;

                    if (pipe.ZWriteMode != ZWriteMode.Enabled && !zFirst)
                        renderer.device.DisableDepthBufferWrite();
                    if (pipe.IgnoreFog)
                        ignoreFog = true;
                    if (backThenFront)
                        renderer.device.SetCullModeReverse();
                    else if (pipe.CullMode == PiptCullMode.Back)
                        renderer.device.SetCullModeNormal();
                }

                renderer.device.ApplyRasterState();

                int cullPassCount = backThenFront ? 2 : 1;
                for (int cullPass = 0; cullPass < cullPassCount; cullPass++)
                {
                    if (cullPass == 1)
                    {
                        renderer.device.SetCullModeNormal();
                        renderer.device.ApplyRasterState();
                    }

                    if (zFirst)
                    {
                        renderer.device.SetDefaultDepthState();
                        renderer.device.SetBlendStateNoColorWrite();
                        DrawPiptSubsets(renderer, meshList[i], i, color, isSelected, pipe, alphaDiscard, ignoreFog, drawDualTexturePass: false);

                        SetPiptBlendState(renderer.device, pipe);
                        renderer.device.SetDualPassDepthState();
                        DrawPiptSubsets(renderer, meshList[i], i, color, isSelected, pipe, alphaDiscard, ignoreFog, drawDualTexturePass: true);
                    }
                    else
                    {
                        SetPiptBlendState(renderer.device, pipe);
                        DrawPiptSubsets(renderer, meshList[i], i, color, isSelected, pipe, alphaDiscard, ignoreFog, drawDualTexturePass: true);
                    }
                }
            }
        }
        finally
        {
            renderer.device.SetDefaultBlendState();
            renderer.device.ApplyBlendState();
            renderer.device.SetDefaultDepthState();
            renderer.device.ApplyDepthState();
            renderer.device.SetCullModeDefault();
            renderer.device.ApplyRasterState();
        }
    }
}
