using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.ArchiveEditors.Dialogs;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using EvilLink = EvilHop.Assets.Link;

namespace IndustrialParkTest.TestInfrastructure;

/// <summary>
/// Deterministic synthetic fixture builders for every EvilHop v0.10.0 Typed AssetType and DynamicKind.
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
            case ShrapnelAsset shrapnel:
                foreach (ShrapnelAsset.FragmentKind kind in CollectionEditorItemFactory.GetValidEvilHopShrapnelKinds(game))
                {
                    var frag = CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(kind, game);
                    frag.Id = new AssetId(0x64000000u + (uint)kind);
                    if (frag.Data.Length > 0)
                    {
                        frag.Data[0] = (byte)((int)kind + 0x10);
                        frag.Data[^1] = (byte)((int)kind + 0x80);
                    }
                    shrapnel.Frags.Add(frag);
                }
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
                // EvilHop v0.9.0 leaves the trailing 0x43-byte OneLiner trailer unmodeled (README.md).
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
                animTable.ConstructFunc = 1u;
                animTable.Raw.Add(new AssetId(0x2B000001u));
                animTable.Raw.Add(new AssetId(0x2B000002u));
                var animFile = new AnimationTableAsset.File
                {
                    Flags = AnimationTableAsset.File.Behavior.Reverse,
                    Duration = 1.5f,
                    TimeOffset = 0.25f,
                    NumAnimsX = 1,
                    NumAnimsY = 1,
                    Physics = 0,
                    StartPose = 0,
                    EndPose = 0
                };
                animFile.RawIndices.Add(0);
                animTable.Files.Add(animFile);
                animTable.States.Add(new AnimationTableAsset.State
                {
                    StateId = 0x2B000100u,
                    FileIndex = 0u,
                    Speed = 1.25f,
                    SubStateId = 0u,
                    SubStateCount = 0u
                });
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

            // EvilHop 0.9.0 newly typed DynamicKind codecs (32 additional DynamicAsset subclasses)
            case CameraPresetDynamicAsset cameraPreset:
                cameraPreset.CheckpointId = new AssetId(0x3E000001u);
                cameraPreset.Physical.PresetFlags = 0x3u;
                cameraPreset.Physical.Location = new Vector3(4.0f, 5.5f, -6.25f);
                cameraPreset.Physical.Yaw = 30.0f;
                cameraPreset.Physical.Pitch = 10.0f;
                cameraPreset.Physical.Roll = -5.0f;
                break;
            case ContextObjectSpringboardDynamicAsset springboard:
                springboard.Physical.Position = new Vector3(2.5f, 1.0f, -3.5f);
                springboard.Physical.Yaw = 15.0f;
                springboard.Physical.Pitch = 5.0f;
                springboard.Physical.Roll = -2.5f;
                springboard.Physical.ModelId = new AssetId(0x3F000001u);
                springboard.Physical.Adjustment = 1.25f;
                springboard.Physical.Top = 1;
                springboard.Physical.SpringboardType = 2;
                springboard.Physical.Size = 1;
                break;
            case EffectFlamethrowerDynamicAsset flamethrower:
                flamethrower.Physical.Position = new Vector3(6.0f, 2.0f, 8.0f);
                flamethrower.Physical.Rotation = new Vector3(0.0f, 1.0f, 0.0f);
                flamethrower.Physical.Visible = 1;
                flamethrower.Physical.OnLength = 2.5f;
                flamethrower.Physical.OffLength = 1.5f;
                flamethrower.Physical.Color = new Rgba(1.0f, 0.5f, 0.1f, 1.0f);
                flamethrower.Physical.Damage = 15;
                flamethrower.Physical.Knockback = 4.0f;
                flamethrower.Physical.DamageRadius = 3.25f;
                break;
            case EffectLightDynamicAsset effectLight:
                effectLight.LightEffectId = new AssetId(0x40000001u);
                effectLight.AttachId = new AssetId(0x40000002u);
                effectLight.LightCardId = new AssetId(0x40000003u);
                effectLight.Physical.LightEffectSpeed = 1.75f;
                effectLight.Physical.LightFlags = 0x5u;
                effectLight.Physical.LightColor = new Rgba(0.8f, 0.9f, 1.0f, 1.0f);
                effectLight.Physical.Center = new Vector3(1.5f, 3.0f, -2.0f);
                effectLight.Physical.Radius = 12.0f;
                effectLight.Physical.LightCardScale = 2.5f;
                break;
            case EffectLightningDynamicAsset lightning:
                lightning.MainTextureId = new AssetId(0x41000001u);
                lightning.BranchTextureId = new AssetId(0x41000002u);
                lightning.SoundId = new AssetId(0x41000003u);
                lightning.SoundHit1Id = new AssetId(0x41000004u);
                lightning.SoundHit2Id = new AssetId(0x41000005u);
                lightning.FollowStartId = new AssetId(0x41000006u);
                lightning.FollowEndId = new AssetId(0x41000007u);
                lightning.Physical.StartPosition = new Vector3(0.0f, 1.0f, 2.0f);
                lightning.Physical.EndPosition = new Vector3(10.0f, 11.0f, 12.0f);
                lightning.Physical.Color = new Rgba(0.7f, 0.85f, 1.0f, 1.0f);
                lightning.Physical.Thickness = 0.5f;
                lightning.Physical.BranchSpeed = 3.5f;
                lightning.Physical.Damage = 20;
                lightning.Physical.KnockBackSpeed = 6.5f;
                lightning.Physical.CollisionEnabled = 1u;
                break;
            case EffectParticleGeneratorDynamicAsset particleGen:
                particleGen.TextureId = new AssetId(0x42000001u);
                particleGen.Physical.GeneratorFlags = 0x1;
                particleGen.Physical.Rate = 25.0f;
                particleGen.Physical.EmitDistance = 50.0f;
                particleGen.Physical.Location = new Vector3(3.0f, 4.0f, 5.0f);
                particleGen.Physical.Yaw = 20.0f;
                particleGen.Physical.Pitch = 10.0f;
                particleGen.Physical.Roll = 5.0f;
                particleGen.Attach = new EffectParticleGeneratorDynamicAsset.AttachData.Fixed();
                particleGen.Motion = new EffectParticleGeneratorDynamicAsset.MotionData.None();
                particleGen.Volume = new EffectParticleGeneratorDynamicAsset.VolumeData.Point();
                particleGen.Settings = new EffectParticleGeneratorDynamicAsset.SystemSettings.Waterfall();
                break;
            case EffectRumbleSphericalEmitterDynamicAsset rumble:
                rumble.EffectId = new AssetId(0x43000001u);
                rumble.Physical.Radius = 15.0f;
                rumble.Physical.Position = new Vector3(5.0f, -1.5f, 7.5f);
                rumble.Physical.OnlyRumbleOnY = 1;
                rumble.Physical.FallOff = 1;
                rumble.Physical.OnlyOnFloor = 1;
                break;
            case EffectScreenWarpDynamicAsset screenWarp:
                screenWarp.Physical.EffectType = 2u;
                screenWarp.Physical.WarpFlags = 0x3u;
                screenWarp.Physical.Position = new Vector3(-4.0f, 2.5f, 9.0f);
                screenWarp.Physical.Radius = 8.0f;
                screenWarp.Physical.Duration = 1.5f;
                screenWarp.Physical.RepeatDelay = 0.75f;
                screenWarp.Physical.Intensity = 0.6f;
                screenWarp.Physical.Frequency = 2.0f;
                screenWarp.Physical.TriggerDistance = 20.0f;
                break;
            case EffectSmokeEmitterDynamicAsset smoke:
                smoke.AttachToId = new AssetId(0x44000001u);
                smoke.TextureId = new AssetId(0x44000002u);
                smoke.Physical.EmitterFlags = 0x3u;
                smoke.Physical.Location = new Vector3(1.0f, 2.0f, 3.0f);
                smoke.Physical.Direction = new Vector3(0.0f, 1.0f, 0.0f);
                smoke.Physical.Scale = new Vector3(1.5f, 1.5f, 1.5f);
                smoke.Physical.TextureRows = 2;
                smoke.Physical.TextureColumns = 2;
                smoke.Physical.Rate = 12.0f;
                smoke.Physical.LifeMin = 0.5f;
                smoke.Physical.LifeMax = 2.0f;
                smoke.Physical.SizeMin = 0.25f;
                smoke.Physical.SizeMax = 1.25f;
                smoke.Physical.VelocityMin = 1.0f;
                smoke.Physical.VelocityMax = 3.0f;
                smoke.Physical.Growth = 0.5f;
                smoke.Physical.VelocityDirection = new Vector3(0.0f, 1.0f, 0.0f);
                smoke.Physical.VelocityDirectionVary = 0.25f;
                smoke.Physical.Wind = 0.1f;
                smoke.Physical.ColorBirth = new Rgba(0.9f, 0.9f, 0.9f, 1.0f);
                smoke.Physical.ColorDeath = new Rgba(0.2f, 0.2f, 0.2f, 0.0f);
                break;
            case EnemyIN2DynamicAsset enemyIn2:
                enemyIn2.EntityFlags = EntityFlags.Visible | EntityFlags.Stackable;
                enemyIn2.Position = new Vector3(11.0f, 2.0f, -13.5f);
                enemyIn2.Angle = new Vector3(0.1f, 0.75f, -0.2f);
                enemyIn2.Scale = new Vector3(1.0f, 1.1f, 0.95f);
                enemyIn2.ColorMultiplier = new Rgba(0.95f, 0.85f, 0.75f, 1.0f);
                enemyIn2.NavigationMeshId = new AssetId(0x45000001u);
                enemyIn2.RespawnCounterId = new AssetId(0x45000002u);
                enemyIn2.SettingsId = new AssetId(0x45000003u);
                enemyIn2.InterestPointerGroupId = new AssetId(0x45000004u);
                enemyIn2.LightKitId = new AssetId(0x45000005u);
                enemyIn2.Physical.NPCFlags = 0x7u;
                break;
            case EnemyNPCGateDynamicAsset npcGate:
                npcGate.TriggerId = new AssetId(0x46000001u);
                npcGate.NPCGroupId = new AssetId(0x46000002u);
                npcGate.Physical.GateFacing = 1u;
                npcGate.Physical.GateFlags = 0x3u;
                break;
            case EnemyNPCWallsDynamicAsset npcWalls:
                npcWalls.WallsGroupId = new AssetId(0x47000001u);
                npcWalls.Physical.WallsFlags = 0x5u;
                break;
            case EnemyRATSSwarmDynamicAsset ratsSwarm:
                ratsSwarm.EntityFlags = EntityFlags.Visible | EntityFlags.Stackable;
                ratsSwarm.Position = new Vector3(-8.5f, 1.25f, 16.0f);
                ratsSwarm.Angle = new Vector3(0.05f, 1.1f, -0.15f);
                ratsSwarm.Scale = new Vector3(1.05f, 1.0f, 0.9f);
                ratsSwarm.ColorMultiplier = new Rgba(0.9f, 0.95f, 0.85f, 1.0f);
                ratsSwarm.LightKitId = new AssetId(0x48000001u);
                ratsSwarm.NPCWallsId = new AssetId(0x48000002u);
                ratsSwarm.Physical.NPCPerception = 2u;
                ratsSwarm.Physical.UpdateDistance = 45.0f;
                ratsSwarm.Physical.NPCFlags = 0x3u;
                ratsSwarm.AttractorId = new AssetId(0x49000001u);
                ratsSwarm.RepellerId = new AssetId(0x49000002u);
                ratsSwarm.LoopSoundId = new AssetId(0x49000003u);
                ratsSwarm.OneShotSoundId = new AssetId(0x49000004u);
                ratsSwarm.Physical.MemberCount = 12;
                ratsSwarm.Physical.SpawnRadius = 6.5f;
                ratsSwarm.Physical.SwarmFlags = 0x1u;
                ratsSwarm.Physical.OneShotSoundMinTime = 1.0f;
                ratsSwarm.Physical.OneShotSoundMaxTime = 4.0f;
                break;
            case EnemyRATSDynamicAsset enemyRats:
                enemyRats.EntityFlags = EntityFlags.Visible | EntityFlags.Stackable;
                enemyRats.Position = new Vector3(-8.5f, 1.25f, 16.0f);
                enemyRats.Angle = new Vector3(0.05f, 1.1f, -0.15f);
                enemyRats.Scale = new Vector3(1.05f, 1.0f, 0.9f);
                enemyRats.ColorMultiplier = new Rgba(0.9f, 0.95f, 0.85f, 1.0f);
                enemyRats.LightKitId = new AssetId(0x48000001u);
                enemyRats.NPCWallsId = new AssetId(0x48000002u);
                enemyRats.Physical.NPCPerception = 2u;
                enemyRats.Physical.UpdateDistance = 45.0f;
                enemyRats.Physical.NPCFlags = 0x3u;
                break;
            case FreezableObjectDynamicAsset freezable:
                freezable.ShrapnelId = new AssetId(0x4A000001u);
                freezable.KilledTargetId = new AssetId(0x4A000002u);
                freezable.DriverId = new AssetId(0x4A000003u);
                freezable.Physical.Position = new Vector3(3.5f, 0.5f, -7.0f);
                freezable.Physical.ModelId = new AssetId(0x4A000004u);
                freezable.Physical.FreezeFlags = 0x3u;
                freezable.Physical.TimeToFreeze = 2.5f;
                freezable.Physical.IceScaleMin = 0.4f;
                break;
            case INPickupDynamicAsset inPickup:
                inPickup.Physical.TypeHash = 0x4B000001u;
                inPickup.Physical.Position = new Vector3(9.0f, 1.5f, -4.0f);
                break;
            case InteractionSwitchLeverDynamicAsset switchLever:
                switchLever.TriggerId = new AssetId(0x4C000001u);
                switchLever.LightId = new AssetId(0x4C000002u);
                switchLever.SparkOffId = new AssetId(0x4C000003u);
                switchLever.SparkOnId = new AssetId(0x4C000004u);
                switchLever.Physical.InitiallyActive = 1;
                switchLever.Physical.Position = new Vector3(-2.0f, 3.0f, 5.5f);
                switchLever.Physical.Yaw = 45.0f;
                switchLever.Physical.ModelId = new AssetId(0x4C000005u);
                switchLever.Physical.OffIdleAnimation = 0x4C000010u;
                switchLever.Physical.OnIdleAnimation = 0x4C000011u;
                switchLever.Physical.SwitchOffAnimation = 0x4C000012u;
                switchLever.Physical.SwitchOnAnimation = 0x4C000013u;
                switchLever.Physical.InitiallyOn = 1;
                break;
            case InterestPointerDynamicAsset interestPointer:
                interestPointer.Physical.Position = new Vector3(4.5f, 6.0f, -1.5f);
                interestPointer.Physical.Yaw = 60.0f;
                interestPointer.Physical.Pitch = 15.0f;
                interestPointer.Physical.Roll = -5.0f;
                interestPointer.Physical.InterestType = 2u;
                break;
            case VentDynamicAsset vent:
                vent.VentTypeId = new AssetId(0x4D000001u);
                vent.Physical.Location = new Vector3(2.0f, 0.0f, 4.0f);
                vent.Physical.Direction = new Vector3(0.0f, 1.0f, 0.0f);
                vent.Physical.LowerLeft = new Vector3(-1.0f, 0.0f, -1.0f);
                vent.Physical.UpperRight = new Vector3(1.0f, 2.0f, 1.0f);
                vent.Physical.BoulderInfluence = 0.75f;
                vent.Physical.VentFlags = 0x3u;
                vent.Physical.IdleTime = 2.0f;
                vent.Physical.WarnTime = 1.0f;
                vent.Physical.DamageTime = 3.0f;
                vent.Physical.DamagePoints = 10;
                break;

            // EvilHop 0.10.0 newly typed DynamicKind codecs (73 additional DynamicAsset subclasses)
            case AnalogDeflectionDynamicAsset analogDeflection:
                analogDeflection.OutputIds = ImmutableArray.Create(new AssetId(0x50000001u), new AssetId(0x50000002u));
                analogDeflection.Physical.Stick = 1u;
                analogDeflection.Physical.Axis = 2u;
                break;
            case AnalogDirectionDynamicAsset analogDirection:
                analogDirection.OutputIds = ImmutableArray.Create(new AssetId(0x50000003u), new AssetId(0x50000004u));
                analogDirection.Physical.Stick = 1u;
                break;
            case AudioConversationDynamicAsset audioConv:
                audioConv.SoundGroupId = new AssetId(0x50000003u);
                break;
            case BoulderGeneratorDynamicAsset boulderGen:
                boulderGen.ObjectId = new AssetId(0x50000004u);
                boulderGen.Physical.Offset = new Vector3(1.0f, 2.0f, 3.0f);
                boulderGen.Physical.OffsetRand = 0.5f;
                boulderGen.Physical.InitialVelocity = new Vector3(0.0f, 4.0f, 5.0f);
                break;
            case BulletMarkDynamicAsset bulletMark:
                bulletMark.TextureId = new AssetId(0x50000005u);
                bulletMark.Physical.Size = 1.5f;
                bulletMark.Physical.Lifetime = 3.0f;
                break;
            case BulletTimeDynamicAsset bulletTime:
                bulletTime.Physical.Frequency = 0.5f;
                bulletTime.Physical.FadeOut = 1.25f;
                bulletTime.Physical.GlobalFlag = 1;
                break;
            case BungeeDropDynamicAsset bungeeDrop:
                bungeeDrop.MarkerId = new AssetId(0x50000006u);
                bungeeDrop.Physical.SetViewAngle = 1u;
                bungeeDrop.Physical.ViewAngle = 45.0f;
                break;
            case BungeeHookDynamicAsset bungeeHook:
                bungeeHook.EntityId = new AssetId(0x50000007u);
                bungeeHook.Physical.Center = new Vector3(2.0f, 3.0f, 4.0f);
                bungeeHook.Physical.AttachDistance = 5.0f;
                bungeeHook.Physical.DetachDistance = 10.0f;
                break;
            case CameraBinaryPOIDynamicAsset camBinaryPoi:
                camBinaryPoi.TargetId = new AssetId(0x50000008u);
                camBinaryPoi.Physical.BinaryFlags = 0x3;
                camBinaryPoi.Physical.TargetRadiusScale = 1.5f;
                camBinaryPoi.Physical.DistanceScale = 2.0f;
                break;
            case CameraParamAssetDynamicAsset camParam:
                camParam.Physical.Position = new Vector3(1.5f, 2.5f, -3.5f);
                camParam.Physical.BlendTime = 0.75f;
                camParam.Physical.StartFov = 60.0f;
                camParam.Physical.EndFov = 75.0f;
                break;
            case CameraTransitionTimeDynamicAsset camTransTime:
                camTransTime.DestinationCameraId = new AssetId(0x50000009u);
                camTransTime.Physical.TransitionType = 1;
                camTransTime.Physical.Time = 1.5f;
                camTransTime.Physical.Acceleration = 0.25f;
                camTransTime.Physical.Deceleration = 0.25f;
                break;
            case CameraTweakDynamicAsset camTweak:
                camTweak.Physical.Priority = 2;
                camTweak.Physical.Time = 1.0f;
                camTweak.Physical.PitchAdjust = 5.0f;
                camTweak.Physical.DistanceAdjust = 2.5f;
                break;
            case CarryingCarryableObjectDynamicAsset carryObj:
                carryObj.EntityFlags = EntityFlags.Visible | EntityFlags.Stackable;
                carryObj.Position = new Vector3(1.0f, 2.0f, 3.0f);
                carryObj.Angle = new Vector3(0.1f, 0.2f, 0.3f);
                carryObj.Scale = new Vector3(1.0f, 1.0f, 1.0f);
                carryObj.ColorMultiplier = new Rgba(1.0f, 0.9f, 0.8f, 1.0f);
                carryObj.PropertyId = new AssetId(0x5000000Au);
                break;
            case CarryingCarryablePropertyDynamicAsset carryProp:
                carryProp.Physical.ShrapnelId = new AssetId(0x5000000Bu);
                carryProp.Physical.AnimCode = 2u;
                carryProp.Physical.DestroyDrop = 1;
                break;
            case CheckpointDynamicAsset checkpoint:
                checkpoint.TriggerId = new AssetId(0x5000000Cu);
                checkpoint.ScriptId = new AssetId(0x5000000Du);
                checkpoint.CameraId = new AssetId(0x5000000Eu);
                checkpoint.Physical.Number = 3u;
                break;
            case ContextObjectPoleSwingDynamicAsset poleSwing:
                poleSwing.PoleId = new AssetId(0x5000000Fu);
                poleSwing.Physical.Length = 4.5f;
                break;
            case ContextObjectTightropeDynamicAsset tightrope:
                tightrope.CurveId = new AssetId(0x50000010u);
                tightrope.Physical.ObjectId = new AssetId(0x50000011u);
                tightrope.Physical.FallBelow = 1;
                tightrope.Physical.TightropeFlags = 0x3;
                break;
            case DashCameraSplineDynamicAsset dashCamSpline:
                dashCamSpline.SplineId = new AssetId(0x50000012u);
                break;
            case EffectGrassDynamicAsset effectGrass:
                effectGrass.MeshId = new AssetId(0x50000013u);
                effectGrass.ModelId = new AssetId(0x50000014u);
                effectGrass.Physical.Orient = 1;
                effectGrass.Physical.WidthScale = 1.25f;
                effectGrass.Physical.HeightScale = 1.5f;
                break;
            case EffectLensFlareElementDynamicAsset lensFlareElem:
                lensFlareElem.TextureId = new AssetId(0x50000015u);
                lensFlareElem.Physical.Position = 0.5f;
                lensFlareElem.Physical.Width = 2.0f;
                lensFlareElem.Physical.Height = 2.0f;
                break;
            case EffectLensFlareSourceDynamicAsset lensFlareSrc:
                lensFlareSrc.Physical.ObjectId = new AssetId(0x50000016u);
                lensFlareSrc.Physical.ElementId = new AssetId(0x50000017u);
                lensFlareSrc.Physical.ElementCount = 3u;
                lensFlareSrc.Physical.Size = 4.0f;
                lensFlareSrc.Physical.Intensity = 0.8f;
                break;
            case EffectLightEffectFlickerDynamicAsset lightFlicker:
                lightFlicker.Physical.MaxColorVariation = new Rgba(0.2f, 0.3f, 0.4f, 1.0f);
                lightFlicker.Physical.FlickerRate = 5.0f;
                lightFlicker.Physical.BlendTime = 0.25f;
                break;
            case EffectLightEffectStrobeDynamicAsset lightStrobe:
                lightStrobe.Physical.MinColor = new Rgba(0.1f, 0.1f, 0.1f, 1.0f);
                lightStrobe.Physical.FadeUpTime = 0.5f;
                lightStrobe.Physical.FadeDownTime = 0.5f;
                lightStrobe.Physical.TimeMax = 2.0f;
                break;
            case EffectRumbleDynamicAsset effectRumble:
                effectRumble.Physical.Time = 1.25f;
                effectRumble.Physical.Intensity = 0.75f;
                effectRumble.Physical.RumbleId = 4u;
                effectRumble.Physical.Priority = 2;
                break;
            case EffectScreenFadeDynamicAsset screenFade:
                screenFade.Physical.Destination = new Rgba(0.0f, 0.0f, 0.0f, 1.0f);
                screenFade.Physical.FadeDownTime = 0.5f;
                screenFade.Physical.WaitTime = 1.0f;
                screenFade.Physical.FadeUpTime = 0.5f;
                break;
            case EffectSparkEmitterDynamicAsset sparkEmitter:
                sparkEmitter.AttachToId = new AssetId(0x50000018u);
                sparkEmitter.SoundId = new AssetId(0x50000019u);
                sparkEmitter.Physical.UpdateDistance = 30.0f;
                sparkEmitter.Physical.Position = new Vector3(1.0f, 2.0f, 3.0f);
                sparkEmitter.Physical.SparkCount = 8;
                sparkEmitter.Physical.Period = 0.5f;
                break;
            case EffectSplashDynamicAsset effectSplash:
                effectSplash.SoundGroupId = new AssetId(0x5000001Au);
                effectSplash.Physical.Position = new Vector3(2.0f, 0.5f, -4.0f);
                effectSplash.Physical.MotionType = 1u;
                break;
            case EffectSpotlightDynamicAsset spotlight:
                spotlight.AttachToId = new AssetId(0x5000001Bu);
                spotlight.TargetId = new AssetId(0x5000001Cu);
                spotlight.Physical.SpotlightFlags = 0x3u;
                spotlight.Physical.Radius = 6.0f;
                spotlight.Physical.ViewAngle = 35.0f;
                spotlight.Physical.MaxDist = 25.0f;
                break;
            case EffectUberLaserDynamicAsset uberLaser:
                uberLaser.StartMarkerId = new AssetId(0x5000001Du);
                uberLaser.EndMarkerId = new AssetId(0x5000001Eu);
                uberLaser.Physical.Time = 2.5f;
                break;
            case EffectWaterBodyDynamicAsset waterBody:
                waterBody.BodyId = new AssetId(0x5000001Fu);
                waterBody.RefractionFacadeId = new AssetId(0x50000020u);
                waterBody.ReflectionFacadeId = new AssetId(0x50000021u);
                waterBody.Physical.WaterFlags = 0x5u;
                break;
            case FlameEmitterDynamicAsset flameEmitter:
                flameEmitter.SoundId = new AssetId(0x50000022u);
                flameEmitter.DriverId = new AssetId(0x50000023u);
                flameEmitter.Physical.EmitterFlags = 0x3u;
                flameEmitter.Physical.Location = new Vector3(1.0f, 2.0f, 3.0f);
                flameEmitter.Physical.Direction = new Vector3(0.0f, 1.0f, 0.0f);
                flameEmitter.Physical.Scale = new Vector3(1.5f, 1.5f, 1.5f);
                flameEmitter.Physical.Damage = 10.0f;
                break;
            case GrappleDynamicAsset grapple:
                grapple.ObjectId = new AssetId(0x50000024u);
                grapple.Physical.Offset = new Vector3(0.0f, 1.5f, 0.0f);
                grapple.Physical.GrappleFlags = 0x1u;
                break;
            case HangableDynamicAsset hangable:
                hangable.ObjectId = new AssetId(0x50000025u);
                hangable.Physical.Pivot = new Vector3(0.0f, 2.0f, 0.0f);
                hangable.Physical.HangHandle = new Vector3(0.0f, -1.0f, 0.0f);
                hangable.Physical.OnGravity = 9.8f;
                break;
            case HUDCompassObjectDynamicAsset compassObj:
                compassObj.ObjectId = new AssetId(0x50000026u);
                compassObj.TextureId = new AssetId(0x50000027u);
                compassObj.CompassSystemId = new AssetId(0x50000028u);
                compassObj.Physical.Location = new Vector3(3.0f, 4.0f, 5.0f);
                break;
            case HUDCompassSystemDynamicAsset compassSys:
                compassSys.TextureId = new AssetId(0x50000029u);
                compassSys.Physical.Radius = 50.0f;
                compassSys.Physical.CenterX = 100.0f;
                compassSys.Physical.CenterY = 80.0f;
                compassSys.Physical.MaxDistance = 200.0f;
                break;
            case HUDDynamicAsset hud:
                hud.Physical.Location = new Vector3(10.0f, 20.0f, 0.0f);
                hud.Physical.Size = new Vector3(64.0f, 32.0f, 1.0f);
                if (hud is HUDImageDynamicAsset hudImage)
                    hudImage.TextureId = new AssetId(0x5000002Au);
                else if (hud is HUDModelDynamicAsset hudModel)
                    hudModel.ModelId = new AssetId(0x5000002Bu);
                else if (hud is HUDTextDynamicAsset hudText)
                {
                    hudText.TextBoxId = new AssetId(0x5000002Cu);
                    hudText.TextId = new AssetId(0x5000002Du);
                }
                else if (hud is HUDMeterDynamicAsset hudMeter)
                {
                    hudMeter.StartIncrementSoundId = new AssetId(0x5000002Eu);
                    hudMeter.Physical.StartValue = 50.0f;
                    hudMeter.Physical.MaxValue = 100.0f;
                }
                break;
            case IncrediblesIconDynamicAsset icon:
                icon.Physical.Position = new Vector3(2.0f, 3.0f, 4.0f);
                icon.Physical.Yaw = 30.0f;
                icon.Physical.Radius = 2.5f;
                icon.Physical.IconFlags = 0x1u;
                break;
            case InteractionLaunchDynamicAsset launch:
                launch.LaunchObjectId = new AssetId(0x5000002Fu);
                launch.TargetId = new AssetId(0x50000030u);
                launch.Physical.Gravity = 9.8f;
                launch.Physical.Height = 5.0f;
                break;
            case InteractionLiftDynamicAsset lift:
                lift.TriggerId = new AssetId(0x50000031u);
                lift.StartsActive = true;
                lift.LiftObjectId = new AssetId(0x50000032u);
                break;
            case InteractionTurnDynamicAsset turn:
                turn.ForwardScriptId = new AssetId(0x50000033u);
                turn.TurnObjectId = new AssetId(0x50000034u);
                turn.Physical.Increment = 90.0f;
                turn.Physical.TurnRate = 45.0f;
                break;
            case JSPExtraDataDynamicAsset jspExtra:
                jspExtra.JSPId = new AssetId(0x50000035u);
                jspExtra.GroupId = new AssetId(0x50000036u);
                break;
            case LaserBeamDynamicAsset laserBeam:
                laserBeam.AttachToId = new AssetId(0x50000037u);
                laserBeam.TargetId = new AssetId(0x50000038u);
                laserBeam.Physical.BeamFlags = 0x3u;
                laserBeam.Physical.Origin = new Vector3(1.0f, 2.0f, 3.0f);
                laserBeam.Physical.Speed = 12.0f;
                break;
            case LogicFunctionGeneratorDynamicAsset funcGen:
                funcGen.Physical.StartCycleWidth = 1.0f;
                funcGen.Physical.MiddleCycleWidth = 2.0f;
                funcGen.Physical.EndCycleWidth = 3.0f;
                break;
            case LogicMissionDynamicAsset mission:
                mission.TaskIds = mission.TaskIds.SetItem(0, new AssetId(0x50000039u));
                mission.Physical.OnceOnly = 1;
                mission.Physical.ExternalLoadId = new AssetId(0x5000003Au);
                break;
            case LogicReferenceDynamicAsset logicRef:
                logicRef.InitialId = new AssetId(0x5000003Bu);
                break;
            case LogicTaskDynamicAsset logicTask:
                logicTask.Physical.CheckpointId = new AssetId(0x5000003Cu);
                logicTask.Physical.Required = 1;
                break;
            case NPCCoverPointDynamicAsset coverPoint:
                coverPoint.ObjectId = new AssetId(0x5000003Du);
                coverPoint.Physical.Location = new Vector3(4.0f, 0.0f, -2.0f);
                coverPoint.Physical.DirectionYaw = 90.0f;
                break;
            case NPCGroupDynamicAsset npcGroup:
                npcGroup.Physical.MaxAttackers = 4;
                break;
            case NPCNPCCustomAVDynamicAsset npcCustomAv:
                npcCustomAv.Physical.AnimationId = 0x5000003Eu;
                npcCustomAv.Physical.AnimationDelay = 0.5f;
                npcCustomAv.Physical.SoundGroupId = new AssetId(0x5000003Fu);
                break;
            case NPCSettingsDynamicAsset npcSettings:
                npcSettings.Physical.BasisType = 1u;
                npcSettings.Physical.AllowDetect = 1;
                npcSettings.Physical.AllowPatrol = 1;
                break;
            case PourWidgetDynamicAsset pourWidget:
                pourWidget.FillInputId = new AssetId(0x50000040u);
                pourWidget.ScoreCounterId = new AssetId(0x50000041u);
                pourWidget.Physical.Volume = 10.0f;
                pourWidget.Physical.FillFlowRate = 2.0f;
                break;
            case RbandCameraAssetDynamicAsset rbandCam:
                rbandCam.Physical.SpringLength = 5.0f;
                rbandCam.Physical.SpringConstant = 10.0f;
                rbandCam.Physical.DampConstant = 2.0f;
                break;
            case RubbleGeneratorDynamicAsset rubbleGen:
                rubbleGen.SpawnFromId = new AssetId(0x50000042u);
                rubbleGen.SpawnToId = new AssetId(0x50000043u);
                rubbleGen.Physical.GeneratorFlags = 0x1u;
                rubbleGen.Physical.SpawnRate = 3.0f;
                rubbleGen.Physical.SpawnLimit = 10u;
                break;
            case TaxiDynamicAsset taxi:
                taxi.MarkerId = new AssetId(0x50000044u);
                taxi.CameraId = new AssetId(0x50000045u);
                taxi.PortalId = new AssetId(0x50000046u);
                taxi.TaxiId = new AssetId(0x50000047u);
                break;
            case TextBoxDynamicAsset textBox:
                textBox.TextId = new AssetId(0x50000048u);
                textBox.Physical.BoundsPosition = new Vector2(0.1f, 0.2f);
                textBox.Physical.BoundsSize = new Vector2(0.8f, 0.3f);
                textBox.Physical.Font = 2u;
                break;
            case TrainCarDynamicAsset trainCar:
                trainCar.EntityFlags = EntityFlags.Visible | EntityFlags.Stackable;
                trainCar.Position = new Vector3(5.0f, 1.0f, -3.0f);
                trainCar.Angle = new Vector3(0.0f, 0.5f, 0.0f);
                trainCar.Scale = new Vector3(1.0f, 1.0f, 1.0f);
                trainCar.ColorMultiplier = new Rgba(1.0f, 1.0f, 1.0f, 1.0f);
                trainCar.ParentCarId = new AssetId(0x50000049u);
                trainCar.Physical.InitialU = 0.25f;
                break;
            case TrainJunctionDynamicAsset trainJunction:
                trainJunction.InSplineId = new AssetId(0x5000004Au);
                trainJunction.OutSpline1Id = new AssetId(0x5000004Bu);
                trainJunction.Physical.InIsFromForward = 1;
                trainJunction.Physical.Out1IsForward = 1;
                break;
            case TurretDynamicAsset turret:
                turret.BaseObjectId = new AssetId(0x5000004Cu);
                turret.GunObjectId = new AssetId(0x5000004Du);
                turret.Physical.YawRange = 90.0f;
                turret.Physical.YawSpeed = 45.0f;
                turret.Physical.PitchRange = 30.0f;
                break;
            case TwiddlerDynamicAsset twiddler:
                twiddler.TwiddleeId = new AssetId(0x5000004Eu);
                twiddler.Physical.TwiddlerType = 1u;
                twiddler.Physical.Axis = 2u;
                twiddler.Physical.InputMax = 1.0f;
                twiddler.Physical.OutputMax = 10.0f;
                break;
            case UIDynamicAsset ui:
                ui.SelectedMotionId = new AssetId(0x5000004Fu);
                ui.Physical.Position = new Vector3(10.0f, 20.0f, 0.0f);
                ui.Physical.Width = 100.0f;
                ui.Physical.Height = 50.0f;
                ui.Physical.UIFlags = 0x1u;
                ui.Physical.Brightness = 255;
                if (ui is UIImageDynamicAsset uiImage)
                    uiImage.TextureId = new AssetId(0x50000050u);
                else if (ui is UIModelDynamicAsset uiModel)
                    uiModel.Physical.ModelId = new AssetId(0x50000051u);
                else if (ui is UITextDynamicAsset uiText)
                {
                    uiText.TextId = new AssetId(0x50000052u);
                    uiText.Physical.Font = 1;
                }
                break;
            case VentTypeDynamicAsset ventType:
                ventType.IdleEmitterId = new AssetId(0x50000053u);
                ventType.IdleSoundId = new AssetId(0x50000054u);
                ventType.WarnEmitterId = new AssetId(0x50000055u);
                ventType.DamageEmitterId = new AssetId(0x50000056u);
                break;
        }

        return asset;
    }
}
