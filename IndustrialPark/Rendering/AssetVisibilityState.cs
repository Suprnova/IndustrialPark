using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.Rendering;

public sealed class AssetVisibilityState : IAssetVisibilityRegistry
{
    public static readonly AssetKind[] DefaultAssetKinds =
    [
        AssetType.JSP,
        AssetType.BSP,
        AssetType.Button,
        AssetType.Boulder,
        AssetType.Camera,
        AssetType.DestructibleObject,
        AssetType.DashTrack,
        AssetType.ElectricArcGenerator,
        AssetType.GrassMesh,
        AssetType.Hangable,
        AssetType.Light,
        AssetType.Marker,
        AssetType.MovePoint,
        AssetType.NavigationMesh,
        AssetType.NPC,
        AssetType.Pendulum,
        AssetType.Pickup,
        AssetType.Platform,
        AssetType.Player,
        AssetType.SoundFX,
        AssetType.SoundEffect,
        AssetType.SimpleObject,
        EvilHopExtensions.AssetTypeTrack,
        AssetType.Spline,
        AssetType.Trigger,
        AssetType.UI,
        AssetType.UIFont,
        AssetType.Villain,
        AssetType.Volume,

        DynamicKind.CameraPreset,
        DynamicKind.EffectLight,
        DynamicKind.ContextObjectSpringboard,
        DynamicKind.EffectScreenWarp,
        DynamicKind.FlameEmitter,
        DynamicKind.EffectFlamethrower,
        DynamicKind.IncrediblesIcon,
        DynamicKind.INPickup,
        DynamicKind.InterestPointer,
        DynamicKind.NPCCoverPoint,
        DynamicKind.HUDCompassObject,
        DynamicKind.EffectLightning,
        DynamicKind.EffectParticleGenerator,
        DynamicKind.Pointer,
        DynamicKind.Ring,
        DynamicKind.EffectRumbleSphericalEmitter,
        DynamicKind.EffectSmokeEmitter,
        DynamicKind.EffectSparkEmitter,
        DynamicKind.Teleport,
        DynamicKind.Vent,

        DynamicKind.EnemySBBucketOTron,
        DynamicKind.EnemySBCastNCrew,
        DynamicKind.EnemySBCritter,
        DynamicKind.EnemySBDennis,
        DynamicKind.EnemySBFrogFish,
        DynamicKind.EnemySBMindy,
        DynamicKind.EnemySBNeptune,
        DynamicKind.EnemySBStandard,
        DynamicKind.EnemySBSupplyCrate,
        DynamicKind.EnemySBTurret,
        DynamicKind.TrainCar,

        DynamicKind.EnemyIN2Bomber,
        DynamicKind.EnemyIN2BossUnderminerDrill,
        DynamicKind.EnemyIN2BossUnderminerUM,
        DynamicKind.EnemyIN2Chicken,
        DynamicKind.EnemyIN2Driller,
        DynamicKind.EnemyIN2Enforcer,
        DynamicKind.EnemyIN2Humanoid,
        DynamicKind.Unknown3,
        DynamicKind.EnemyIN2RobotTank,
        DynamicKind.EnemyIN2Scientist,
        DynamicKind.EnemyIN2Shooter,

        DynamicKind.EnemyRATSLeftArm,
        DynamicKind.EnemyRATSRightArm,
        DynamicKind.EnemyRATSSwarmBug,
        DynamicKind.EnemyRATSSwarmOwl,
        DynamicKind.EnemyRATSThief,
        DynamicKind.EnemyRATSWaiter,

        DynamicKind.Unknown5,
        DynamicKind.FreezableObject,
        DynamicKind.InteractionSwitchLever,
        DynamicKind.CarryingCarryableObject,
    ];

    private static readonly Dictionary<AssetKind, AssetKind> SharedVisibilityPairs = new()
    {
        [AssetType.JSP] = AssetType.BSP,
        [AssetType.BSP] = AssetType.JSP,
        [AssetType.SimpleObject] = EvilHopExtensions.AssetTypeTrack,
        [EvilHopExtensions.AssetTypeTrack] = AssetType.SimpleObject,
    };

    public static AssetVisibilityState Default { get; } = new();

    private readonly Dictionary<AssetKind, bool> hiddenFlags;
    private readonly AssetKind[] orderedKinds;

    public bool FogHidden { get; set; }
    public bool LightKitHidden { get; set; }

    public AssetVisibilityState()
    {
        orderedKinds = DefaultAssetKinds;
        hiddenFlags = new Dictionary<AssetKind, bool>(orderedKinds.Length);
        for (int i = 0; i < orderedKinds.Length; i++)
            hiddenFlags[orderedKinds[i]] = orderedKinds[i] == DynamicKind.HUDCompassObject;
    }

    public IReadOnlyCollection<AssetKind> RegisteredAssetKinds => orderedKinds;

    public bool Contains(AssetKind assetKind) => hiddenFlags.ContainsKey(assetKind);

    public bool IsHidden(AssetKind assetKind) =>
        hiddenFlags.TryGetValue(assetKind, out bool hidden) && hidden;

    public bool IsHidden(Asset asset)
    {
        if (asset == null)
            return false;

        if (asset.assetType == AssetType.Fog)
            return FogHidden;

        if (asset.assetType == AssetType.LightKit)
            return LightKitHidden;

        AssetKind kind = asset is AssetDYNA dyna
            ? (AssetKind)dyna.Type
            : (AssetKind)asset.assetType;

        return IsHidden(kind);
    }

    public bool IsHidden(AssetHost host)
    {
        if (host == null)
            return false;

        if (host.AssetType == AssetType.Fog)
            return FogHidden;

        if (host.AssetType == AssetType.LightKit)
            return LightKitHidden;

        return IsHidden(host.AssetKind);
    }

    public bool IsVisible(AssetKind assetKind) => !IsHidden(assetKind);

    public void SetHidden(AssetKind assetKind, bool hidden)
    {
        if (!hiddenFlags.ContainsKey(assetKind))
            return;

        hiddenFlags[assetKind] = hidden;
        if (SharedVisibilityPairs.TryGetValue(assetKind, out AssetKind pairedKind) &&
            hiddenFlags.ContainsKey(pairedKind))
        {
            hiddenFlags[pairedKind] = hidden;
        }
    }

    public void SetVisible(AssetKind assetKind, bool visible) => SetHidden(assetKind, !visible);

    public bool ToggleHidden(AssetKind assetKind)
    {
        if (!hiddenFlags.TryGetValue(assetKind, out bool current))
            return false;

        bool nextHidden = !current;
        SetHidden(assetKind, nextHidden);
        return nextHidden;
    }

    public void SetAllVisible()
    {
        for (int i = 0; i < orderedKinds.Length; i++)
            hiddenFlags[orderedKinds[i]] = false;
    }

    public Dictionary<string, bool> ExportDontRenderFlags()
    {
        var result = new Dictionary<string, bool>(orderedKinds.Length);
        for (int i = 0; i < orderedKinds.Length; i++)
        {
            AssetKind kind = orderedKinds[i];
            result[LegacyAssetNameTable.GetLegacyName(kind)] = hiddenFlags[kind];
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
            if (!TryResolveDontRenderFlag(dontRenderFlags, kind, out bool value) &&
                (!SharedVisibilityPairs.TryGetValue(kind, out AssetKind pairedKind) ||
                 !TryResolveDontRenderFlag(dontRenderFlags, pairedKind, out value)))
            {
                value = defaultHidden;
            }

            SetHidden(kind, value);
        }
    }

    private static bool TryResolveDontRenderFlag(
        IReadOnlyDictionary<string, bool> dontRenderFlags,
        AssetKind kind,
        out bool value)
    {
        string legacyKey = LegacyAssetNameTable.GetLegacyName(kind);
        if (dontRenderFlags.TryGetValue(legacyKey, out value))
            return true;

        if (LegacyAssetNameTable.TryGetUnambiguousCanonicalName(kind, out string canonicalKey) &&
            dontRenderFlags.TryGetValue(canonicalKey, out value))
        {
            return true;
        }

        value = default;
        return false;
    }
}
