using IndustrialPark.Archives;
using System;
using System.IO;

namespace IndustrialPark.Assets;

public abstract class Asset : GenericAssetDataContainer
{
    public bool isSelected { get; set; }
    public bool isInvisible = false;

    public virtual bool SkipBuildTesting => false;

    public uint assetID { get; set; }
    public string assetName;
    public string assetFileName;
    public AssetType assetType;
    public AssetFlags flags;
    public int checksum;
    public int alignment;

    public virtual AssetKind AssetKind => new(assetType);

    public virtual bool IsJspInfo => false;

    public virtual string AssetInfo => "";
    public virtual string AssetInfoLinks => "-";
    public virtual string TypeString => AssetTypeContainer.AssetTypeToString(AssetKind);

    public Asset(string assetName, AssetType assetType)
        : this(assetName, assetType, GameVersion.BFBB, Platform.GameCube)
    {
    }

    public Asset(string assetName, AssetType assetType, GameVersion game, Platform platform)
    {
        _game = game;

        this.assetType = assetType;
        this.assetName = assetName;
        assetID = new AssetID(assetName);
        assetFileName = "";
        flags = AssetService.AssetFlagsFromAssetType(new AssetKind(assetType), game, platform);
    }

    public Asset(AssetRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        _game = record.Game
            ?? throw new InvalidDataException($"Asset '{record.AssetName}' [{record.AssetID:X8}] has an unknown game.");
        assetID = record.AssetID;
        assetName = record.AssetName ?? "";
        assetFileName = record.AssetFileName ?? "";
        assetType = record.AssetType;
        flags = record.Flags;
        checksum = record.Checksum;
        alignment = record.Alignment;
    }

    // use with DUPC VIL only
    protected Asset() { }

    public AssetRecord BuildAssetRecord(Platform platform) =>
        AssetService.BuildAssetRecord(this, platform);

    public override string ToString() => $"{assetName} [{assetID:X8}]";

    public event Action<bool> PropertyChanged;

    public void InvokePropertyChanged(bool hard)
    {
        PropertyChanged?.Invoke(hard);
    }
}
