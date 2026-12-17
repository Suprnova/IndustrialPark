using System;
using System.Buffers.Binary;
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
    private static readonly IReadOnlyDictionary<AssetType, IReadOnlyList<(string VariantName, Func<GameVersion, Platform, EvilAsset> Factory)>> AssetTypeVariantBuilders =
        BuildAssetTypeFactories();

    private static readonly IReadOnlyDictionary<DynamicKind, Func<GameVersion, short, Platform, DynamicAsset>> DynamicKindBuilders =
        BuildDynamicKindFactories();

    public static IReadOnlyCollection<AssetType> RegisteredAssetTypes => AssetTypeVariantBuilders.Keys.ToArray();

    public static IReadOnlyCollection<DynamicKind> RegisteredDynamicKinds => DynamicKindBuilders.Keys.ToArray();

    public static IReadOnlyList<(AssetType AssetType, string VariantName)> RegisteredSecondarySubclasses { get; } =
        AssetTypeVariantBuilders
            .OrderBy(kv => kv.Key.ToString(), StringComparer.Ordinal)
            .SelectMany(kv => kv.Value.Skip(1).Select(v => (kv.Key, v.VariantName)))
            .ToArray();

    public static bool HasAssetTypeBuilder(AssetType assetType) => AssetTypeVariantBuilders.ContainsKey(assetType);

    public static bool HasDynamicKindBuilder(DynamicKind dynamicKind) => DynamicKindBuilders.ContainsKey(dynamicKind);

    public static EvilAsset CreateAsset(AssetType assetType, GameVersion game, Platform platform)
    {
        if (!AssetTypeVariantBuilders.TryGetValue(assetType, out var variants) || variants.Count == 0)
            throw new InvalidOperationException($"No synthetic fixture builder registered for AssetType.{assetType}.");

        var asset = variants[0].Factory(game, platform);
        InitializeCommonFields(asset, $"PARITY_{assetType}_{game}_{platform}");
        return asset;
    }

    public static EvilAsset CreateAssetVariant(AssetType assetType, string variantName, GameVersion game, Platform platform)
    {
        if (!AssetTypeVariantBuilders.TryGetValue(assetType, out var variants))
            throw new InvalidOperationException($"No synthetic fixture builder registered for AssetType.{assetType}.");

        var match = variants.FirstOrDefault(v => string.Equals(v.VariantName, variantName, StringComparison.Ordinal));
        if (match.Factory is null)
            throw new InvalidOperationException($"No variant '{variantName}' registered for AssetType.{assetType}.");

        var asset = match.Factory(game, platform);
        InitializeCommonFields(asset, $"PARITY_{assetType}_{variantName}_{game}_{platform}");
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
        foreach (var (variantName, factory) in AssetTypeVariantBuilders[AssetType.Camera])
        {
            var camera = (CameraAsset)factory(game, platform);
            InitializeCommonFields(camera, $"PARITY_CAM_{variantName}_{game}_{platform}");
            yield return (variantName, camera);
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

    private static IReadOnlyDictionary<AssetType, IReadOnlyList<(string VariantName, Func<GameVersion, Platform, EvilAsset> Factory)>> BuildAssetTypeFactories()
    {
        var grouped = new Dictionary<AssetType, List<(string VariantName, Func<GameVersion, Platform, EvilAsset> Factory)>>();

        var asm = typeof(EvilAsset).Assembly;
        var concreteTypes = asm.GetTypes()
            .Where(t => !t.IsAbstract && typeof(EvilAsset).IsAssignableFrom(t) && !typeof(DynamicAsset).IsAssignableFrom(t))
            .Where(t => t.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(t => t.Name, StringComparer.Ordinal);

        foreach (var type in concreteTypes)
        {
            var probe = (EvilAsset)Activator.CreateInstance(type)!;
            if (!grouped.TryGetValue(probe.Type, out var list))
            {
                list = [];
                grouped[probe.Type] = list;
            }

            var capturedType = type;
            list.Add((
                capturedType.Name,
                (game, platform) => CustomizeAsset((EvilAsset)Activator.CreateInstance(capturedType)!, game, platform)));
        }

        // Keep FollowCameraAsset as the primary representative for AssetType.Camera.
        if (grouped.TryGetValue(AssetType.Camera, out var cameraVariants))
        {
            int followIndex = cameraVariants.FindIndex(v => v.VariantName == nameof(FollowCameraAsset));
            if (followIndex > 0)
            {
                var follow = cameraVariants[followIndex];
                cameraVariants.RemoveAt(followIndex);
                cameraVariants.Insert(0, follow);
            }
        }

        return grouped.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<(string VariantName, Func<GameVersion, Platform, EvilAsset> Factory)>)kv.Value.AsReadOnly());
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

    private static byte[] BuildAgeParticleCommandBytes(Platform platform)
    {
        // ParticleCommand_Age: int CommandType (18), byte Enabled (1), byte Mode (0), short Pad (0), float AgeRate (1.5f).
        byte[] bytes = new byte[12];
        bool bigEndian = platform == Platform.GameCube;
        if (bigEndian)
        {
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(0, 4), 18);
            BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(8, 4), 1.5f);
        }
        else
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0, 4), 18);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(8, 4), 1.5f);
        }

        bytes[4] = 1;
        bytes[5] = 0;
        bytes[6] = 0;
        bytes[7] = 0;
        return bytes;
    }

    private static EvilAsset CustomizeAsset(EvilAsset asset, GameVersion game, Platform platform)
    {
        if (asset is EnemySBDynamicAsset enemySb)
        {
            enemySb.EntityFlags = EntityFlags.Visible | EntityFlags.Stackable;
            enemySb.Position = new Vector3(14.25f, 2.5f, -18.75f);
            enemySb.Angle = new Vector3(0.125f, 1.25f, -0.375f);
            enemySb.Scale = new Vector3(1.1f, 0.9f, 1.05f);
            enemySb.ColorMultiplier = new Rgba(0.95f, 0.85f, 0.75f, 1.0f);
        }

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

            // Priority variable-length codecs
            case ParticleSystemAsset pars:
                pars.ParentId = new AssetId(0x21000001u);
                pars.TextureId = new AssetId(0x21000002u);
                pars.Flags = ParticleSystemAsset.Behavior.Visible | ParticleSystemAsset.Behavior.UsePTankRender;
                pars.Priority = 3;
                pars.MaxParticles = 64;
                pars.RenderFunction = ParticleSystemAsset.RenderingFunction.Sprite;
                pars.SourceBlend = RwBlendFunction.SourceAlpha;
                pars.DestinationBlend = RwBlendFunction.InverseSourceAlpha;
                pars.Physical.SystemType = 1;
                pars.Physical.CommandCount = 1;
                pars.Physical.CommandData = BuildAgeParticleCommandBytes(platform);
                break;
            case SubtitlesAsset subtitles:
                subtitles.Lines.Add(new SubtitlesAsset.Line
                {
                    StartTime = 0.5f,
                    StopTime = 2.75f,
                    Text = "Parity line one"
                });
                subtitles.Lines.Add(new SubtitlesAsset.Line
                {
                    StartTime = 3.0f,
                    StopTime = 5.25f,
                    Text = "Parity line two"
                });
                break;
            case DestructibleAsset destructible:
                destructible.ModelInfoId = new AssetId(0x22000001u);
                destructible.HitPoints = 100;
                destructible.HealthPoints = 25;
                destructible.ExperiencePoints = 10;
                destructible.HealthChance = 0.5f;
                destructible.ExperienceChance = 0.25f;
                destructible.IdleSoundGroupId = new AssetId(0x22000002u);
                destructible.RespawnTime = 12.5f;
                destructible.TargetPriority = 2;
                var state0 = new DestructibleAsset.State
                {
                    Percent = 100,
                    ModelId = new AssetId(0x22000010u),
                    ShrapnelId = new AssetId(0x22000011u),
                    HitShrapnelId = new AssetId(0x22000012u),
                    IdleSoundGroupId = new AssetId(0x22000013u),
                    FxSoundGroupId = new AssetId(0x22000014u),
                    HitSoundGroupId = new AssetId(0x22000015u),
                    SwitchFxSoundGroupId = new AssetId(0x22000016u),
                    SwitchHitSoundGroupId = new AssetId(0x22000017u),
                    HitRumbleId = new AssetId(0x22000018u),
                    SwitchRumbleId = new AssetId(0x22000019u),
                    FxFlags = 0x3u
                };
                state0.AnimationIds.Add(new AssetId(0x2200001Au));
                var state1 = new DestructibleAsset.State
                {
                    Percent = 50,
                    ModelId = new AssetId(0x22000020u),
                    ShrapnelId = new AssetId(0x22000021u),
                    HitShrapnelId = new AssetId(0x22000022u),
                    FxFlags = 0x5u
                };
                state1.AnimationIds.Add(new AssetId(0x2200002Au));
                state1.AnimationIds.Add(new AssetId(0x2200002Bu));
                destructible.States.Add(state0);
                destructible.States.Add(state1);
                break;
            case CameraCurveAsset camCurve:
                camCurve.CameraType = CameraKind.Path;
                camCurve.TransitionType = CameraTransitionKind.Linear;
                camCurve.TransitionTime = 1.5f;
                camCurve.CurveId1 = new AssetId(0x23000001u);
                camCurve.CurveId2 = new AssetId(0x23000002u);
                camCurve.Beads.Add(new CameraCurveAsset.Bead
                {
                    CurveU1 = 0.0f,
                    CurveU2 = 0.25f,
                    DistanceAdjust = 2.0f,
                    PitchOffset = 0.1f,
                    TargetRadius = 1.5f,
                    TargetMarginAngle = 0.2f,
                    LeadOffset = 0.5f,
                    YOffset = 1.25f,
                    NearWallAdjust = 0.3f,
                    FarWallAdjust = 0.7f
                });
                camCurve.Beads.Add(new CameraCurveAsset.Bead
                {
                    CurveU1 = 0.5f,
                    CurveU2 = 1.0f,
                    DistanceAdjust = 3.5f,
                    PitchOffset = -0.15f,
                    TargetRadius = 2.25f,
                    TargetMarginAngle = 0.35f,
                    LeadOffset = 0.75f,
                    YOffset = 1.75f,
                    NearWallAdjust = 0.4f,
                    FarWallAdjust = 0.8f
                });
                break;
            case SplinePathAsset splinePath:
                splinePath.IsExclusive = true;
                splinePath.HasHover = true;
                splinePath.Speed = 8.5f;
                splinePath.HoverTime = 1.25f;
                splinePath.HoverPoint = new Vector3(4.0f, 5.5f, -6.25f);
                splinePath.SplineId = new AssetId(0x24000001u);
                splinePath.ForwardAssetIds.Add(new AssetId(0x24000010u));
                splinePath.ForwardAssetIds.Add(new AssetId(0x24000011u));
                splinePath.BackwardAssetIds.Add(new AssetId(0x24000020u));
                break;
            case CollisionTableAsset collTable:
                collTable.Entries.Add(new CollisionTableAsset.Entry
                {
                    ModelId = new AssetId(0x25000001u),
                    CollisionModelId = new AssetId(0x25000002u),
                    CameraCollisionModelId = new AssetId(0x25000003u)
                });
                collTable.Entries.Add(new CollisionTableAsset.Entry
                {
                    ModelId = new AssetId(0x25000004u),
                    CollisionModelId = new AssetId(0x25000005u),
                    CameraCollisionModelId = new AssetId(0x25000006u)
                });
                break;
            case LODTableAsset lodTable:
                lodTable.Entries.Add(new LODTableAsset.Entry
                {
                    BaseModelId = new AssetId(0x26000001u),
                    NoRenderDistance = 200.0f,
                    Flags = 1u,
                    Lod1ModelId = new AssetId(0x26000002u),
                    Lod2ModelId = new AssetId(0x26000003u),
                    Lod3ModelId = new AssetId(0x26000004u),
                    Lod1Distance = 40.0f,
                    Lod2Distance = 90.0f,
                    Lod3Distance = 150.0f
                });
                lodTable.Entries.Add(new LODTableAsset.Entry
                {
                    BaseModelId = new AssetId(0x26000011u),
                    NoRenderDistance = 300.0f,
                    Flags = 2u,
                    Lod1ModelId = new AssetId(0x26000012u),
                    Lod1Distance = 60.0f
                });
                break;
            case PipeInfoTableAsset pipeTable:
                pipeTable.Entries.Add(new PipeInfoTableAsset.Entry
                {
                    ModelId = new AssetId(0x27000001u),
                    SubObjectBits = 0xFFFFFFFFu,
                    Flags = new PipeInfoTableAsset.RenderBehavior(0x00010203u),
                    Layer = PipeInfoTableAsset.RenderingLayer.PostNpc,
                    AlphaDiscard = 128
                });
                pipeTable.Entries.Add(new PipeInfoTableAsset.Entry
                {
                    ModelId = new AssetId(0x27000002u),
                    SubObjectBits = 0x0000000Fu,
                    Flags = new PipeInfoTableAsset.RenderBehavior(0x00040506u),
                    Layer = PipeInfoTableAsset.RenderingLayer.PrePickup,
                    AlphaDiscard = 64
                });
                break;
            case SimpleShadowTableAsset shadowTable:
                shadowTable.Entries.Add(new SimpleShadowTableAsset.Entry
                {
                    ModelId = new AssetId(0x28000001u),
                    ShadowModelId = new AssetId(0x28000002u),
                    Unknown = 0x00000001u
                });
                shadowTable.Entries.Add(new SimpleShadowTableAsset.Entry
                {
                    ModelId = new AssetId(0x28000003u),
                    ShadowModelId = new AssetId(0x28000004u),
                    Unknown = 0x00000002u
                });
                break;
            case PickupTableAsset pickupTable:
                pickupTable.Entries.Add(new PickupTableAsset.Entry
                {
                    PickupHash = 0x29000001u,
                    PickupType = 1,
                    PickupIndex = 2,
                    Flags = 0x0003,
                    Quantity = 5,
                    ModelId = new AssetId(0x29000010u),
                    AnimId = new AssetId(0x29000011u)
                });
                pickupTable.Entries.Add(new PickupTableAsset.Entry
                {
                    PickupHash = 0x29000002u,
                    PickupType = 2,
                    PickupIndex = 4,
                    Flags = 0x0005,
                    Quantity = 10,
                    ModelId = new AssetId(0x29000020u),
                    AnimId = new AssetId(0x29000021u)
                });
                break;
            case ScriptAsset script:
                script.ScaleFactor = 1.25f;
                script.Loop = true;
                script.Events.Add(new ScriptAsset.ScriptEvent
                {
                    Time = 0.75f,
                    WidgetId = new AssetId(0x2A000001u),
                    ParamEvent = 3u,
                    Param = ImmutableArray.Create<Parameter>(
                        new FloatParameter(2.5f),
                        new IntParameter(11),
                        new AssetIdParameter(new AssetId(0x2A000002u)),
                        new FloatParameter(-0.5f)),
                    ParamWidgetId = new AssetId(0x2A000003u),
                    Enabled = true
                });
                script.Events.Add(new ScriptAsset.ScriptEvent
                {
                    Time = 2.0f,
                    WidgetId = new AssetId(0x2A000011u),
                    ParamEvent = 4u,
                    Param = ImmutableArray.Create<Parameter>(
                        new IntParameter(1),
                        new IntParameter(2),
                        new IntParameter(3),
                        new IntParameter(4)),
                    ParamWidgetId = new AssetId(0x2A000013u),
                    Enabled = false
                });
                break;
            case AnimationTableAsset animTable:
                // EvilHop v0.7.0 preserves the trailing RawData index matrix via unparsed tail;
                // place a 1x1 raw index (0) immediately after the structured header/raw/files/states.
                uint rawDataOffset = game == GameVersion.N100F ? 80u : 88u;
                animTable.ConstructFunc = 1u;
                animTable.Raw.Add(new AssetId(0x2B000001u));
                animTable.Raw.Add(new AssetId(0x2B000002u));
                animTable.Files.Add(new AnimationTableAsset.File
                {
                    Flags = AnimationTableAsset.File.Behavior.Reverse,
                    Duration = 1.5f,
                    TimeOffset = 0.25f,
                    NumAnimsX = 1,
                    NumAnimsY = 1,
                    RawDataOffset = rawDataOffset,
                    Physics = 0,
                    StartPose = 0,
                    EndPose = 0
                });
                animTable.States.Add(new AnimationTableAsset.State
                {
                    StateId = 0x2B000100u,
                    FileIndex = 0u,
                    EffectCount = 0u,
                    EffectOffset = rawDataOffset,
                    Speed = 1.25f,
                    SubStateId = 0u,
                    SubStateCount = 0u
                });
                animTable.SetUnparsedTail(new byte[4]);
                break;
            case CreditsAsset credits:
                credits.Duration = 12.0f;
                var preset = new CreditsAsset.Preset
                {
                    Index = 0,
                    Alignment = CreditsAsset.Alignment.Center,
                    Delay = 0.5f,
                    InnerSpacing = 4.0f
                };
                preset.Textboxes.Add(new CreditsAsset.Textbox
                {
                    Font = 1u,
                    Color = new Rgba(1.0f, 0.9f, 0.8f, 1.0f),
                    CharSize = new Vector2(12.0f, 16.0f),
                    CharSpacing = new Vector2(1.0f, 2.0f),
                    Size = new Vector2(320.0f, 48.0f)
                });
                preset.Textboxes.Add(new CreditsAsset.Textbox
                {
                    Font = 1u,
                    Color = new Rgba(0.2f, 0.2f, 0.2f, 1.0f),
                    CharSize = new Vector2(12.0f, 16.0f),
                    CharSpacing = new Vector2(1.0f, 2.0f),
                    Size = new Vector2(320.0f, 48.0f)
                });
                var section = new CreditsAsset.Section
                {
                    Duration = 6.0f,
                    Flags = 1u,
                    Start = new Vector2(0.0f, 480.0f),
                    End = new Vector2(0.0f, -64.0f),
                    ScrollRate = 32.0f,
                    Lifetime = 6.0f,
                    FadeInStart = 0.0f,
                    FadeInEnd = 0.5f,
                    FadeOutStart = 5.0f,
                    FadeOutEnd = 6.0f
                };
                section.Presets.Add(preset);
                section.Hunks.Add(new CreditsAsset.Hunk
                {
                    PresetIndex = 0,
                    StartTime = 0.5f,
                    EndTime = 4.5f,
                    Text1 = "IndustrialPark",
                    Text2 = null
                });
                credits.Sections.Add(section);
                break;
            case ProgressScriptAsset progressScript:
                progressScript.Events.Add(new ProgressScriptAsset.ProgressEvent
                {
                    Percent = 0.25f,
                    Flags = ProgressScriptAsset.Behavior.Once,
                    WidgetId = new AssetId(0x2C000001u),
                    ParamEvent = 5u,
                    Param = ImmutableArray.Create<Parameter>(
                        new FloatParameter(0.5f),
                        new IntParameter(7),
                        new AssetIdParameter(new AssetId(0x2C000002u)),
                        new FloatParameter(3.25f)),
                    ParamWidgetId = new AssetId(0x2C000003u)
                });
                progressScript.Events.Add(new ProgressScriptAsset.ProgressEvent
                {
                    Percent = 0.75f,
                    Flags = ProgressScriptAsset.Behavior.None,
                    WidgetId = new AssetId(0x2C000011u),
                    ParamEvent = 6u,
                    Param = ImmutableArray.Create<Parameter>(
                        new IntParameter(10),
                        new IntParameter(20),
                        new IntParameter(30),
                        new IntParameter(40)),
                    ParamWidgetId = new AssetId(0x2C000013u)
                });
                break;

            // Typed DynamicKind codecs (all 19 registered DynamicAsset subclasses)
            case BusStopDynamicAsset busStop:
                busStop.MarkerId = new AssetId(0x31000001u);
                busStop.CameraId = new AssetId(0x31000002u);
                busStop.BusId = new AssetId(0x31000003u);
                busStop.Physical.Character = 1u;
                busStop.Physical.Delay = 2.5f;
                break;
            case EnemySBBucketOTronDynamicAsset bucketOTron:
                bucketOTron.SpawnGroupId = new AssetId(0x32000001u);
                bucketOTron.Physical.SpawnMode = EnemySBBucketOTronDynamicAsset.BucketSpawnMode.Waves;
                bucketOTron.Physical.SpawnDelay = 3.25f;
                bucketOTron.Physical.BucketFlags = 0x5;
                bucketOTron.Physical.MaxSpawn = 6;
                break;
            case EnemySBCastNCrewDynamicAsset castNCrew:
                castNCrew.Position = new Vector3(21.5f, 3.0f, -9.25f);
                break;
            case EnemySBCritterDynamicAsset critter:
                critter.MovePointId = new AssetId(0x33000001u);
                critter.Physical.Unknown1 = 0x12345678u;
                break;
            case EnemySBDennisDynamicAsset dennis:
                dennis.MovePointGroupId = new AssetId(0x34000001u);
                dennis.Physical.Unknown1 = 11u;
                dennis.Physical.Unknown2 = 22u;
                dennis.Physical.Unknown3 = 33u;
                break;
            case EnemySBFrogFishDynamicAsset frogFish:
                frogFish.Physical.Unknown1 = 0x00AA55FFu;
                break;
            case EnemySBMindyDynamicAsset mindy:
                mindy.TaskBoxId = new AssetId(0x35000001u);
                mindy.TextBoxId = new AssetId(0x35000002u);
                mindy.SecondaryTaskBoxId = new AssetId(0x35000003u);
                mindy.Physical.ClamOpenDistance = 12.5f;
                mindy.Physical.ClamCloseDistance = 18.75f;
                mindy.Physical.PrimaryCharacter = 1;
                break;
            case EnemySBNeptuneDynamicAsset neptune:
                neptune.Physical.Unknown1 = 0x11223344u;
                neptune.Physical.Unknown2 = 0x55667788u;
                break;
            case EnemySBStandardDynamicAsset standardEnemy:
                standardEnemy.MovePointId = new AssetId(0x36000001u);
                standardEnemy.MovePointGroupId = new AssetId(0x36000002u);
                standardEnemy.Physical.EnemyFlags = 0x00000007u;
                standardEnemy.Physical.Unknown1 = 1u;
                standardEnemy.Physical.Unknown2 = 2u;
                standardEnemy.Physical.Unknown3 = 3u;
                standardEnemy.Physical.Unknown4 = 4u;
                break;
            case EnemySBSupplyCrateDynamicAsset supplyCrate:
                supplyCrate.MovePointId = new AssetId(0x37000001u);
                break;
            case EnemySBTurretDynamicAsset turret:
                turret.Physical.Unknown1 = 4.5f;
                turret.Physical.Unknown2 = 0x10203040u;
                turret.Physical.Unknown3 = -7;
                turret.Physical.Unknown4 = 0x50607080u;
                turret.Physical.Unknown5 = 0x90A0B0C0u;
                break;
            case FlythroughDynamicAsset flythrough:
                flythrough.FlyId = new AssetId(0x38000001u);
                break;
            case PointerDynamicAsset pointer:
                pointer.Position = new Vector3(7.5f, -2.25f, 19.0f);
                pointer.Yaw = 45.0f;
                pointer.Pitch = 15.0f;
                pointer.Roll = -10.0f;
                break;
            case RaceTimerDynamicAsset raceTimer:
                raceTimer.Physical.CountDown = 1;
                raceTimer.Physical.StartTime = 120;
                raceTimer.Physical.VictoryTime = 45;
                raceTimer.Physical.WarnTime1 = 30.0f;
                raceTimer.Physical.WarnTime2 = 15.0f;
                raceTimer.Physical.WarnTime3 = 5.0f;
                break;
            case RingControlDynamicAsset ringControl:
                ringControl.Physical.Player = 1;
                ringControl.Physical.ModelForRings = new AssetId(0x39000001u);
                ringControl.Physical.DefaultWarningTime = 3.5f;
                ringControl.Physical.NotUsedOffset = 40u;
                ringControl.Physical.Sounds = ImmutableArray.Create(
                    new AssetId(0x39000010u),
                    new AssetId(0x39000011u),
                    new AssetId(0x39000012u),
                    new AssetId(0x39000013u));
                ringControl.Physical.NumNextRingsToShow = 2u;
                ringControl.Rings.Add(new AssetId(0x39000020u));
                ringControl.Rings.Add(new AssetId(0x39000021u));
                ringControl.Rings.Add(new AssetId(0x39000022u));
                break;
            case RingDynamicAsset ring:
                ring.Physical.Location = new Vector3(1.0f, 2.0f, 3.0f);
                ring.Physical.Direction = new Vector3(0.0f, 1.0f, 0.0f);
                ring.Physical.Offset = new Vector3(0.5f, -0.5f, 1.5f);
                ring.Physical.Scale = new Vector3(2.0f, 2.5f, 3.0f);
                ring.Physical.TriggerBoundsType = 1u;
                ring.Physical.Radius = 4.5f;
                ring.Physical.Width = 6.0f;
                ring.Physical.Height = 7.5f;
                ring.Physical.TimeOut = 10.0f;
                ring.Physical.WarningTime = 2.5f;
                ring.Physical.DrivenById = new AssetId(0x3A000001u);
                break;
            case TalkBoxDynamicAsset talkBox:
                talkBox.DialogBoxId = new AssetId(0x3B000001u);
                talkBox.PromptBoxId = new AssetId(0x3B000002u);
                talkBox.QuitBoxId = new AssetId(0x3B000003u);
                talkBox.TrapsPlayer = true;
                talkBox.AllowQuit = true;
                talkBox.TriggerPads = TalkBoxDynamicAsset.PadTriggerMode.Trapped;
                talkBox.AudioEffect = TalkBoxDynamicAsset.AudioEffectKind.FadeMusic;
                talkBox.TeleportTargetId = new AssetId(0x3B000004u);
                talkBox.AutoWait.WaitsForTime = true;
                talkBox.AutoWait.WaitsForPrompt = false;
                talkBox.AutoWait.WaitsForSound = true;
                talkBox.AutoWait.WaitsForEvent = false;
                talkBox.AutoWait.Delay = 2.25f;
                talkBox.AutoWait.EventIndex = 3;
                talkBox.SkipPromptId = new AssetId(0x3B000005u);
                talkBox.NoSkipPromptId = new AssetId(0x3B000006u);
                talkBox.QuitPromptId = new AssetId(0x3B000007u);
                talkBox.NoQuitPromptId = new AssetId(0x3B000008u);
                talkBox.YesNoPromptId = new AssetId(0x3B000009u);
                talkBox.Physical.Pause = 1;
                talkBox.Physical.Page = 2;
                talkBox.Physical.Show = 3;
                talkBox.Physical.Hide = 4;
                break;
            case TaskBoxDynamicAsset taskBox:
                taskBox.MakesPersistent = true;
                taskBox.Loop = false;
                taskBox.StartsEnabled = true;
                taskBox.Retry = true;
                taskBox.TalkBoxId = new AssetId(0x3C000001u);
                taskBox.NextTaskId = new AssetId(0x3C000002u);
                taskBox.Stages = ImmutableArray.Create(
                    new AssetId(0x3C000010u),
                    new AssetId(0x3C000011u),
                    new AssetId(0x3C000012u),
                    new AssetId(0x3C000013u),
                    new AssetId(0x3C000014u),
                    new AssetId(0x3C000015u));
                break;
            case TeleportDynamicAsset teleport:
                teleport.MarkerId = new AssetId(0x3D000001u);
                teleport.LaunchAngle = 90u;
                teleport.TargetId = new AssetId(0x3D000002u);
                teleport.Physical.Opened = 1u;
                if (teleport.Physical.Version >= 2)
                    teleport.Physical.CameraAngle = 180u;
                break;
        }

        return asset;
    }
}
