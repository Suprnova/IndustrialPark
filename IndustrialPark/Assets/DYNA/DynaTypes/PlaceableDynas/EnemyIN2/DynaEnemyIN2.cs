using SharpDX;
using System.ComponentModel;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Assets;

public abstract class DynaEnemyIN2 : DynaEnemy
{
    private const string dynaCategoryName = "Enemy:IN2";

    [Category(dynaCategoryName)]
    public AssetID NavigationMeshID { get; set; }
    [Category(dynaCategoryName)]
    public FlagBitmask NPCFlags { get; set; } = IntFlagsDescriptor();
    [Category(dynaCategoryName)]
    public AssetID RespawnCounterID { get; set; }
    [Category(dynaCategoryName)]
    public AssetID SettingsHashID { get; set; }
    [Category(dynaCategoryName)]
    public AssetID InterestPointerID { get; set; }
    [Category(dynaCategoryName)]
    public AssetID LightKitID { get; set; }

    public DynaEnemyIN2(string assetName, DynamicKind type, Vector3 position) : base(assetName, type, position) { }
    public DynaEnemyIN2(AssetRecord record, DynamicKind type, EndianReader reader) : base(record, type, reader)
    {
        NavigationMeshID = reader.ReadUInt32();
        NPCFlags.FlagValueInt = reader.ReadUInt32();
        RespawnCounterID = reader.ReadUInt32();
        SettingsHashID = reader.ReadUInt32();
        InterestPointerID = reader.ReadUInt32();
        LightKitID = reader.ReadUInt32();
    }

    protected void SerializeDynaEnemyIN2(EndianWriter writer)
    {
        SerializeEntityDyna(writer);
        writer.Write(NavigationMeshID);
        writer.Write(NPCFlags.FlagValueInt);
        writer.Write(RespawnCounterID);
        writer.Write(SettingsHashID);
        writer.Write(InterestPointerID);
        writer.Write(LightKitID);
    }
}
