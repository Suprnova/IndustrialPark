using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.SoundUtility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

public interface IArchiveMediaEditorHost
{
    IDisposable BeginTransactionScope();
    int SelectedLayerIndex { get; }
    int LayerComboItemCount { get; }
    void PopulateLayerComboBox();
    void UpdateLayerLabel(int layerIndex, string label);
    void SetRequestedLayerIndex(int layerIndex);
    void SetRequestedAndSelectedLayerIndex(int layerIndex);
    void RequestSelection(IEnumerable<uint> assetIds);
    void SetSelectedHosts(List<AssetHost> hosts);
    void SetSkipNextSelectionRefresh(bool skip);
    void OnEditorUpdate(EditorUpdateKind updateKind);
    void ShowNewLayerCreatedNotice();
    void ShowError(string message, string title = "Error");
    void ShowWarnings(string title, IReadOnlyList<string> warnings);
}

public interface IRawAssetExportWriter
{
    void WriteAllBytes(string path, byte[] bytes);
}

internal sealed class FileRawAssetExportWriter : IRawAssetExportWriter
{
    public static readonly FileRawAssetExportWriter Instance = new();

    private FileRawAssetExportWriter()
    {
    }

    public void WriteAllBytes(string path, byte[] bytes) => File.WriteAllBytes(path, bytes);
}

public interface ITextureTransferBackend
{
    TexturePngReferenceSnapshot CapturePngReferenceSnapshot(Archive archive);
    IReadOnlyList<string> ExportTexturesAsPng(
        TexturePngReferenceSnapshot snapshot,
        string outputFolder,
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken);
    List<AssetRWTX> ImportTxd(string fileName, GameVersion game);
    TextureTxdReferenceSnapshot CaptureTxdReferenceSnapshot(Archive archive);
    void ExportTxd(
        TextureTxdReferenceSnapshot snapshot,
        string fileName,
        IArchivePromptService promptService,
        CancellationToken cancellationToken);
}

internal sealed class TextureConverterTransferBackend : ITextureTransferBackend
{
    public static readonly TextureConverterTransferBackend Instance = new();

    private TextureConverterTransferBackend()
    {
    }

    public TexturePngReferenceSnapshot CapturePngReferenceSnapshot(Archive archive) =>
        TextureConverter.CapturePngReferenceSnapshot(archive.Assets.OfType<AssetRWTX>());

    public IReadOnlyList<string> ExportTexturesAsPng(
        TexturePngReferenceSnapshot snapshot,
        string outputFolder,
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken) =>
        TextureConverter.ExportTexturesAsPng(snapshot, outputFolder, progress, cancellationToken);

    public List<AssetRWTX> ImportTxd(string fileName, GameVersion game) =>
        TextureConverter.ImportTXD(fileName, game);

    public TextureTxdReferenceSnapshot CaptureTxdReferenceSnapshot(Archive archive) =>
        TextureConverter.CaptureTxdReferenceSnapshot(archive.Assets.OfType<AssetRWTX>());

    public void ExportTxd(
        TextureTxdReferenceSnapshot snapshot,
        string fileName,
        IArchivePromptService promptService,
        CancellationToken cancellationToken) =>
        TextureConverter.ExportTXD(snapshot, fileName, promptService, cancellationToken);
}

public readonly record struct SoundImportRequest(
    GameVersion Game,
    Platform Platform,
    AssetType AssetType,
    bool Raw,
    string[] FileNames);

public interface ISoundTransferBackend
{
    Task<List<AssetSound>> CreateSoundsAsync(
        SoundImportRequest request,
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken);
    Task ExportSoundToWavAsync(
        byte[] soundData,
        string destinationPath,
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken);
    void WriteRawSoundBytes(string destinationPath, byte[] soundData);
}

internal sealed class SoundServiceTransferBackend : ISoundTransferBackend
{
    public static readonly SoundServiceTransferBackend Instance = new();

    private SoundServiceTransferBackend()
    {
    }

    public Task<List<AssetSound>> CreateSoundsAsync(
        SoundImportRequest request,
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken) =>
        SoundService.CreateSoundsAsync(
            request.Game,
            request.Platform,
            request.AssetType,
            request.Raw,
            request.FileNames,
            progress,
            cancellationToken);

    public Task ExportSoundToWavAsync(
        byte[] soundData,
        string destinationPath,
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken) =>
        SoundUtility_vgmstream.ExportToFileAsync(soundData, destinationPath, progress, cancellationToken);

    public void WriteRawSoundBytes(string destinationPath, byte[] soundData) =>
        File.WriteAllBytes(destinationPath, soundData);
}
