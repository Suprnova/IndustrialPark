using IndustrialPark.Archives;
using IndustrialPark.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static IndustrialPark.Models.Assimp_IO;

namespace IndustrialPark.ArchiveEditors;

public readonly record struct ImportModelCheckboxState(bool Enabled, bool Checked);

public readonly record struct ImportModelOptionMatrix(
    ImportModelCheckboxState FlipUVs,
    ImportModelCheckboxState CreatePIPT,
    ImportModelCheckboxState Overwrite,
    ImportModelCheckboxState NoMaterials,
    ImportModelCheckboxState SplitClump,
    ImportModelCheckboxState TexCoords,
    ImportModelCheckboxState Normals,
    ImportModelCheckboxState VertexColors,
    ImportModelCheckboxState NativeData,
    ImportModelCheckboxState TriStrips,
    ImportModelCheckboxState MultiAtomic,
    ImportModelCheckboxState IgnoreMeshColors,
    ImportModelCheckboxState BinMesh,
    ImportModelCheckboxState GeoTriangles,
    ImportModelCheckboxState CollTree,
    bool SimpGroupEnabled,
    ImportModelCheckboxState GenSimps,
    ImportModelCheckboxState SolidSimps,
    ImportModelCheckboxState VisibleSimps,
    ImportModelCheckboxState LedgeGrab);

public static class ImportModelCoordinator
{
    public static AssetType[] GetAvailableAssetTypes(GameVersion game)
    {
        var types = new List<AssetType> { AssetType.Model };
        if (game is not GameVersion.N100F)
            types.Add(AssetType.JSP);
        if (game is GameVersion.N100F or GameVersion.BFBB)
            types.Add(AssetType.BSP);
        return types.ToArray();
    }

    public static ImportModelOptionMatrix ComputeOptionMatrix(
        AssetType assetType,
        Platform platform,
        bool isReplacing,
        bool currentOverwriteChecked,
        bool currentNormalsChecked,
        bool currentVertexColorsChecked,
        bool currentGenSimpsChecked,
        bool currentFlipUVsChecked = false,
        bool currentTexCoordsChecked = false,
        bool currentTriStripsChecked = false)
    {
        bool createPiptEnabled = platform != Platform.PlayStation2 && assetType == AssetType.Model && !isReplacing;
        bool createPiptChecked = platform == Platform.PlayStation2 && assetType == AssetType.Model && !isReplacing;

        bool overwriteEnabled = !isReplacing;
        bool overwriteChecked = isReplacing || currentOverwriteChecked;

        bool noMaterialsEnabled = assetType == AssetType.BSP;
        bool noMaterialsChecked = false;

        bool splitClumpEnabled = assetType == AssetType.JSP && !isReplacing;
        bool splitClumpChecked = false;

        bool normalsEnabled = assetType != AssetType.JSP;
        bool normalsChecked = assetType == AssetType.JSP ? false : assetType == AssetType.Model ? true : currentNormalsChecked;

        bool vertexColorsChecked = assetType != AssetType.Model || currentVertexColorsChecked;

        bool simpGroupEnabled = !isReplacing && assetType == AssetType.Model;
        bool genSimpsEnabled = simpGroupEnabled;
        bool genSimpsChecked = simpGroupEnabled && currentGenSimpsChecked;
        bool childSimpState = simpGroupEnabled && genSimpsChecked;

        return new ImportModelOptionMatrix(
            FlipUVs: new(true, currentFlipUVsChecked),
            CreatePIPT: new(createPiptEnabled, createPiptChecked),
            Overwrite: new(overwriteEnabled, overwriteChecked),
            NoMaterials: new(noMaterialsEnabled, noMaterialsChecked),
            SplitClump: new(splitClumpEnabled, splitClumpChecked),
            TexCoords: new(true, currentTexCoordsChecked),
            Normals: new(normalsEnabled, normalsChecked),
            VertexColors: new(true, vertexColorsChecked),
            NativeData: new(false, false),
            TriStrips: new(true, currentTriStripsChecked),
            MultiAtomic: new(assetType == AssetType.Model, assetType == AssetType.JSP),
            IgnoreMeshColors: new(true, true),
            BinMesh: new(assetType == AssetType.Model, assetType != AssetType.BSP),
            GeoTriangles: new(assetType == AssetType.Model, assetType == AssetType.Model),
            CollTree: new(assetType != AssetType.JSP, assetType != AssetType.JSP),
            SimpGroupEnabled: simpGroupEnabled,
            GenSimps: new(genSimpsEnabled, genSimpsChecked),
            SolidSimps: new(childSimpState, childSimpState),
            VisibleSimps: new(childSimpState, childSimpState),
            LedgeGrab: new(childSimpState, childSimpState));
    }

    public static Dictionary<string, bool> ResolveRestoredOptions(
        IReadOnlyDictionary<string, bool> savedOptions,
        IReadOnlyDictionary<string, (bool Enabled, bool DefaultChecked)> currentConstraints)
    {
        var resolved = new Dictionary<string, bool>(currentConstraints.Count);
        foreach (var (name, constraint) in currentConstraints)
        {
            resolved[name] = constraint.Enabled && savedOptions != null && savedOptions.TryGetValue(name, out bool savedValue)
                ? savedValue
                : constraint.DefaultChecked;
        }
        return resolved;
    }

    public static void ApplyDroppedFiles(List<string> targetFilePaths, IReadOnlyList<string> droppedFiles, bool isReplacing)
    {
        ArgumentNullException.ThrowIfNull(targetFilePaths);
        if (droppedFiles == null || droppedFiles.Count == 0)
            return;

        if (isReplacing)
        {
            targetFilePaths.Clear();
            targetFilePaths.Add(droppedFiles[0]);
        }
        else
        {
            foreach (string file in droppedFiles)
                targetFilePaths.Add(file);
        }
    }

    internal static bool CanShowPostAwaitUi(
        IWin32Window owner,
        CancellationToken cancellationToken,
        Func<bool> canShowUi)
    {
        if (cancellationToken.IsCancellationRequested)
            return false;

        if (canShowUi != null && !canShowUi())
            return false;

        if (owner is Control ownerControl && (ownerControl.IsDisposed || ownerControl.Disposing))
            return false;

        return true;
    }

    private static void ShowImportError(IWin32Window owner, string message)
    {
        if (owner != null)
            MessageBox.Show(owner, message, "Error Importing Model", MessageBoxButtons.OK, MessageBoxIcon.Error);
        else
            MessageBox.Show(message, "Error Importing Model", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    internal static async Task<ImportModelResult> RunBatchModelImportAsync(
        AsyncProgressCoordinator coordinator,
        Func<IProgress<OperationProgress>, CancellationToken, List<string>, Task<List<List<AssetRecord>>>> importWork,
        int fileCount,
        AssetType assetType,
        bool overwrite,
        bool generateSimps,
        bool ledgeGrabSimps,
        bool piptVColors,
        bool visibleSimps,
        bool solidSimps,
        IWin32Window owner = null,
        CancellationToken cancellationToken = default,
        Func<bool> canShowUi = null,
        Action<string> showError = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(importWork);

        if (!CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
            return null;

        showError ??= message => ShowImportError(owner, message);

        var errors = new List<string>();

        AsyncProgressResult<List<List<AssetRecord>>> outcome = await coordinator.RunAsync(
            "Importing Models",
            (progress, ct) => importWork(progress, ct, errors),
            cancellable: true,
            initialProgress: OperationProgress.Create(0, fileCount, "Preparing model import..."),
            cancellationToken: cancellationToken,
            onError: ex =>
            {
                if (CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
                    showError($"Models could not be imported:\n{ex.Message}");
            });

        if (!outcome.Succeeded || cancellationToken.IsCancellationRequested)
            return null;

        List<List<AssetRecord>> assetCollections = outcome.Value;

        if (errors.Count > 0 && CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
            showError(string.Join("\n\n", errors));

        return new ImportModelResult()
        {
            AssetCollections = assetCollections,
            AssetType = assetType,
            Overwrite = overwrite,
            GenerateSimps = generateSimps,
            LedgeGrabSimps = ledgeGrabSimps,
            PiptVColors = piptVColors,
            VisibleSimps = visibleSimps,
            SolidSimps = solidSimps,
        };
    }

    internal static async Task<byte[]> RunSingleModelImportAsync(
        AsyncProgressCoordinator coordinator,
        string fileName,
        Func<IProgress<OperationProgress>, CancellationToken, Task<byte[]>> importWork,
        IWin32Window owner = null,
        CancellationToken cancellationToken = default,
        Func<bool> canShowUi = null,
        Action<string> showError = null)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(importWork);

        if (!CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
            return null;

        showError ??= message => ShowImportError(owner, message);

        AsyncProgressResult<byte[]> outcome = await coordinator.RunAsync(
            "Importing Model",
            importWork,
            cancellable: true,
            initialProgress: OperationProgress.Indeterminate($"Converting {fileName}..."),
            cancellationToken: cancellationToken,
            onError: ex =>
            {
                if (CanShowPostAwaitUi(owner, cancellationToken, canShowUi))
                    showError($"Model could not be imported:\n{ex.Message}");
            });

        return outcome.Succeeded && !cancellationToken.IsCancellationRequested ? outcome.Value : null;
    }

    public static RWVersion GetModelRenderWareVersion(GameVersion game) =>
        game switch
        {
            GameVersion.N100F => new RWVersion(3, 1),
            _ => new RWVersion(3, 5)
        };

    public static RWSection[] SplitClump(byte[] dff)
    {
        var (sections, _) = RenderWareModelSectionUtility.ReadValidatedSections(dff, treatStuffAsByteArray: false);

        if (sections[0] is not Clump_0010 clump)
            throw new InvalidDataException("RenderWare data does not start with a valid Clump section.");

        Geometry_000F[] geometryArray = clump.geometryList?.geometryList
            ?? throw new InvalidDataException("Clump is missing a valid geometry list.");
        Frame[] frameArray = clump.frameList?.frameListStruct?.frames
            ?? throw new InvalidDataException("Clump is missing a valid frame list.");
        Atomic_0014[] atomicArray = clump.atomicList
            ?? throw new InvalidDataException("Clump is missing a valid atomic list.");

        if (geometryArray.Length < 3)
            throw new InvalidDataException("Clump needs to have at least 3 geometries for splitting.");

        if (atomicArray.Length < 3)
            throw new InvalidDataException("Clump needs to have at least 3 atomics for splitting.");

        for (int i = 0; i < atomicArray.Length; i++)
        {
            Atomic_0014 atomic = atomicArray[i]
                ?? throw new InvalidDataException($"Clump atomic at index {i} is null.");
            if (atomic.atomicStruct == null)
                throw new InvalidDataException($"Clump atomic at index {i} is missing its atomic struct.");

            int frameIndex = atomic.atomicStruct.frameIndex;
            if (frameIndex < 0 || frameIndex >= frameArray.Length)
                throw new InvalidDataException($"Clump atomic at index {i} references out-of-range frame index {frameIndex}.");

            int geometryIndex = atomic.atomicStruct.geometryIndex;
            if (geometryIndex < 0 || geometryIndex >= geometryArray.Length)
                throw new InvalidDataException($"Clump atomic at index {i} references out-of-range geometry index {geometryIndex}.");
        }

        List<RWSection> clumps = new();
        List<Frame> frames = new();
        List<Geometry_000F> geometries = new();
        List<Atomic_0014> atomics = new();

        int start = 0;
        for (int i = 0; i < 3; i++)
        {
            int step = (atomicArray.Length - start + (3 - i - 1)) / (3 - i);
            int newIndex = 0;
            for (int atomIndex = start; atomIndex < start + step; atomIndex++)
            {
                Atomic_0014 atomic = atomicArray[atomIndex];

                frames.Add(frameArray[atomic.atomicStruct.frameIndex]);
                geometries.Add(geometryArray[atomic.atomicStruct.geometryIndex]);

                atomic.atomicStruct.geometryIndex = atomic.atomicStruct.frameIndex = newIndex++;
                atomics.Add(atomic);
            }

            clumps.Add(new Clump_0010(
                frameList: new FrameList_000E(
                    [.. frames],
                    [.. Enumerable.Range(0, frames.Count).Select(_ => new Extension_0003())]
                ),
                geometryList: new GeometryList_001A([.. geometries]),
                atomicList: [.. atomics],
                clumpExtension: new Extension_0003()
            ));
            frames.Clear();
            geometries.Clear();
            atomics.Clear();
            start += step;
        }

        return clumps.ToArray();
    }

    public static async Task<byte[]> BuildSingleModelDataAsync(
        GameVersion game,
        AssetType assetType,
        string filePath,
        ImportModelSettings settings,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (assetType == AssetType.Model || assetType == AssetType.JSP)
        {
            return string.Equals(Path.GetExtension(filePath), ".dff", StringComparison.OrdinalIgnoreCase)
                ? await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false)
                : RenderWareModelSectionUtility.ExecuteWithTreatStuffAsByteArray(
                    false,
                    () => ReadFileMethods.ExportRenderWareFile(CreateDFFFromAssimp(filePath, settings), GetModelRenderWareVersion(game)));
        }

        if (assetType == AssetType.BSP)
        {
            return string.Equals(Path.GetExtension(filePath), ".bsp", StringComparison.OrdinalIgnoreCase)
                ? await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false)
                : RenderWareModelSectionUtility.ExecuteWithTreatStuffAsByteArray(
                    false,
                    () => ReadFileMethods.ExportRenderWareFile(CreateBSPFromAssimp(filePath, settings), GetModelRenderWareVersion(game)));
        }

        return null;
    }

    public static async Task<List<List<AssetRecord>>> BuildBatchModelCollectionsAsync(
        GameVersion game,
        Platform platform,
        AssetType assetType,
        IReadOnlyList<string> filePaths,
        ImportModelSettings settings,
        bool splitClump,
        List<string> errors,
        IProgress<OperationProgress> progress = null,
        CancellationToken ct = default)
    {
        var collections = new List<List<AssetRecord>>();

        for (int i = 0; i < filePaths.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            string filePath = filePaths[i];
            string assetName = Path.GetFileNameWithoutExtension(filePath);
            progress?.Report(OperationProgress.Create(i, filePaths.Count, assetName));

            if (assetType == AssetType.JSP || assetType == AssetType.Model)
            {
                try
                {
                    byte[] assetData = string.Equals(Path.GetExtension(filePath), ".dff", StringComparison.OrdinalIgnoreCase)
                        ? await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false)
                        : RenderWareModelSectionUtility.ExecuteWithTreatStuffAsByteArray(
                            false,
                            () => ReadFileMethods.ExportRenderWareFile(CreateDFFFromAssimp(filePath, settings), GetModelRenderWareVersion(game)));

                    ct.ThrowIfCancellationRequested();

                    if (assetType == AssetType.JSP)
                    {
                        byte[][] clumps = splitClump
                            ? RenderWareModelSectionUtility.ExecuteWithTreatStuffAsByteArray(
                                false,
                                () => SplitClump(assetData).Select(c => ReadFileMethods.ExportRenderWareFile(c, GetModelRenderWareVersion(game))).ToArray())
                            : [assetData];

                        var clumpRecords = clumps.Select((data, idx) => new AssetRecord($"{assetName}{idx}", assetType, AssetService.AssetFlagsFromAssetType(assetType, game, platform), data, game, platform));
                        collections.Add([.. clumpRecords]);
                    }
                    else
                    {
                        collections.Add([new AssetRecord(assetName, assetType, AssetService.AssetFlagsFromAssetType(assetType, game, platform), assetData, game, platform)]);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errors?.Add($"Model {assetName} could not be imported:\n{ex.Message}");
                }
            }
            else // BSP
            {
                assetName += ".bsp";
                try
                {
                    byte[] assetData = string.Equals(Path.GetExtension(filePath), ".bsp", StringComparison.OrdinalIgnoreCase)
                        ? await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false)
                        : RenderWareModelSectionUtility.ExecuteWithTreatStuffAsByteArray(
                            false,
                            () => ReadFileMethods.ExportRenderWareFile(CreateBSPFromAssimp(filePath, settings), GetModelRenderWareVersion(game)));

                    collections.Add([new AssetRecord(assetName, assetType, AssetService.AssetFlagsFromAssetType(assetType, game, platform), assetData, game, platform)]);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errors?.Add($"Model {assetName} could not be imported:\n{ex.Message}");
                }
            }

            progress?.Report(OperationProgress.Create(i + 1, filePaths.Count, assetName));
        }

        return collections;
    }
}
