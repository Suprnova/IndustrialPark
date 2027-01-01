using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Archives;

public sealed record ArchiveConversionSnapshot(
    ArchiveHeaderEditResult Header,
    Platform SourcePlatform,
    GameVersion SourceGame,
    IReadOnlyList<AssetHost> Hosts);

public sealed record PreparedArchiveConversion(
    ArchiveHeaderEditResult Header,
    IReadOnlyList<string> Unconvertable);

public sealed class ArchivePackConverter
{
    private readonly ArchiveSession session;
    private readonly AssetRepository assetRepository;
    private readonly LayerRepository layerRepository;
    private readonly IArchiveHost host;

    public ArchivePackConverter(
        ArchiveSession session,
        AssetRepository assetRepository,
        LayerRepository layerRepository,
        IArchiveHost host = null)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.assetRepository = assetRepository ?? throw new ArgumentNullException(nameof(assetRepository));
        this.layerRepository = layerRepository ?? throw new ArgumentNullException(nameof(layerRepository));
        this.host = host ?? HeadlessArchiveHost.Instance;
    }

    public ArchiveHeaderEditResult? PromptEditArchiveHeader() =>
        host.Prompts.PromptEditArchiveHeader(
            session.Platform,
            session.Game,
            session.Package.CreatedDate,
            session.Package.CreatedDateString);

    public ArchiveConversionSnapshot CaptureEditPackSnapshot(ArchiveHeaderEditResult headerEdit) =>
        new(
            headerEdit,
            session.Platform,
            session.Game,
            assetRepository.Hosts.ToArray());

    public static PreparedArchiveConversion PrepareEditPack(ArchiveConversionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        IReadOnlyList<string> unconvertable =
            snapshot.SourcePlatform != snapshot.Header.Platform || snapshot.SourceGame != snapshot.Header.Game
                ? AssetService.GetUnconvertableAssetHosts(snapshot.Hosts, snapshot.Header.Game).ToArray()
                : Array.Empty<string>();

        return new PreparedArchiveConversion(snapshot.Header, unconvertable);
    }

    public IReadOnlyList<string> ApplyPreparedEditPack(PreparedArchiveConversion prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);

        ArchiveHeaderEditResult header = prepared.Header;
        session.SetArchiveHeader(header.Platform, header.Game, header.FileDate, header.DateString);

        foreach (var assetHost in assetRepository.Hosts)
        {
            assetHost.SetArchiveTarget(header.Game, header.Platform, session.FormatProfile);
            host.Workspace.CloseAssetEditor(assetHost);
        }

        return prepared.Unconvertable ?? Array.Empty<string>();
    }

    public bool EditPack(out IEnumerable<string> unconvertable)
    {
        unconvertable = null;

        var pack = PromptEditArchiveHeader();
        if (pack == null)
            return false;

        var snapshot = CaptureEditPackSnapshot(pack.Value);
        var prepared = PrepareEditPack(snapshot);
        bool targetChanged = snapshot.SourcePlatform != pack.Value.Platform || snapshot.SourceGame != pack.Value.Game;
        var result = ApplyPreparedEditPack(prepared);
        if (targetChanged)
            unconvertable = result;

        return true;
    }

    private bool TryBuildLayers(bool singleLayerOfEachType, out List<Layer> layers)
    {
        try
        {
            layers = LayerService.BuildLayers(assetRepository.Hosts, session.Game, singleLayerOfEachType);
            return true;
        }
        catch (Exception ex)
        {
            host.Prompts.ShowMessage($"Unable to create a layer setup for your archive: {ex.Message}");
            layers = null;
            return false;
        }
    }

    public bool BuildLayers(bool singleLayerOfEachType)
    {
        if (!TryBuildLayers(singleLayerOfEachType, out var layers))
            return false;

        layerRepository.SetLayers(layers);
        return true;
    }

    public bool SetAutoLayers(bool autoLayers)
    {
        if (layerRepository.AutoLayers == autoLayers)
            return true;

        if (autoLayers)
        {
            layerRepository.ClearLayers();
            layerRepository.AutoLayers = true;
            return true;
        }

        if (!TryBuildLayers(false, out var layers))
            return false;

        layerRepository.AutoLayers = false;
        layerRepository.SetLayers(layers);
        return true;
    }
}
