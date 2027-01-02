using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark.Rendering;

namespace IndustrialPark.AssetEditors;

public readonly record struct ModelTransformWorkItem(
    string Title,
    string StatusMessage,
    string ErrorPrefix,
    Func<IProgress<OperationProgress>, CancellationToken, Task<(byte[] Data, RWVersion RenderWareVersion)>> WorkAsync);

public static class ModelEditorWorkflowCoordinator
{
    public static bool CanStartEditorAction(bool isClosed, bool isDisposed, bool isBusy) =>
        !isClosed && !isDisposed && !isBusy;

    public static bool CanStartEditorAction(
        bool isClosed,
        bool isDisposed,
        bool isDisposing,
        bool isBusy,
        AssetHost currentHost,
        Archive currentArchive = null,
        bool requireArchive = false) =>
        InternalEditorActionHelper.CanStartModalAction(
            isClosed,
            isDisposed || isDisposing,
            isBusy,
            currentHost,
            currentArchive,
            requireArchive);

    public static bool CanContinueModalAction(bool isAssetCurrent, bool isBusy) =>
        InternalEditorActionHelper.CanContinueModalAction(isAssetCurrent, isBusy);

    public static bool CanRefreshPropertyGrid(bool isClosed, bool isDisposed, bool isHandleCreated) =>
        !isClosed && !isDisposed && isHandleCreated;

    public static bool ShouldRefreshAtomicFlagsUi(
        bool isClosed,
        bool isDisposed,
        bool executed,
        bool canceled,
        bool applied) =>
        !isClosed && !isDisposed && (!executed || canceled || !applied);

    public static bool ShouldReloadTableGridAfterRejectedEdit(
        bool isClosed,
        bool isDisposed,
        bool isDisposing,
        AssetHost currentHost,
        Archive currentArchive) =>
        !isClosed &&
        !isDisposed &&
        !isDisposing &&
        currentHost != null &&
        currentArchive != null;

    public static bool CanHandleHighlightChange(
        bool isClosed,
        bool isDisposed,
        bool isDisposing,
        AssetHost currentHost,
        bool isProgrammaticUpdate) =>
        !isClosed &&
        !isDisposed &&
        !isDisposing &&
        currentHost != null &&
        !isProgrammaticUpdate;

    public static bool ClearAtomicHighlight(uint assetId, Func<uint, RenderWareModelFile> resolveModel)
    {
        var model = resolveModel?.Invoke(assetId);
        if (model == null)
            return false;

        model.highlightAtomic = -1;
        return true;
    }

    public static bool TryApplyAtomicHighlight(
        bool isClosed,
        bool isDisposed,
        bool isDisposing,
        AssetHost currentHost,
        bool isProgrammaticUpdate,
        uint assetId,
        int highlightAtomic,
        Func<uint, RenderWareModelFile> resolveModel,
        out uint updatedHighlightedAssetId)
    {
        if (!CanHandleHighlightChange(isClosed, isDisposed, isDisposing, currentHost, isProgrammaticUpdate))
        {
            updatedHighlightedAssetId = 0;
            return false;
        }

        updatedHighlightedAssetId = assetId;
        var model = resolveModel?.Invoke(assetId);
        if (model != null)
            model.highlightAtomic = highlightAtomic;
        return true;
    }

    public static bool ResetAtomicHighlight(
        uint assetId,
        Func<uint, RenderWareModelFile> resolveModel,
        Action<bool> setProgrammaticUpdate,
        Action resetHighlightControl)
    {
        bool cleared = ClearAtomicHighlight(assetId, resolveModel);
        if (resetHighlightControl != null)
        {
            setProgrammaticUpdate?.Invoke(true);
            try
            {
                resetHighlightControl();
            }
            finally
            {
                setProgrammaticUpdate?.Invoke(false);
            }
        }

        return cleared;
    }

    public static uint SyncAtomicHighlightOnAssetReplaced(
        uint previousAssetId,
        uint replacementAssetId,
        Func<uint, RenderWareModelFile> resolveModel,
        Action<bool> setProgrammaticUpdate,
        Action resetHighlightControl)
    {
        ResetAtomicHighlight(previousAssetId, resolveModel, setProgrammaticUpdate, resetHighlightControl);
        return replacementAssetId;
    }

    public static ModelTransformWorkItem CreateVertexColorTransformWork(
        AssetRenderWareModel asset,
        Vector4 targetColor,
        Operation operation)
    {
        ArgumentNullException.ThrowIfNull(asset);
        byte[] originalData = asset.Data?.ToArray();
        var colorTransform = ModelExportAndCollisionCoordinator.CreateVertexColorTransform(targetColor, operation);
        return new ModelTransformWorkItem(
            "Applying Vertex Colors",
            $"Applying vertex colors to {asset.assetName}...",
            "Unable to apply vertex colors",
            (_, ct) => ModelExportAndCollisionCoordinator.ApplyVertexColorsAsync(originalData, colorTransform, ct));
    }

    public static ModelTransformWorkItem CreateRotationTransformWork(AssetRenderWareModel asset, Vector3 degrees)
    {
        ArgumentNullException.ThrowIfNull(asset);
        byte[] originalData = asset.Data?.ToArray();
        var radians = ModelExportAndCollisionCoordinator.DegreesToRadians(degrees);
        return new ModelTransformWorkItem(
            "Applying Rotation",
            $"Applying rotation to {asset.assetName}...",
            "Unable to apply rotation",
            (_, ct) => ModelExportAndCollisionCoordinator.ApplyRotationAsync(originalData, radians.X, radians.Y, radians.Z, ct));
    }

    public static ModelTransformWorkItem CreateScaleTransformWork(AssetRenderWareModel asset, Vector3 scale)
    {
        ArgumentNullException.ThrowIfNull(asset);
        byte[] originalData = asset.Data?.ToArray();
        return new ModelTransformWorkItem(
            "Applying Scale",
            $"Applying scale to {asset.assetName}...",
            "Unable to apply scale",
            (_, ct) => ModelExportAndCollisionCoordinator.ApplyScaleAsync(originalData, scale, ct));
    }

    public static ModelTransformWorkItem CreateMaterialsTransformWork(AssetRenderWareModel asset, Material_0007[] materials)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(materials);
        byte[] originalData = asset.Data?.ToArray();
        return new ModelTransformWorkItem(
            "Applying Materials",
            $"Applying materials to {asset.assetName}...",
            "Unable to apply materials",
            (_, ct) => ModelExportAndCollisionCoordinator.ApplyMaterialsAsync(originalData, materials, ct));
    }

    public static ModelTransformWorkItem CreateRemoveCollisionTreeWork(AssetRenderWareModel asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        byte[] originalData = asset.Data?.ToArray();
        return new ModelTransformWorkItem(
            "Removing Collision Tree",
            $"Removing collision tree from {asset.assetName}...",
            "Unable to remove collision tree",
            (_, ct) => ModelExportAndCollisionCoordinator.RemoveCollisionTreeAsync(originalData, ct));
    }

    public static bool TryBuildUpdatedAtomicFlags(
        AtomicFlags[] currentFlags,
        int index,
        AtomicFlags selectedFlag,
        out AtomicFlags[] updatedFlags)
    {
        if (currentFlags == null || index < 0 || index >= currentFlags.Length)
        {
            updatedFlags = null;
            return false;
        }

        updatedFlags = (AtomicFlags[])currentFlags.Clone();
        updatedFlags[index] = selectedFlag;
        return true;
    }

    public static bool TryReadValidatedMaterials(
        AssetRenderWareModel asset,
        out Material_0007[] materials,
        out Exception error)
    {
        if (asset == null)
        {
            materials = null;
            error = new ArgumentNullException(nameof(asset));
            return false;
        }

        try
        {
            AssetRenderWareModel.ReadValidatedRenderWareSections(asset.Data);
            materials = asset.Materials;
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            materials = null;
            error = ex;
            return false;
        }
    }

    public static TextureArchiveReferenceSnapshot CaptureExportTextureSnapshot(bool exportTextures, Archive archive) =>
        exportTextures && archive != null
            ? TextureConverter.CaptureArchiveTextureReferences([archive])
            : null;

    internal static bool ApplyImportedCollisionBytes(
        Archive archive,
        AssetRenderWareModel asset,
        ModelCollTableController collController,
        byte[] collBytes,
        Func<IDisposable> beginTransactionScope = null,
        Func<IDisposable> suppressCollisionTableSync = null,
        Action<SingleEntryTableViewState<EntryCOLL>> applyCollViewState = null,
        Action onCollisionApplied = null)
    {
        if (archive == null || asset == null || collController == null || collBytes == null)
            return false;

        using (beginTransactionScope?.Invoke())
        {
            string collName = asset.assetName + "_COLL";
            var collModel = new AssetMODL(collName, collBytes);

            CollImportUpdateResult collUpdate;
            using (suppressCollisionTableSync?.Invoke())
            {
                collUpdate = collController.ApplyImportedCollisionModel(
                    asset.assetID,
                    collModel.assetID,
                    previousCollId =>
                    {
                        if (archive.ContainsAsset(previousCollId))
                            archive.RemoveAsset(previousCollId);
                    });
            }

            applyCollViewState?.Invoke(collUpdate.ViewState);
            if (!collUpdate.Updated)
                return false;

            archive.AddNewAsset(collModel, archive.GetOrCreateLayerOfType(LayerType.Model));
            asset.RemoveCollisionTree();
            onCollisionApplied?.Invoke();
            asset.InvokePropertyChanged(false);
            return true;
        }
    }
}
