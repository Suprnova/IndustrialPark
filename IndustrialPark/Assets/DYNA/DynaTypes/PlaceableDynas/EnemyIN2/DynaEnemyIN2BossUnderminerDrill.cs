using HipHopFile;
using SharpDX;

namespace IndustrialPark.Assets;

public class DynaEnemyIN2BossUnderminerDrill : DynaEnemyIN2
{
    public override string TypeString => "Enemy:IN2:BossUnderminerDrill";
    protected override short constVersion => 1;

    public DynaEnemyIN2BossUnderminerDrill(string assetName, Vector3 position) : base(assetName, DynamicKind.EnemyIN2BossUnderminerDrill, position) { }
    public DynaEnemyIN2BossUnderminerDrill(Section_AHDR AHDR, EndianBinaryReader reader) : base(AHDR, DynamicKind.EnemyIN2BossUnderminerDrill, reader) { }

    protected override void SerializeDyna(EndianBinaryWriter writer)
    {
        SerializeDynaEnemyIN2(writer);
    }

    public static bool dontRender = false;
    public override bool DontRender => dontRender;
}
