using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;

namespace IndustrialPark;

public sealed class LegacyAssetVisibilityRegistry : IAssetVisibilityRegistry
{
    private readonly record struct VisibilityAccessor(Func<bool> GetHidden, Action<bool> SetHidden);

    private static readonly (AssetKind Kind, Type AssetClass)[] DefaultMappings =
    [
        (AssetType.JSP, typeof(AssetJSP)),
        (AssetType.BSP, typeof(AssetJSP)),
        (AssetType.Button, typeof(AssetBUTN)),
        (AssetType.Boulder, typeof(AssetBOUL)),
        (AssetType.Camera, typeof(AssetCAM)),
        (AssetType.DestructibleObject, typeof(AssetDSTR)),
        (AssetType.DashTrack, typeof(AssetDTRK)),
        (AssetType.ElectricArcGenerator, typeof(AssetEGEN)),
        (AssetType.GrassMesh, typeof(AssetGRSM)),
        (AssetType.Hangable, typeof(AssetHANG)),
        (AssetType.Light, typeof(AssetLITE)),
        (AssetType.Marker, typeof(AssetMRKR)),
        (AssetType.MovePoint, typeof(AssetMVPT)),
        (AssetType.NavigationMesh, typeof(AssetNGMS)),
        (AssetType.NPC, typeof(AssetNPC)),
        (AssetType.Pendulum, typeof(AssetPEND)),
        (AssetType.Pickup, typeof(AssetPKUP)),
        (AssetType.Platform, typeof(AssetPLAT)),
        (AssetType.Player, typeof(AssetPLYR)),
        (AssetType.SoundFX, typeof(AssetSFX)),
        (AssetType.SoundEffect, typeof(AssetSDFX)),
        (AssetType.SimpleObject, typeof(AssetSIMP)),
        (EvilHopExtensions.AssetTypeTrack, typeof(AssetSIMP)),
        (AssetType.Spline, typeof(AssetSPLN)),
        (AssetType.Trigger, typeof(AssetTRIG)),
        (AssetType.UI, typeof(AssetUI)),
        (AssetType.UIFont, typeof(AssetUIFT)),
        (AssetType.Villain, typeof(AssetVIL)),
        (AssetType.Volume, typeof(AssetVOLU)),

        (DynamicKind.CameraPreset, typeof(DynaCameraPreset)),
        (DynamicKind.EffectLight, typeof(DynaEffectLight)),
        (DynamicKind.ContextObjectSpringboard, typeof(DynaCObjectSpringBoard)),
        (DynamicKind.EffectScreenWarp, typeof(DynaEffectScreenWarp)),
        (DynamicKind.FlameEmitter, typeof(DynaGObjectFlameEmitter)),
        (DynamicKind.EffectFlamethrower, typeof(DynaEffectFlamethrower)),
        (DynamicKind.IncrediblesIcon, typeof(DynaIncrediblesIcon)),
        (DynamicKind.INPickup, typeof(DynaGObjectInPickup)),
        (DynamicKind.InterestPointer, typeof(DynaInterestPointer)),
        (DynamicKind.NPCCoverPoint, typeof(DynaNPCCoverpoint)),
        (DynamicKind.HUDCompassObject, typeof(DynaHudCompassObject)),
        (DynamicKind.EffectLightning, typeof(DynaEffectLightning)),
        (DynamicKind.EffectParticleGenerator, typeof(DynaEffectParticleGenerator)),
        (DynamicKind.Pointer, typeof(DynaPointer)),
        (DynamicKind.Ring, typeof(DynaGObjectRing)),
        (DynamicKind.EffectRumbleSphericalEmitter, typeof(DynaEffectRumbleSphere)),
        (DynamicKind.EffectSmokeEmitter, typeof(DynaEffectSmokeEmitter)),
        (DynamicKind.EffectSparkEmitter, typeof(DynaEffectSparkEmitter)),
        (DynamicKind.Teleport, typeof(DynaGObjectTeleport)),
        (DynamicKind.Vent, typeof(DynaGObjectVent)),

        (DynamicKind.EnemySBBucketOTron, typeof(DynaEnemyBucketOTron)),
        (DynamicKind.EnemySBCastNCrew, typeof(DynaEnemyCastNCrew)),
        (DynamicKind.EnemySBCritter, typeof(DynaEnemyCritter)),
        (DynamicKind.EnemySBDennis, typeof(DynaEnemyDennis)),
        (DynamicKind.EnemySBFrogFish, typeof(DynaEnemyFrogFish)),
        (DynamicKind.EnemySBMindy, typeof(DynaEnemyMindy)),
        (DynamicKind.EnemySBNeptune, typeof(DynaEnemyNeptune)),
        (DynamicKind.EnemySBStandard, typeof(DynaEnemyStandard)),
        (DynamicKind.EnemySBSupplyCrate, typeof(DynaEnemySupplyCrate)),
        (DynamicKind.EnemySBTurret, typeof(DynaEnemyTurret)),
        (DynamicKind.TrainCar, typeof(DynaGObjectTrainCar)),

        (DynamicKind.EnemyIN2Bomber, typeof(DynaEnemyIN2Bomber)),
        (DynamicKind.EnemyIN2BossUnderminerDrill, typeof(DynaEnemyIN2BossUnderminerDrill)),
        (DynamicKind.EnemyIN2BossUnderminerUM, typeof(DynaEnemyIN2BossUnderminerUM)),
        (DynamicKind.EnemyIN2Chicken, typeof(DynaEnemyIN2Chicken)),
        (DynamicKind.EnemyIN2Driller, typeof(DynaEnemyIN2Driller)),
        (DynamicKind.EnemyIN2Enforcer, typeof(DynaEnemyIN2Enforcer)),
        (DynamicKind.EnemyIN2Humanoid, typeof(DynaEnemyIN2Humanoid)),
        (DynamicKind.Unknown3, typeof(DynaEnemyIN2Rat)),
        (DynamicKind.EnemyIN2RobotTank, typeof(DynaEnemyIN2RobotTank)),
        (DynamicKind.EnemyIN2Scientist, typeof(DynaEnemyIN2Scientist)),
        (DynamicKind.EnemyIN2Shooter, typeof(DynaEnemyIN2Shooter)),

        (DynamicKind.EnemyRATSLeftArm, typeof(DynaEnemyRATSLeftArm)),
        (DynamicKind.EnemyRATSRightArm, typeof(DynaEnemyRATSRightArm)),
        (DynamicKind.EnemyRATSSwarmBug, typeof(DynaEnemyRATSSwarmBug)),
        (DynamicKind.EnemyRATSSwarmOwl, typeof(DynaEnemyRATSSwarmOwl)),
        (DynamicKind.EnemyRATSThief, typeof(DynaEnemyRATSThief)),
        (DynamicKind.EnemyRATSWaiter, typeof(DynaEnemyRATSWaiter)),

        (DynamicKind.Unknown5, typeof(DynaEffectBossBrain)),
        (DynamicKind.FreezableObject, typeof(DynaGObjectFreezableObject)),
        (DynamicKind.InteractionSwitchLever, typeof(DynaInteractionSwitchLever)),
    ];

    private static readonly Lazy<LegacyAssetVisibilityRegistry> SharedInstance =
        new(() => new LegacyAssetVisibilityRegistry());

    public static LegacyAssetVisibilityRegistry Instance => SharedInstance.Value;

    private readonly Dictionary<AssetKind, VisibilityAccessor> accessors;
    private readonly AssetKind[] orderedKinds;

    public LegacyAssetVisibilityRegistry()
        : this(CompileDefaultAccessors())
    {
    }

    public LegacyAssetVisibilityRegistry(IReadOnlyDictionary<AssetKind, (Func<bool> GetHidden, Action<bool> SetHidden)> customAccessors)
    {
        ArgumentNullException.ThrowIfNull(customAccessors);

        accessors = new Dictionary<AssetKind, VisibilityAccessor>(customAccessors.Count);
        orderedKinds = new AssetKind[customAccessors.Count];
        int index = 0;
        foreach (var (kind, pair) in customAccessors)
        {
            accessors[kind] = new VisibilityAccessor(pair.GetHidden, pair.SetHidden);
            orderedKinds[index++] = kind;
        }
    }

    private LegacyAssetVisibilityRegistry((Dictionary<AssetKind, VisibilityAccessor> Accessors, AssetKind[] OrderedKinds) compiled)
    {
        accessors = compiled.Accessors;
        orderedKinds = compiled.OrderedKinds;
    }

    private static (Dictionary<AssetKind, VisibilityAccessor> Accessors, AssetKind[] OrderedKinds) CompileDefaultAccessors()
    {
        var compiledByType = new Dictionary<Type, VisibilityAccessor>();
        var result = new Dictionary<AssetKind, VisibilityAccessor>(DefaultMappings.Length);
        var kinds = new AssetKind[DefaultMappings.Length];

        for (int i = 0; i < DefaultMappings.Length; i++)
        {
            var (kind, assetClass) = DefaultMappings[i];
            if (!compiledByType.TryGetValue(assetClass, out var accessor))
            {
                accessor = CompileDontRenderAccessor(assetClass);
                compiledByType[assetClass] = accessor;
            }

            result[kind] = accessor;
            kinds[i] = kind;
        }

        return (result, kinds);
    }

    private static VisibilityAccessor CompileDontRenderAccessor(Type assetClass)
    {
        FieldInfo field = assetClass.GetField("dontRender", BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException($"Type '{assetClass.FullName}' does not expose a public static 'dontRender' field.");

        var getter = Expression.Lambda<Func<bool>>(Expression.Field(null, field)).Compile();

        ParameterExpression valueParam = Expression.Parameter(typeof(bool), "value");
        var setter = Expression.Lambda<Action<bool>>(
            Expression.Assign(Expression.Field(null, field), valueParam),
            valueParam).Compile();

        return new VisibilityAccessor(getter, setter);
    }

    public IReadOnlyCollection<AssetKind> RegisteredAssetKinds => orderedKinds;

    public bool Contains(AssetKind assetKind) => accessors.ContainsKey(assetKind);

    public bool IsHidden(AssetKind assetKind)
    {
        if (!accessors.TryGetValue(assetKind, out var accessor))
            throw new KeyNotFoundException($"Asset kind '{assetKind}' is not registered in the visibility registry.");
        return accessor.GetHidden();
    }

    public bool IsVisible(AssetKind assetKind) => !IsHidden(assetKind);

    public void SetHidden(AssetKind assetKind, bool hidden)
    {
        if (!accessors.TryGetValue(assetKind, out var accessor))
            throw new KeyNotFoundException($"Asset kind '{assetKind}' is not registered in the visibility registry.");
        accessor.SetHidden(hidden);
    }

    public void SetVisible(AssetKind assetKind, bool visible) => SetHidden(assetKind, !visible);

    public bool ToggleHidden(AssetKind assetKind)
    {
        if (!accessors.TryGetValue(assetKind, out var accessor))
            throw new KeyNotFoundException($"Asset kind '{assetKind}' is not registered in the visibility registry.");
        bool nextHidden = !accessor.GetHidden();
        accessor.SetHidden(nextHidden);
        return nextHidden;
    }

    public void SetAllVisible()
    {
        for (int i = 0; i < orderedKinds.Length; i++)
            accessors[orderedKinds[i]].SetHidden(false);
    }

    public Dictionary<string, bool> ExportDontRenderFlags()
    {
        var result = new Dictionary<string, bool>(orderedKinds.Length);
        for (int i = 0; i < orderedKinds.Length; i++)
        {
            AssetKind kind = orderedKinds[i];
            result[LegacyAssetNameTable.GetLegacyName(kind)] = accessors[kind].GetHidden();
        }
        return result;
    }

    public void ImportDontRenderFlags(IReadOnlyDictionary<string, bool> dontRenderFlags, bool defaultHidden = true)
    {
        if (dontRenderFlags == null)
            return;

        for (int i = 0; i < orderedKinds.Length; i++)
        {
            AssetKind kind = orderedKinds[i];
            string legacyKey = LegacyAssetNameTable.GetLegacyName(kind);
            string canonicalKey = LegacyAssetNameTable.GetCanonicalName(kind);

            bool value = dontRenderFlags.TryGetValue(legacyKey, out bool v) ? v
                : dontRenderFlags.TryGetValue(canonicalKey, out v) ? v
                : defaultHidden;

            accessors[kind].SetHidden(value);
        }
    }
}
