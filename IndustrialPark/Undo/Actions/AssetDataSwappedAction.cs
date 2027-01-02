using IndustrialPark.Assets;

namespace IndustrialPark.Undo.Actions;

public class AssetDataSwappedAction : IReversibleAction
{
    private readonly Archives.Archive Archive;
    internal Archives.Archive TargetArchive => Archive;
    public readonly uint AssetID;
    public readonly string AssetName;
    public byte[] PreviousData;
    public byte[] NewData;
    private readonly GameVersion Game;
    private readonly Platform Platform;

    public AssetDataSwappedAction(Archives.Archive archive, uint assetID, byte[] removedAssetData, byte[] addedAssetData, GameVersion game, Platform platform)
    {
        this.Archive = archive;
        this.AssetID = assetID;
        this.AssetName = archive.TryGetHost(assetID, out var host)
            ? host.AssetName
            : (archive.TryGetAsset(assetID, out Asset asset) ? asset.assetName : null);
        this.PreviousData = removedAssetData;
        this.NewData = addedAssetData;
        this.Game = game;
        this.Platform = platform;
    }

    public void Undo()
    {
        if (Program.EditorManager != null)
            Program.EditorManager.SetAssetData(Archive, AssetID, PreviousData, Game, Platform);
        else
            Archive.SetAssetData(AssetID, PreviousData, Game, Platform);
    }

    public void Redo()
    {
        if (Program.EditorManager != null)
            Program.EditorManager.SetAssetData(Archive, AssetID, NewData, Game, Platform);
        else
            Archive.SetAssetData(AssetID, NewData, Game, Platform);
    }

    public override string ToString() => $"[{AssetID:X8}] {AssetName ?? ""} property changed";
}