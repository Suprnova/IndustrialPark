using IndustrialPark.Rendering.RenderData;
using SharpDX;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System;
using System.IO;

namespace IndustrialPark.Rendering;

/// <summary>
/// Manages shader compilation, constant-buffer lifecycle, and per-draw constant-buffer deduplication.
/// </summary>
public sealed class ShaderPipelineManager : IDisposable
{
    public SharpShader BasicShader;
    public ConstantBuffer<DefaultRenderData> BasicBuffer;

    public SharpShader TintedShader;
    public ConstantBuffer<UvAnimRenderData> TintedBuffer;

    public ConstantBuffer<FrameRenderData> FrameBuffer;

    public SharpShader FogLightShader;
    public SharpShader FogLightDualShader;
    public ConstantBuffer<FogLightObjectRenderData> FogLightObjectBuffer;
    public ConstantBuffer<FogLightSubsetRenderData> FogLightSubsetBuffer;

    public VertexShader OutlineVertexShader;
    public PixelShader OutlinePixelShader;
    public ConstantBuffer<OutlineRenderData> OutlineBuffer;

    public SharpShader JspShader;
    public SharpShader JspDualShader;
    public ConstantBuffer<JspObjectRenderData> JspObjectBuffer;
    public ConstantBuffer<JspSubsetRenderData> JspSubsetBuffer;

    internal Action<DefaultRenderData> BasicUploadOverride { get; set; }
    internal Action<UvAnimRenderData> TintedUploadOverride { get; set; }
    internal Action<FogLightObjectRenderData> FogLightObjectUploadOverride { get; set; }
    internal Action<FogLightSubsetRenderData> FogLightSubsetUploadOverride { get; set; }
    internal Action<JspObjectRenderData> JspObjectUploadOverride { get; set; }
    internal Action<JspSubsetRenderData> JspSubsetUploadOverride { get; set; }

    private FogLightSubsetRenderData _lastFogLightSubsetData;
    private bool _hasFogLightSubsetData;
    private JspObjectRenderData _lastJspObjectData;
    private bool _hasJspObjectData;
    private JspSubsetRenderData _lastJspSubsetData;
    private bool _hasJspSubsetData;
    private (SceneFogState? Fog, bool FogHidden, SceneLightKitState LightKit, bool LightKitHidden) _lastFrameLightingKey;
    private FrameLightingData _lastFrameLightingData;
    private bool _hasFrameLightingData;

    public FrameLightingData UpdateFrameLighting(
        SceneFogState? fog,
        bool fogHidden,
        SceneLightKitState lightKit,
        bool lightKitHidden)
    {
        var key = (fog, fogHidden, lightKit, lightKitHidden);
        if (_hasFrameLightingData && _lastFrameLightingKey.Equals(key))
            return _lastFrameLightingData;

        var lighting = FrameLightingData.Create(fog, fogHidden, lightKit, lightKitHidden);
        var frameRenderData = lighting.ToFrameRenderData();
        FrameBuffer.UpdateValue(in frameRenderData);
        _lastFrameLightingKey = key;
        _lastFrameLightingData = lighting;
        _hasFrameLightingData = true;
        return lighting;
    }

    internal bool TryUpdateFrameLighting(
        SceneFogState? fog,
        bool fogHidden,
        SceneLightKitState lightKit,
        bool lightKitHidden,
        out FrameLightingData lighting,
        Action<FrameRenderData> upload,
        Func<SceneFogState?, bool, SceneLightKitState, bool, FrameLightingData> createLighting = null)
    {
        var key = (fog, fogHidden, lightKit, lightKitHidden);
        if (_hasFrameLightingData && _lastFrameLightingKey.Equals(key))
        {
            lighting = _lastFrameLightingData;
            return false;
        }

        lighting = createLighting != null
            ? createLighting(fog, fogHidden, lightKit, lightKitHidden)
            : FrameLightingData.Create(fog, fogHidden, lightKit, lightKitHidden);
        upload?.Invoke(lighting.ToFrameRenderData());
        _lastFrameLightingKey = key;
        _lastFrameLightingData = lighting;
        _hasFrameLightingData = true;
        return true;
    }

    public void UpdateBasicBuffer(in DefaultRenderData data)
    {
        if (BasicUploadOverride != null)
            BasicUploadOverride(data);
        else
            BasicBuffer.UpdateValue(in data);
    }

    public void UpdateTintedBuffer(in UvAnimRenderData data)
    {
        if (TintedUploadOverride != null)
            TintedUploadOverride(data);
        else
            TintedBuffer.UpdateValue(in data);
    }

    public void UpdateFogLightObjectBuffer(in FogLightObjectRenderData data)
    {
        if (FogLightObjectUploadOverride != null)
            FogLightObjectUploadOverride(data);
        else
            FogLightObjectBuffer.UpdateValue(in data);
    }

    public void UpdateFogLightSubsetBuffer(in FogLightSubsetRenderData data)
    {
        if (_hasFogLightSubsetData && _lastFogLightSubsetData.Equals(data))
            return;

        if (FogLightSubsetUploadOverride != null)
            FogLightSubsetUploadOverride(data);
        else
            FogLightSubsetBuffer.UpdateValue(in data);
        _lastFogLightSubsetData = data;
        _hasFogLightSubsetData = true;
    }

    internal bool TryUpdateFogLightSubsetBuffer(in FogLightSubsetRenderData data, Action<FogLightSubsetRenderData> upload)
    {
        if (_hasFogLightSubsetData && _lastFogLightSubsetData.Equals(data))
            return false;

        upload(data);
        _lastFogLightSubsetData = data;
        _hasFogLightSubsetData = true;
        return true;
    }

    public void UpdateJspObjectBuffer(in JspObjectRenderData data)
    {
        if (_hasJspObjectData && _lastJspObjectData.Equals(data))
            return;

        if (JspObjectUploadOverride != null)
            JspObjectUploadOverride(data);
        else
            JspObjectBuffer.UpdateValue(in data);
        _lastJspObjectData = data;
        _hasJspObjectData = true;
    }

    internal bool TryUpdateJspObjectBuffer(in JspObjectRenderData data, Action<JspObjectRenderData> upload)
    {
        if (_hasJspObjectData && _lastJspObjectData.Equals(data))
            return false;

        upload(data);
        _lastJspObjectData = data;
        _hasJspObjectData = true;
        return true;
    }

    internal void ResetJspObjectBufferCache()
    {
        _hasJspObjectData = false;
    }

    public void UpdateJspSubsetBuffer(in JspSubsetRenderData data)
    {
        if (_hasJspSubsetData && _lastJspSubsetData.Equals(data))
            return;

        if (JspSubsetUploadOverride != null)
            JspSubsetUploadOverride(data);
        else
            JspSubsetBuffer.UpdateValue(in data);
        _lastJspSubsetData = data;
        _hasJspSubsetData = true;
    }

    internal bool TryUpdateJspSubsetBuffer(in JspSubsetRenderData data, Action<JspSubsetRenderData> upload)
    {
        if (_hasJspSubsetData && _lastJspSubsetData.Equals(data))
            return false;

        upload(data);
        _lastJspSubsetData = data;
        _hasJspSubsetData = true;
        return true;
    }

    internal void ResetSubsetBufferCaches()
    {
        _hasFogLightSubsetData = false;
        _hasJspObjectData = false;
        _hasJspSubsetData = false;
        _hasFrameLightingData = false;
        _lastFrameLightingKey = default;
    }

    public void LoadShaders(SharpDevice device, string resourcesFolder)
    {
        Dispose();
        try
        {
            BasicShader = new SharpShader(device, Path.Combine(resourcesFolder, "SharpDX", "Shader_Basic.hlsl"),
                new SharpShaderDescription() { VertexShaderFunction = "VS", PixelShaderFunction = "PS" },
                new InputElement[] {
                    new InputElement("POSITION", 0, Format.R32G32B32_Float, 0, 0)
                });

            BasicBuffer = new ConstantBuffer<DefaultRenderData>(device.Device);

            TintedShader = new SharpShader(device, Path.Combine(resourcesFolder, "SharpDX", "Shader_Tinted.hlsl"),
                new SharpShaderDescription() { VertexShaderFunction = "VS", PixelShaderFunction = "PS" },
                new InputElement[] {
                    new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                    new InputElement("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0),
                    new InputElement("TEXCOORD", 0, Format.R32G32_Float, 20, 0)
                });

            TintedBuffer = new ConstantBuffer<UvAnimRenderData>(device.Device);

            FrameBuffer = new ConstantBuffer<FrameRenderData>(device.Device);

            FogLightShader = new SharpShader(device, Path.Combine(resourcesFolder, "SharpDX", "Shader_FogLight.hlsl"),
                new SharpShaderDescription() { VertexShaderFunction = "VS", PixelShaderFunction = "PS" },
                new InputElement[] {
                    new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                    new InputElement("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0),
                    new InputElement("TEXCOORD", 0, Format.R32G32_Float, 20, 0),
                    new InputElement("NORMAL", 0, Format.R32G32B32_Float, 28, 0)
                });
            FogLightObjectBuffer = new ConstantBuffer<FogLightObjectRenderData>(device.Device);
            FogLightSubsetBuffer = new ConstantBuffer<FogLightSubsetRenderData>(device.Device);

            FogLightDualShader = new SharpShader(device, Path.Combine(resourcesFolder, "SharpDX", "Shader_FogLight.hlsl"),
                new SharpShaderDescription() { VertexShaderFunction = "VS_Dual", PixelShaderFunction = "PS_Dual" },
                new InputElement[] {
                    new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                    new InputElement("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0),
                    new InputElement("TEXCOORD", 0, Format.R32G32_Float, 20, 0),
                    new InputElement("NORMAL", 0, Format.R32G32B32_Float, 28, 0),
                    new InputElement("TEXCOORD", 1, Format.R32G32_Float, 40, 0)
                });

            JspShader = new SharpShader(device, Path.Combine(resourcesFolder, "SharpDX", "Shader_JSP.hlsl"),
                new SharpShaderDescription() { VertexShaderFunction = "VS", PixelShaderFunction = "PS" },
                new InputElement[] {
                    new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                    new InputElement("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0),
                    new InputElement("TEXCOORD", 0, Format.R32G32_Float, 20, 0),
                    new InputElement("TEXCOORD", 1, Format.R32G32_Float, 40, 0),
                });
            JspObjectBuffer = new ConstantBuffer<JspObjectRenderData>(device.Device);
            JspSubsetBuffer = new ConstantBuffer<JspSubsetRenderData>(device.Device);

            JspDualShader = new SharpShader(device, Path.Combine(resourcesFolder, "SharpDX", "Shader_JSP.hlsl"),
                new SharpShaderDescription() { VertexShaderFunction = "VS", PixelShaderFunction = "PS_Dual" },
                new InputElement[] {
                    new InputElement("POSITION", 0, Format.R32G32B32A32_Float, 0, 0),
                    new InputElement("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0),
                    new InputElement("TEXCOORD", 0, Format.R32G32_Float, 20, 0),
                    new InputElement("TEXCOORD", 1, Format.R32G32_Float, 40, 0),
                });

            // The outline is a fullscreen pass with no vertex input, so it doesn't use SharpShader (which needs an input layout)
            string outlinePath = Path.Combine(resourcesFolder, "SharpDX", "Shader_Outline.hlsl");
            using (var vsByteCode = SharpDX.D3DCompiler.ShaderBytecode.CompileFromFile(outlinePath, "VS", "vs_5_0"))
                OutlineVertexShader = new VertexShader(device.Device, vsByteCode);
            using (var psByteCode = SharpDX.D3DCompiler.ShaderBytecode.CompileFromFile(outlinePath, "PS", "ps_5_0"))
                OutlinePixelShader = new PixelShader(device.Device, psByteCode);
            OutlineBuffer = new ConstantBuffer<OutlineRenderData>(device.Device);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        Utilities.Dispose(ref BasicBuffer);
        Utilities.Dispose(ref BasicShader);
        Utilities.Dispose(ref TintedBuffer);
        Utilities.Dispose(ref TintedShader);
        Utilities.Dispose(ref FrameBuffer);
        Utilities.Dispose(ref FogLightObjectBuffer);
        Utilities.Dispose(ref FogLightSubsetBuffer);
        Utilities.Dispose(ref FogLightShader);
        Utilities.Dispose(ref FogLightDualShader);
        Utilities.Dispose(ref JspObjectBuffer);
        Utilities.Dispose(ref JspSubsetBuffer);
        Utilities.Dispose(ref JspShader);
        Utilities.Dispose(ref JspDualShader);
        Utilities.Dispose(ref OutlineBuffer);
        Utilities.Dispose(ref OutlineVertexShader);
        Utilities.Dispose(ref OutlinePixelShader);
        ResetSubsetBufferCaches();
    }
}
