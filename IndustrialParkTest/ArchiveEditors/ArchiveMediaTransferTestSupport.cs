using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

internal static class ArchiveMediaTransferTestSupport
{
    public static Archive CreateArchive(bool autoLayers = true) =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers, false);

    public static AssetHost AddTestHost(Archive archive, string name)
    {
        int layer = archive.LayerCount > 0 ? 0 : archive.AddLayer(LayerType.Default);
        var record = new AssetRecord(name, new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform);
        return archive.ImportAssetHosts([record], layer, overwrite: true)[0];
    }

    public static ArchiveMediaTransferGuard CreateGuard(
        AsyncProgressOperationHost host,
        Func<Archive> getArchive,
        Func<bool> isDisposed = null,
        Func<bool> isDisposing = null,
        Func<bool> isClosing = null) =>
        new(
            host,
            isDisposed ?? (() => false),
            isDisposing ?? (() => false),
            isClosing ?? (() => false),
            getArchive);

    public static byte[] BuildSyntheticXboxPcmWav(int payloadLength, byte seed)
    {
        byte[] body = new byte[payloadLength];
        for (int i = 0; i < body.Length; i++)
            body[i] = (byte)((i + seed) & 0xFF);

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true);
        bw.Write("RIFF"u8);
        bw.Write(4 + 8 + 0x10 + 8 + body.Length);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(0x10);
        bw.Write((short)XboxFormat.PCM);
        bw.Write((short)1);
        bw.Write(22050);
        bw.Write(44100);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(body.Length);
        bw.Write(body);
        return ms.ToArray();
    }
}

internal sealed class FakeArchiveMediaEditorHost : IArchiveMediaEditorHost
{
    public int SelectedLayerIndex { get; set; }
    public int LayerComboItemCount { get; set; }
    public int PopulateLayerComboBoxCalls { get; private set; }
    public int? RequestedLayerIndex { get; private set; }
    public int? RequestedAndSelectedLayerIndex { get; private set; }
    public List<uint> RequestedSelection { get; private set; }
    public List<AssetHost> SelectedHosts { get; private set; }
    public bool? SkipNextSelectionRefresh { get; private set; }
    public List<EditorUpdateKind> EditorUpdates { get; } = [];
    public bool NewLayerCreatedNoticeShown { get; private set; }
    public List<(string Message, string Title)> Errors { get; } = [];
    public List<(string Title, IReadOnlyList<string> Warnings)> Warnings { get; } = [];
    public Dictionary<int, string> UpdatedLayerLabels { get; } = [];

    public string LastError => Errors.Count > 0 ? Errors[^1].Message : null;
    public IReadOnlyList<string> LastWarnings => Warnings.Count > 0 ? Warnings[^1].Warnings : null;
    public string LastWarningsTitle => Warnings.Count > 0 ? Warnings[^1].Title : null;

    public IDisposable BeginTransactionScope() => new NoopScope();
    public void PopulateLayerComboBox() => PopulateLayerComboBoxCalls++;
    public void UpdateLayerLabel(int layerIndex, string label) => UpdatedLayerLabels[layerIndex] = label;
    public void SetRequestedLayerIndex(int layerIndex) => RequestedLayerIndex = layerIndex;
    public void SetRequestedAndSelectedLayerIndex(int layerIndex)
    {
        RequestedAndSelectedLayerIndex = layerIndex;
        SelectedLayerIndex = layerIndex;
    }
    public void RequestSelection(IEnumerable<uint> assetIds) => RequestedSelection = assetIds.ToList();
    public void SetSelectedHosts(List<AssetHost> hosts) => SelectedHosts = hosts;
    public void SetSkipNextSelectionRefresh(bool skip) => SkipNextSelectionRefresh = skip;
    public void OnEditorUpdate(EditorUpdateKind updateKind) => EditorUpdates.Add(updateKind);
    public void ShowNewLayerCreatedNotice() => NewLayerCreatedNoticeShown = true;
    public void ShowError(string message, string title = "Error") => Errors.Add((message, title));
    public void ShowWarnings(string title, IReadOnlyList<string> warnings) => Warnings.Add((title, warnings));

    public void ClearNotifications()
    {
        Errors.Clear();
        Warnings.Clear();
    }

    private sealed class NoopScope : IDisposable
    {
        public void Dispose() { }
    }
}

internal sealed class FakeRawAssetExportWriter(Action<string, byte[]> writeAction = null) : IRawAssetExportWriter
{
    public Dictionary<string, byte[]> Written { get; } = [];

    public void WriteAllBytes(string path, byte[] bytes)
    {
        if (writeAction != null)
            writeAction(path, bytes);
        else
            Written[path] = bytes;
    }
}

internal sealed class FakeTextureTransferBackend : ITextureTransferBackend
{
    public Func<Archive, TexturePngReferenceSnapshot> CapturePngReferenceSnapshotFunc { get; init; }
    public Func<TexturePngReferenceSnapshot, string, IProgress<OperationProgress>, CancellationToken, IReadOnlyList<string>> ExportTexturesAsPngFunc { get; init; }
    public Func<string, GameVersion, List<AssetRWTX>> ImportTxdFunc { get; init; }
    public Func<Archive, TextureTxdReferenceSnapshot> CaptureTxdReferenceSnapshotFunc { get; init; }
    public Action<TextureTxdReferenceSnapshot, string, IArchivePromptService, CancellationToken> ExportTxdAction { get; init; }

    public TexturePngReferenceSnapshot CapturePngReferenceSnapshot(Archive archive) =>
        CapturePngReferenceSnapshotFunc != null
            ? CapturePngReferenceSnapshotFunc(archive)
            : TextureConverter.CapturePngReferenceSnapshot([]);

    public IReadOnlyList<string> ExportTexturesAsPng(
        TexturePngReferenceSnapshot snapshot,
        string outputFolder,
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken) =>
        ExportTexturesAsPngFunc != null
            ? ExportTexturesAsPngFunc(snapshot, outputFolder, progress, cancellationToken)
            : [];

    public List<AssetRWTX> ImportTxd(string fileName, GameVersion game) =>
        ImportTxdFunc != null ? ImportTxdFunc(fileName, game) : [];

    public TextureTxdReferenceSnapshot CaptureTxdReferenceSnapshot(Archive archive) =>
        CaptureTxdReferenceSnapshotFunc != null
            ? CaptureTxdReferenceSnapshotFunc(archive)
            : TextureConverter.CaptureTxdReferenceSnapshot([]);

    public void ExportTxd(
        TextureTxdReferenceSnapshot snapshot,
        string fileName,
        IArchivePromptService promptService,
        CancellationToken cancellationToken) =>
        ExportTxdAction?.Invoke(snapshot, fileName, promptService, cancellationToken);
}

internal sealed class FakeSoundTransferBackend : ISoundTransferBackend
{
    public Func<SoundImportRequest, IProgress<OperationProgress>, CancellationToken, Task<List<AssetSound>>> CreateSoundsFunc { get; init; }
    public Func<byte[], string, IProgress<OperationProgress>, CancellationToken, Task> ExportSoundToWavFunc { get; init; }
    public Action<string, byte[]> WriteRawSoundBytesAction { get; init; }

    public Task<List<AssetSound>> CreateSoundsAsync(
        SoundImportRequest request,
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken) =>
        CreateSoundsFunc != null
            ? CreateSoundsFunc(request, progress, cancellationToken)
            : Task.FromResult(new List<AssetSound>());

    public Task ExportSoundToWavAsync(
        byte[] soundData,
        string destinationPath,
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken) =>
        ExportSoundToWavFunc != null
            ? ExportSoundToWavFunc(soundData, destinationPath, progress, cancellationToken)
            : Task.CompletedTask;

    public void WriteRawSoundBytes(string destinationPath, byte[] soundData) =>
        WriteRawSoundBytesAction?.Invoke(destinationPath, soundData);
}
