using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Threading;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialPark.Archives;

public class ArchiveTransformer
{
    private readonly ArchivePackConverter packConverter;
    private readonly ArchiveHipImportService hipImportService;
    private readonly ArchiveVerificationService verificationService;

    public ArchiveTransformer(
        ArchiveSession session,
        AssetRepository assetRepository,
        LayerRepository layerRepository,
        IArchiveHost host = null)
    {
        packConverter = new ArchivePackConverter(session, assetRepository, layerRepository, host);
        hipImportService = new ArchiveHipImportService(session, assetRepository, layerRepository, host);
        verificationService = new ArchiveVerificationService(session, assetRepository, host);
    }

    public ArchiveHeaderEditResult? PromptEditArchiveHeader() =>
        packConverter.PromptEditArchiveHeader();

    public ArchiveConversionSnapshot CaptureEditPackSnapshot(ArchiveHeaderEditResult headerEdit) =>
        packConverter.CaptureEditPackSnapshot(headerEdit);

    public static PreparedArchiveConversion PrepareEditPack(ArchiveConversionSnapshot snapshot) =>
        ArchivePackConverter.PrepareEditPack(snapshot);

    public IReadOnlyList<string> ApplyPreparedEditPack(PreparedArchiveConversion prepared) =>
        packConverter.ApplyPreparedEditPack(prepared);

    public bool EditPack(out IEnumerable<string> unconvertable) =>
        packConverter.EditPack(out unconvertable);

    public bool BuildLayers(bool singleLayerOfEachType) =>
        packConverter.BuildLayers(singleLayerOfEachType);

    public bool SetAutoLayers(bool autoLayers) =>
        packConverter.SetAutoLayers(autoLayers);

    public void ImportHip(
        string[] fileNames,
        bool forceOverwrite,
        GameVersion? knownGame = null,
        Func<IReadOnlyList<GameVersion>, GameVersion?> resolveAmbiguousGame = null) =>
        hipImportService.ImportHip(fileNames, forceOverwrite, knownGame, resolveAmbiguousGame);

    public IEnumerable<uint> ImportHip(
        string fileName,
        bool forceOverwrite,
        GameVersion? knownGame = null,
        Func<IReadOnlyList<GameVersion>, GameVersion?> resolveAmbiguousGame = null) =>
        hipImportService.ImportHip(fileName, forceOverwrite, knownGame, resolveAmbiguousGame);

    public IEnumerable<uint> ImportHip(ArchiveContainer hip, bool forceOverwrite) =>
        hipImportService.ImportHip(hip, forceOverwrite);

    public void ReplaceReferences(uint oldAssetId, uint newAssetId) =>
        hipImportService.ReplaceReferences(oldAssetId, newAssetId);

    public List<Asset> CreateJSPInfoAndBSPLayers(List<List<AssetRecord>> recordLists, bool overwrite, Func<uint, bool> ContainsAsset) =>
        hipImportService.CreateJSPInfoAndBSPLayers(recordLists, overwrite, ContainsAsset);

    public List<AssetHost> MakeSimpHosts(IEnumerable<AssetHost> models, bool visible, bool solid, bool ledgeGrabSimps) =>
        hipImportService.MakeSimpHosts(models, visible, solid, ledgeGrabSimps);

    public void MakePiptVcolors(List<Asset> models) =>
        hipImportService.MakePiptVcolors(models);

    public static ArchiveReportSnapshot CaptureReportSnapshot(Archive archive, bool unsavedChanges, IArchiveHost host = null) =>
        ArchiveReportGenerator.CaptureReportSnapshot(archive, unsavedChanges, host);

    public static ArchiveReportSnapshot CaptureDeferredReportSnapshot(Archive archive, bool unsavedChanges, IArchiveHost host = null) =>
        ArchiveReportGenerator.CaptureDeferredReportSnapshot(archive, unsavedChanges, host);

    public static string GenerateReportTxt(ArchiveReportSnapshot snapshot, CancellationToken cancellationToken = default) =>
        ArchiveReportGenerator.GenerateReportTxt(snapshot, cancellationToken);

    /// <summary>
    /// Generates a report for the HIP/HOP archive to a .txt in the same directory.
    /// </summary>
    public static void GenerateReportTxt(Archive archive, bool UnsavedChanges, IArchiveHost host = null) =>
        ArchiveReportGenerator.GenerateReportTxt(archive, UnsavedChanges, host);

    public static ArchiveVerificationSnapshot CaptureVerificationSnapshot(
        Archive archive,
        IArchiveContext fallbackContext = null,
        Func<uint, bool> hasReferencesTo = null) =>
        ArchiveVerificationService.CaptureVerificationSnapshot(archive, fallbackContext, hasReferencesTo);

    public static ArchiveVerificationSnapshot CaptureDeferredVerificationSnapshot(
        Archive archive,
        IArchiveContext fallbackContext = null) =>
        ArchiveVerificationService.CaptureDeferredVerificationSnapshot(archive, fallbackContext);

    public static string VerifyArchive(
        ArchiveVerificationSnapshot snapshot,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default) =>
        ArchiveVerificationService.VerifyArchive(snapshot, progress, cancellationToken);

    public string VerifyArchive(IProgressBar progressBar) =>
        verificationService.VerifyArchive(progressBar);

    public string VerifyArchive(
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken = default) =>
        verificationService.VerifyArchive(progress, cancellationToken);

    internal static string FormatEventName(GameVersion gameVersion, ushort eventId) =>
        ArchiveReportGenerator.FormatEventName(gameVersion, eventId);
}
