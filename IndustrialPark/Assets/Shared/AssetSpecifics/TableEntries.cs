using IndustrialPark.AssetEditors;

namespace IndustrialPark.Assets;

public class EntryCOLL : GenericAssetDataContainer
{
    [ValidReferenceRequired]
    public AssetID Model { get; set; }
    public AssetID CollisionModel { get; set; }
    public AssetID CameraCollisionModel { get; set; }

    public EntryCOLL() { }
    public EntryCOLL(EndianReader reader)
    {
        Model = reader.ReadUInt32();
        CollisionModel = reader.ReadUInt32();
        CameraCollisionModel = reader.ReadUInt32();
    }

    public override string ToString()
    {
        if (CollisionModel != 0)
            return $"[{HexUIntTypeConverter.StringFromAssetID(Model)}] - [{HexUIntTypeConverter.StringFromAssetID(CollisionModel)}]";
        return $"[{HexUIntTypeConverter.StringFromAssetID(Model)}] - [{HexUIntTypeConverter.StringFromAssetID(CameraCollisionModel)}]";
    }

    public override bool Equals(object obj)
    {
        if (obj != null && obj is EntryCOLL entryCOLL)
            return Model.Equals(entryCOLL.Model);
        return false;
    }

    public override int GetHashCode()
    {
        return Model.GetHashCode();
    }

    public override void Serialize(EndianWriter writer)
    {
        writer.Write(Model);
        writer.Write(CollisionModel);
        writer.Write(CameraCollisionModel);
    }
}

public class EntryLODT : GenericAssetDataContainer
{
    [ValidReferenceRequired]
    public AssetID BaseModel { get; set; }
    public AssetSingle MaxDistance { get; set; }
    public FlagBitmask Flags { get; set; } = IntFlagsDescriptor();
    public AssetID LOD1_Model { get; set; }
    public AssetSingle LOD1_MinDistance { get; set; }
    public AssetID LOD2_Model { get; set; }
    public AssetSingle LOD2_MinDistance { get; set; }
    public AssetID LOD3_Model { get; set; }
    public AssetSingle LOD3_MinDistance { get; set; }

    public EntryLODT(GameVersion game)
    {
        _game = game;
    }

    public EntryLODT(EndianReader reader, GameVersion game)
    {
        _game = game;

        BaseModel = reader.ReadUInt32();
        MaxDistance = reader.ReadSingle();
        if (game >= GameVersion.Incredibles)
            Flags.FlagValueInt = reader.ReadUInt32();
        LOD1_Model = reader.ReadUInt32();
        LOD2_Model = reader.ReadUInt32();
        LOD3_Model = reader.ReadUInt32();
        LOD1_MinDistance = reader.ReadSingle();
        LOD2_MinDistance = reader.ReadSingle();
        LOD3_MinDistance = reader.ReadSingle();
    }

    public override void Serialize(EndianWriter writer)
    {
        writer.Write(BaseModel);
        writer.Write(MaxDistance);
        if (game >= GameVersion.Incredibles)
            writer.Write(Flags.FlagValueInt);
        writer.Write(LOD1_Model);
        writer.Write(LOD2_Model);
        writer.Write(LOD3_Model);
        writer.Write(LOD1_MinDistance);
        writer.Write(LOD2_MinDistance);
        writer.Write(LOD3_MinDistance);
    }

    public override string ToString()
    {
        return $"[{HexUIntTypeConverter.StringFromAssetID(BaseModel)}] - {MaxDistance}";
    }

    public override bool Equals(object obj)
    {
        if (obj != null && obj is EntryLODT entry)
            return BaseModel.Equals(entry.BaseModel);
        return false;
    }

    public override int GetHashCode()
    {
        return BaseModel.GetHashCode();
    }

    public override void SetDynamicProperties(DynamicTypeDescriptor dt)
    {
        if (game < GameVersion.Incredibles)
            dt.RemoveProperty("Flags");
    }
}

public class EntrySHDW : GenericAssetDataContainer
{
    [ValidReferenceRequired]
    public AssetID Model { get; set; }
    [ValidReferenceRequired]
    public AssetID ShadowModel { get; set; }
    public int Unknown { get; set; }

    public EntrySHDW() { }
    public EntrySHDW(EndianReader reader)
    {
        Model = reader.ReadUInt32();
        ShadowModel = reader.ReadUInt32();
        Unknown = reader.ReadInt32();
    }

    public override void Serialize(EndianWriter writer)
    {
        writer.Write(Model);
        writer.Write(ShadowModel);
        writer.Write(Unknown);
    }

    public override string ToString()
    {
        return $"[{HexUIntTypeConverter.StringFromAssetID(Model)}] - [{HexUIntTypeConverter.StringFromAssetID(ShadowModel)}]";
    }

    public override int GetHashCode()
    {
        return Model.GetHashCode();
    }

    public override bool Equals(object obj)
    {
        if (obj != null && obj is EntrySHDW entrySHDW)
            return Model.Equals(entrySHDW.Model);
        return false;
    }
}
