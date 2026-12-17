using HipHopFile;
using System.ComponentModel;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Mappers;
using System;
using System.IO;

namespace IndustrialPark.Assets;

public abstract class Asset : GenericAssetDataContainer
{
    [Browsable(false)]
    public bool isSelected { get; set; }
    public bool isInvisible = false;

    [Browsable(false)]
    public virtual bool SkipBuildTesting => false;

    [Browsable(false)]
    public uint assetID { get; set; }
    public string assetName;
    public string assetFileName;
    public AssetType assetType;
    public AssetFlags flags;
    public int checksum;

    [Browsable(false)]
    public virtual AssetKind AssetKind => new(assetType);

    [Browsable(false)]
    public virtual bool IsJspInfo => false;

    [Browsable(false)]
    public virtual string AssetInfo => "";
    [Browsable(false)]
    public virtual string AssetInfoLinks => "-";
    [Browsable(false)]
    public virtual string TypeString => AssetTypeContainer.AssetTypeToString(AssetKind);

    public Asset(string assetName, AssetType assetType)
    {
        _game = GameVersion.BFBB;

        this.assetType = assetType;
        this.assetName = assetName;
        assetID = new AssetID(assetName);
        assetFileName = "";
        flags = AssetService.AssetFlagsFromAssetType(new AssetKind(assetType));
    }

    public Asset(Section_AHDR AHDR)
    {
        _game = HipHopFileEnumMapper.FromHipHop(AHDR.Game)
            ?? throw new InvalidDataException($"Asset '{AHDR.ADBG?.assetName}' [{AHDR.assetID:X8}] has an unknown game.");
        assetID = AHDR.assetID;
        assetName = AHDR.ADBG.assetName;
        assetFileName = AHDR.ADBG.assetFileName;
        assetType = HipHopFileEnumMapper.FromHipHop(AHDR.assetType, AHDR.customAssetTypeCode);
        flags = HipHopFileEnumMapper.FromHipHop(AHDR.flags);
        checksum = AHDR.ADBG.checksum;
    }

    // use with DUPC VIL only
    protected Asset() { }

    public Section_AHDR BuildAHDR(Platform platform) =>
        HipHopFileEnumMapper.CreateAHDR(
            assetID,
            AssetKind,
            HipHopFileEnumMapper.ToHipHop(flags),
            new Section_ADBG(0, assetName, assetFileName, checksum),
            Serialize(platform.Endianness()),
            game,
            platform);

    public override string ToString() => $"{assetName} [{assetID:X8}]";

    public event Action<bool> PropertyChanged;

    public void InvokePropertyChanged(bool hard)
    {
        PropertyChanged?.Invoke(hard);
    }
}
