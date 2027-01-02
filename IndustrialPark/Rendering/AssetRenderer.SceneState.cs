using Assimp;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark.Rendering;

public partial class AssetRenderer
{
    public void AddToRenderableLightKits(SceneLightKitState lightKit)
    {
        if (lightKit == null)
            return;

        SceneState.AddLightKit(lightKit);
    }

    public void RemoveFromRenderableLightKits(uint assetId)
    {
        SceneState.RemoveLightKit(assetId);
    }

    public void AddToRenderableFOGs(SceneFogState fog)
    {
        SceneState.AddFog(fog);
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

        renderContext.ActiveFogState = SceneState.ActiveFogState;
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
        IProgress<IndustrialPark.Other.Async.OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        SceneExportService.ExportScene(snapshot, folderName, format, textureExtension, progress, cancellationToken);

    public SceneExportResult ExportScene(
        SceneExportSnapshot snapshot,
        string folderName,
        ExportFormatDescription format,
        string textureExtension,
        IProgress<IndustrialPark.Other.Async.OperationProgress> progress = null,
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
        IProgress<IndustrialPark.Other.Async.OperationProgress> progress,
        CancellationToken cancellationToken) =>
        SceneExportService.ExportScene(this, modelRegistry, folderName, format, textureExtension, progress, cancellationToken);

    internal IEnumerable<AssetJSP> GetSelectedJSPs() =>
        SceneExportService.GetSelectedJSPs(this);
}
