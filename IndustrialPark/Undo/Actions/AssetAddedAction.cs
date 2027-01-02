using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;

namespace IndustrialPark.Undo.Actions;

public class AssetAddedAction : IReversibleAction
{
    public uint AssetID => Record.AssetID;
    public bool AssetRemoved => assetRemoved;
    public byte[] AssetData => Record.Data;

    private readonly ArchiveSession session;
    private readonly AssetRepository assetRepository;
    internal AssetRepository TargetRepository => assetRepository;
    public AssetRecord Record { get; private set; }
    private readonly bool assetRemoved;

    public AssetAddedAction(ArchiveSession session, AssetRepository assetRepository, AssetHost host, bool assetRemoved = false)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(assetRepository);
        ArgumentNullException.ThrowIfNull(host);

        this.session = session;
        this.assetRepository = assetRepository;
        Record = host.ToAssetRecord(session.Game, session.Platform);
        this.assetRemoved = assetRemoved;
    }

    public AssetAddedAction(ArchiveSession session, AssetRepository assetRepository, Asset asset, bool assetRemoved = false)
        : this(session, assetRepository, AssetHost.FromLegacy(asset, session.Platform, asset.alignment, session.FormatProfile), assetRemoved)
    {
    }

    public static bool TryCreate(
        ArchiveSession session,
        AssetRepository assetRepository,
        AssetHost host,
        out AssetAddedAction action,
        bool assetRemoved = false)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(assetRepository);
        ArgumentNullException.ThrowIfNull(host);

        try
        {
            action = new AssetAddedAction(session, assetRepository, host, assetRemoved);
            return true;
        }
        catch (Exception ex) when (ex is NotSupportedException or OverflowException)
        {
            action = null;
            return false;
        }
    }

    public void Undo()
    {
        if (assetRemoved)
            AddAsset();
        else
            RemoveAsset();
    }

    public void Redo()
    {
        if (assetRemoved)
            RemoveAsset();
        else
            AddAsset();
    }

    private void AddAsset()
    {
        var host = Archive.CreateAssetHostForStorage(Record, session.Game, session.Platform, testBuild: false, out _, session.FormatProfile);
        assetRepository.AddHost(host);
    }

    private void RemoveAsset()
    {
        assetRepository.Remove(Record.AssetID);
    }

    public override string ToString()
    {
        return $"Asset [{Record.AssetID:X8}] {Record.AssetName} ({AssetTypeContainer.AssetTypeToString(Record.AssetType)}) {(assetRemoved ? "removed" : "added")}";
    }

    public void UpdateAssetData(byte[] data)
    {
        Record = Record with { Data = data, FileSize = data?.Length ?? 0 };
    }
}
