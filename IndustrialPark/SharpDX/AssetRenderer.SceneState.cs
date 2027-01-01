using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark;

public partial class AssetRenderer
{
    public void AddToRenderableLightKits(AssetLKIT lkit)
    {
        if (lkit == null)
            return;

        SceneState.AddLightKit(lkit);
    }

    public void AddToRenderableLightKits(SceneLightKitState lightKit)
    {
        if (lightKit == null)
            return;

        SceneState.AddLightKit(lightKit);
    }

    public void RemoveFromRenderableLightKits(AssetLKIT lkit)
    {
        if (lkit == null)
            return;

        SceneState.RemoveLightKit(lkit);
    }

    public void RemoveFromRenderableLightKits(uint assetId)
    {
        SceneState.RemoveLightKit(assetId);
    }

    internal IReadOnlyList<LightKitLight> GetNormalizedLights(AssetLKIT lkit) =>
        SceneState.GetNormalizedLights(lkit);

    internal static LightKitLight[] NormalizeLightKitLights(LightKitLight[] lights)
    {
        if (lights == null || lights.Length == 0)
            return Array.Empty<LightKitLight>();

        var copy = new LightKitLight[lights.Length];
        for (int i = 0; i < lights.Length; i++)
        {
            LightKitLight source = lights[i];
            if (source == null)
                continue;

            var (r, g, b) = RenderData.FrameLightingData.NormalizeLightColor(
                source.ColorRed,
                source.ColorGreen,
                source.ColorBlue);

            copy[i] = new LightKitLight
            {
                Type = source.Type,
                ColorRed = r,
                ColorGreen = g,
                ColorBlue = b,
                ColorAlpha = source.ColorAlpha,
                Unknown02_X = source.Unknown02_X,
                Unknown02_Y = source.Unknown02_Y,
                Unknown02_Z = source.Unknown02_Z,
                Unknown02_W = source.Unknown02_W,
                Unknown03_X = source.Unknown03_X,
                Unknown03_Y = source.Unknown03_Y,
                Unknown03_Z = source.Unknown03_Z,
                Unknown03_W = source.Unknown03_W,
                Direction_X = source.Direction_X,
                Direction_Y = source.Direction_Y,
                Direction_Z = source.Direction_Z,
                Direction_W = source.Direction_W,
                Unknown05_X = source.Unknown05_X,
                Unknown05_Y = source.Unknown05_Y,
                Unknown05_Z = source.Unknown05_Z,
                Unknown05_W = source.Unknown05_W,
                Radius = source.Radius,
                Angle = source.Angle,
                PlatLight = source.PlatLight,
            };
        }

        return copy;
    }

    public void AddToRenderableFOGs(AssetFOG fog)
    {
        if (fog == null)
            return;

        SceneState.AddFog(fog);
        SyncRenderContextFog();
    }

    public void AddToRenderableFOGs(SceneFogState fog)
    {
        SceneState.AddFog(fog);
        SyncRenderContextFog();
    }

    public void RemoveFromRenderableFOGs(AssetFOG fog)
    {
        if (fog == null)
            return;

        SceneState.RemoveFog(fog);
        SyncRenderContextFog();
    }

    public void RemoveFromRenderableFOGs(uint assetId)
    {
        SceneState.RemoveFog(assetId);
        SyncRenderContextFog();
    }

    internal void RefreshPreviewedFog(SceneFogState fog)
    {
        if (renderContext == null)
            return;

        if (renderContext.ActiveFogState.HasValue && renderContext.ActiveFogState.Value.AssetID == fog.AssetID)
            renderContext.ActiveFogState = fog;
    }

    internal void ClearPreviewedFog(uint assetId)
    {
        if (renderContext == null)
            return;

        if (renderContext.ActiveFogState.HasValue && renderContext.ActiveFogState.Value.AssetID == assetId)
            SyncRenderContextFog();
    }

    private void SyncRenderContextFog()
    {
        if (renderContext == null)
            return;

        (AssetFOG activeFog, SceneFogState? activeFogState) = SceneState.GetActiveFogSnapshot();
        if (activeFog != null)
        {
            renderContext.Fog = activeFog;
        }
        else
        {
            renderContext.Fog = null;
            renderContext.ActiveFogState = activeFogState;
        }
    }

    public void AddToJspNodeInfos(uint id, xJSPNodeInfo[] info)
    {
        jspInfoNodeInfo[id] = info;
        Interlocked.Increment(ref jspNodeInfosVersion);
    }

    public void RemoveFromJspNodeInfos(uint id)
    {
        if (jspInfoNodeInfo.TryRemove(id, out _))
            Interlocked.Increment(ref jspNodeInfosVersion);
    }

    public xJSPNodeInfo[] GetFromJspNodeInfos(uint id)
    {
        Interlocked.Increment(ref jspNodeInfoLookupCount);
        return jspInfoNodeInfo.TryGetValue(id, out xJSPNodeInfo[] info) ? info : null;
    }

    internal bool TryResolveExportableModel(IAssetRenderAdapter renderAdapter, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName) =>
        SceneExportService.TryResolveExportableModel(this, modelRegistry, renderAdapter, out modl, out assetName, out world, out skippedAssetName);

    internal bool TryResolveExportableModel(AssetHost host, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName)
    {
        modl = null;
        assetName = null;
        world = Matrix.Identity;
        skippedAssetName = null;

        if (host == null)
            return false;

        if (!TryGetRenderAdapter(host.AssetID, out var renderAdapter))
            renderAdapter = adapterFactory.CreateRenderAdapter(host, this, archiveContext ?? AssetServices.ArchiveContext);

        return TryResolveExportableModel(renderAdapter, out modl, out assetName, out world, out skippedAssetName);
    }

    internal bool TryResolveExportableModel(Asset v, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName)
    {
        modl = null;
        assetName = null;
        world = Matrix.Identity;
        skippedAssetName = null;

        if (v == null)
            return false;

        if (!TryGetRenderAdapter(v.assetID, out var renderAdapter))
            renderAdapter = adapterFactory.CreateRenderAdapter(v, this, archiveContext ?? AssetServices.ArchiveContext);

        return TryResolveExportableModel(renderAdapter, out modl, out assetName, out world, out skippedAssetName);
    }

    public SceneExportReferenceSnapshot CaptureSceneExportReferenceSnapshot() =>
        SceneExportService.CaptureSceneExportReferenceSnapshot(this, modelRegistry);

    public SceneExportSnapshot CaptureSceneExportSnapshot() =>
        SceneExportService.CaptureSceneExportSnapshot(this, modelRegistry);

    public SceneExportResult ExportScene(
        SceneExportReferenceSnapshot snapshot,
        string folderName,
        ExportFormatDescription format,
        string textureExtension,
        IProgress<IndustrialPark.Async.OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        SceneExportService.ExportScene(snapshot, folderName, format, textureExtension, progress, cancellationToken);

    public SceneExportResult ExportScene(
        SceneExportSnapshot snapshot,
        string folderName,
        ExportFormatDescription format,
        string textureExtension,
        IProgress<IndustrialPark.Async.OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        SceneExportService.ExportScene(snapshot, folderName, format, textureExtension, progress, cancellationToken);

    public SceneExportResult ExportScene(string folderName, ExportFormatDescription format, string textureExtension, out string[] textureNames)
    {
        SceneExportResult result = ExportScene(folderName, format, textureExtension, progress: null, cancellationToken: default);
        textureNames = result.TextureNames;
        return result;
    }

    public SceneExportResult ExportScene(
        string folderName,
        ExportFormatDescription format,
        string textureExtension,
        IProgress<IndustrialPark.Async.OperationProgress> progress,
        CancellationToken cancellationToken) =>
        SceneExportService.ExportScene(this, modelRegistry, folderName, format, textureExtension, progress, cancellationToken);

    internal IEnumerable<AssetJSP> GetSelectedJSPs() =>
        SceneExportService.GetSelectedJSPs(this);
}
