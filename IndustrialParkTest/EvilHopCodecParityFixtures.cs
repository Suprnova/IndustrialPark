using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using EvilHop.Assets;
using EvilHop.Primitives;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using EvilLink = EvilHop.Assets.Link;

namespace IndustrialParkTest;

/// <summary>
/// Deterministic synthetic fixture builders for every EvilHop v0.7.0 Typed AssetType and DynamicKind.
/// Zero proprietary game archives or ROM data are required.
/// </summary>
public static class EvilHopCodecParityFixtures
{
    private static readonly IReadOnlyDictionary<AssetType, Func<GameVersion, Platform, EvilAsset>> AssetTypeBuilders =
        BuildAssetTypeFactories();

    private static readonly IReadOnlyDictionary<DynamicKind, Func<GameVersion, short, Platform, DynamicAsset>> DynamicKindBuilders =
        BuildDynamicKindFactories();

    public static IReadOnlyCollection<AssetType> RegisteredAssetTypes => AssetTypeBuilders.Keys.ToArray();

    public static IReadOnlyCollection<DynamicKind> RegisteredDynamicKinds => DynamicKindBuilders.Keys.ToArray();

    public static bool HasAssetTypeBuilder(AssetType assetType) => AssetTypeBuilders.ContainsKey(assetType);

    public static bool HasDynamicKindBuilder(DynamicKind dynamicKind) => DynamicKindBuilders.ContainsKey(dynamicKind);

    public static EvilAsset CreateAsset(AssetType assetType, GameVersion game, Platform platform)
    {
        if (!AssetTypeBuilders.TryGetValue(assetType, out var factory))
            throw new InvalidOperationException($"No synthetic fixture builder registered for AssetType.{assetType}.");

        var asset = factory(game, platform);
        InitializeCommonFields(asset, $"PARITY_{assetType}_{game}_{platform}");
        return asset;
    }

    public static DynamicAsset CreateDynamicAsset(DynamicKind dynamicKind, GameVersion game, short version, Platform platform)
    {
        if (!DynamicKindBuilders.TryGetValue(dynamicKind, out var factory))
            throw new InvalidOperationException($"No synthetic fixture builder registered for DynamicKind.{dynamicKind}.");

        var asset = factory(game, version, platform);
        asset.Physical.Version = version;
        InitializeCommonFields(asset, $"PARITY_DYNA_{dynamicKind}_V{version}_{game}_{platform}");
        return asset;
    }

    public static IEnumerable<(string VariantName, CameraAsset Asset)> CreateAllCameraVariants(GameVersion game, Platform platform)
    {
        CameraAsset[] variants =
        [
            new FollowCameraAsset(),
            new FollowWithOffsetCameraAsset(),
            new PathCameraAsset(),
            new ShoulderCameraAsset(),
            new StaticCameraAsset(),
            new StaticFollowCameraAsset()
        ];

        foreach (var camera in variants)
        {
            InitializeCommonFields(camera, $"PARITY_CAM_{camera.GetType().Name}_{game}_{platform}");
            yield return (camera.GetType().Name, camera);
        }
    }

    private static bool SupportsSerializedLinksInEvilHop(AssetType assetType) => assetType is not (
        AssetType.DashTrack or
        AssetType.GrassMesh or
        AssetType.NavigationMesh or
        AssetType.PickupTypes or
        AssetType.ReactiveAnimation or
        AssetType.Spline or
        AssetType.ThrowableTable or
        AssetType.UIMotion);

    private static void InitializeCommonFields(EvilAsset asset, string name)
    {
        asset.Name = name;
        asset.CalculateId();

        if (asset is EvilBaseAsset baseAsset)
        {
            baseAsset.IsEnabled = true;
            baseAsset.IsPersistent = false;
            baseAsset.VisibleDuringCutscenes = true;
            baseAsset.ReceivesShadows = true;

            if (baseAsset.Links.Count == 0 && SupportsSerializedLinksInEvilHop(asset.Type))
            {
                baseAsset.Links.Add(new EvilLink
                {
                    SourceEvent = 1,
                    DestinationEvent = 2,
                    DestinationAssetId = new AssetId(0x11223344u),
                    Params = ImmutableArray.Create<Parameter>(
                        new FloatParameter(1.5f),
                        new IntParameter(42),
                        new AssetIdParameter(new AssetId(0xCAFEBABEu)),
                        new FloatParameter(-2.25f)),
                    ParamWidgetAssetId = new AssetId(0x55667788u),
                    CheckAssetId = new AssetId(0x99AABBCCu)
                });
            }
        }

        if (asset is EvilEntityAsset entity)
        {
            entity.Position = new Vector3(12.5f, -3.25f, 44.0f);
            entity.Angle = new Vector3(0.25f, 1.5f, -0.5f);
            entity.Scale = new Vector3(1.0f, 1.25f, 0.75f);
            entity.ColorMultiplier = new Rgba(0.9f, 0.8f, 0.7f, 1.0f);
        }
    }

    private static IReadOnlyDictionary<AssetType, Func<GameVersion, Platform, EvilAsset>> BuildAssetTypeFactories()
    {
        var map = new Dictionary<AssetType, Func<GameVersion, Platform, EvilAsset>>();

        // Register explicit camera representative first (CameraAsset has 6 concrete subclasses).
        map[AssetType.Camera] = (_, _) => new FollowCameraAsset();

        // Populate representative non-default fixtures for every concrete parameterless EvilHop Asset subclass.
        var asm = typeof(EvilAsset).Assembly;
        var concreteTypes = asm.GetTypes()
            .Where(t => !t.IsAbstract && typeof(EvilAsset).IsAssignableFrom(t) && !typeof(DynamicAsset).IsAssignableFrom(t))
            .Where(t => t.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(t => t.Name, StringComparer.Ordinal);

        foreach (var type in concreteTypes)
        {
            var probe = (EvilAsset)Activator.CreateInstance(type)!;
            if (map.ContainsKey(probe.Type))
                continue;

            var capturedType = type;
            map[probe.Type] = (game, platform) => CustomizeAsset((EvilAsset)Activator.CreateInstance(capturedType)!, game, platform);
        }

        return map;
    }

    private static IReadOnlyDictionary<DynamicKind, Func<GameVersion, short, Platform, DynamicAsset>> BuildDynamicKindFactories()
    {
        var map = new Dictionary<DynamicKind, Func<GameVersion, short, Platform, DynamicAsset>>();

        var asm = typeof(DynamicAsset).Assembly;
        var concreteTypes = asm.GetTypes()
            .Where(t => !t.IsAbstract && typeof(DynamicAsset).IsAssignableFrom(t))
            .Where(t => t.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(t => t.Name, StringComparer.Ordinal);

        foreach (var type in concreteTypes)
        {
            var probe = (DynamicAsset)Activator.CreateInstance(type)!;
            var capturedType = type;
            map[probe.Kind] = (game, version, platform) =>
            {
                var instance = (DynamicAsset)Activator.CreateInstance(capturedType)!;
                instance.Physical.Version = version;
                return (DynamicAsset)CustomizeAsset(instance, game, platform);
            };
        }

        return map;
    }

    private static EvilAsset CustomizeAsset(EvilAsset asset, GameVersion game, Platform platform)
    {
        switch (asset)
        {
            case CounterAsset counter:
                counter.InitialValue = 7;
                break;
            case TimerAsset timer:
                timer.Seconds = 3.5f;
                timer.RandomRange = 1.25f;
                break;
            case TextAsset text:
                text.Text = $"Parity_{game}_{platform}";
                break;
            case MarkerAsset marker:
                marker.Position = new Vector3(1.5f, 2.5f, 3.5f);
                break;
            case GroupAsset group:
                group.Items.Add(new AssetId(0x10203040u));
                group.Items.Add(new AssetId(0x50607080u));
                break;
            case FogAsset fog:
                fog.StartDistance = 10.0f;
                fog.StopDistance = 250.0f;
                fog.Density = 0.5f;
                break;
            case FlyAsset fly:
                fly.Keys.Add(new FlyAsset.Key
                {
                    Frame = 0,
                    Right = new Vector3(1f, 0f, 0f),
                    Up = new Vector3(0f, 1f, 0f),
                    At = new Vector3(0f, 0f, 1f),
                    Position = new Vector3(10f, 20f, 30f),
                    Aperture = new Vector2(1.0f, 0.75f),
                    FocalLength = 50.0f
                });
                break;
            case OneLinerAsset oneLiner:
                // EvilHop v0.7.0 leaves the trailing 0x43-byte OneLiner trailer unmodeled (README.md).
                oneLiner.SetUnparsedTail(new byte[0x43]);
                break;
            case PendulumAsset pendulum:
                pendulum.Motion.PendulumFlags = 1;
                pendulum.Motion.Plane = 2;
                pendulum.Motion.Length = 10.5f;
                pendulum.Motion.Range = 1.25f;
                pendulum.Motion.Period = 3.5f;
                pendulum.Motion.Phase = 0.75f;
                break;
            case SplineAsset spline:
                spline.Degree = 3;
                spline.ControlPoints.Add(new Vector3(0f, 0f, 0f));
                spline.ControlPoints.Add(new Vector3(1f, 2f, 3f));
                spline.ControlPoints.Add(new Vector3(4f, 5f, 6f));
                spline.ControlPoints.Add(new Vector3(7f, 8f, 9f));
                // Clamped cubic B-spline knot vector (first Degree+1 knots are 0).
                float[] knots = [0f, 0f, 0f, 0f, 0.25f, 0.5f, 0.75f, 1.0f];
                foreach (float k in knots)
                    spline.Knots.Add(k);
                break;
        }

        return asset;
    }
}
