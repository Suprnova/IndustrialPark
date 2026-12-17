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
        bool currentGenSimpsChecked)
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
            FlipUVs: new(true, false),
            CreatePIPT: new(createPiptEnabled, createPiptChecked),
            Overwrite: new(overwriteEnabled, overwriteChecked),
            NoMaterials: new(noMaterialsEnabled, noMaterialsChecked),
            SplitClump: new(splitClumpEnabled, splitClumpChecked),
            TexCoords: new(true, false),
            Normals: new(normalsEnabled, normalsChecked),
            VertexColors: new(true, vertexColorsChecked),
            NativeData: new(false, false),
            TriStrips: new(true, false),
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

    public static RWVersion GetModelRenderWareVersion(GameVersion game) =>
        game switch
        {
            GameVersion.N100F => new RWVersion(3, 1),
            _ => new RWVersion(3, 5)
        };

    public static RWSection[] SplitClump(byte[] dff)
    {
        List<RWSection> clumps = new();

        if (ReadFileMethods.ReadRenderWareFile(dff)[0] is Clump_0010 clump)
        {
            if (clump.geometryList.geometryList.Length < 3)
                throw new Exception("Clump needs to have at least 3 geometries for splitting");

            List<Frame> frames = new();
            List<Geometry_000F> geometries = new();
            List<Atomic_0014> atomics = new();

            int start = 0;
            for (int i = 0; i < 3; i++)
            {
                int step = (clump.atomicList.Length - start + (3 - i - 1)) / (3 - i);
                int newIndex = 0;
                for (int atomIndex = start; atomIndex < start + step; atomIndex++)
                {
                    Atomic_0014 atomic = clump.atomicList[atomIndex];

                    frames.Add(clump.frameList.frameListStruct.frames[atomic.atomicStruct.frameIndex]);
                    geometries.Add(clump.geometryList.geometryList[atomic.atomicStruct.geometryIndex]);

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
        ReadFileMethods.treatStuffAsByteArray = false;

        if (assetType == AssetType.Model || assetType == AssetType.JSP)
        {
            return string.Equals(Path.GetExtension(filePath), ".dff", StringComparison.OrdinalIgnoreCase)
                ? await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false)
                : ReadFileMethods.ExportRenderWareFile(CreateDFFFromAssimp(filePath, settings), GetModelRenderWareVersion(game));
        }

        if (assetType == AssetType.BSP)
        {
            return string.Equals(Path.GetExtension(filePath), ".bsp", StringComparison.OrdinalIgnoreCase)
                ? await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false)
                : ReadFileMethods.ExportRenderWareFile(CreateBSPFromAssimp(filePath, settings), GetModelRenderWareVersion(game));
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
        ReadFileMethods.treatStuffAsByteArray = false;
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
                        : ReadFileMethods.ExportRenderWareFile(CreateDFFFromAssimp(filePath, settings), GetModelRenderWareVersion(game));

                    ct.ThrowIfCancellationRequested();

                    if (assetType == AssetType.JSP)
                    {
                        byte[][] clumps = splitClump
                            ? SplitClump(assetData).Select(c => ReadFileMethods.ExportRenderWareFile(c, GetModelRenderWareVersion(game))).ToArray()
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
                        : ReadFileMethods.ExportRenderWareFile(CreateBSPFromAssimp(filePath, settings), GetModelRenderWareVersion(game));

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
