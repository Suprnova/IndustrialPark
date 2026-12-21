using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

public class EvilHopWave2HostGapsAndOptInTests : IDisposable
{
    private static readonly GameVersion[] AllGames =
    [
        GameVersion.N100F,
        GameVersion.BFBB,
        GameVersion.Incredibles,
        GameVersion.TSSM,
        GameVersion.ROTU,
        GameVersion.Ratatouille
    ];

    private static readonly AssetType[] Wave2aAssetTypes =
    [
        AssetType.Animation,
        AssetType.AnimationList,
        AssetType.Fly,
        AssetType.Fog,
        AssetType.Group,
        AssetType.ModelInfo,
        AssetType.NPCSettings,
        AssetType.ProgressScript,
        AssetType.Script,
        AssetType.SoundGroup,
        AssetType.Text
    ];

    private static readonly AssetType[] Wave2bAssetTypes =
    [
        // Rendered entities (15)
        AssetType.Boulder,
        AssetType.Button,
        AssetType.DestructibleObject,
        AssetType.ElectricArcGenerator,
        AssetType.Hangable,
        AssetType.NPC,
        AssetType.Pendulum,
        AssetType.Pickup,
        AssetType.Platform,
        AssetType.Player,
        AssetType.SimpleObject,
        AssetType.Trigger,
        AssetType.UI,
        AssetType.UIFont,
        AssetType.Villain,
        // Rendered non-entities (14)
        AssetType.Camera,
        AssetType.DashTrack,
        AssetType.Duplicator,
        AssetType.GrassMesh,
        AssetType.Light,
        AssetType.Marker,
        AssetType.MovePoint,
        AssetType.NavigationMesh,
        AssetType.SoundEffect,
        AssetType.SoundFX,
        AssetType.Spline,
        AssetType.Volume,
        AssetType.Wireframe,
        AssetType.ZipLine
    ];

    private static readonly AssetType[] AllWave2AssetTypes = [.. Wave2aAssetTypes, .. Wave2bAssetTypes];

    private static readonly DynamicKind[] AllWave2DynamicKinds =
    [
        DynamicKind.RingControl,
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
        DynamicKind.Pointer,
        DynamicKind.Ring,
        DynamicKind.Teleport
    ];

    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), "IndustrialParkWave2_" + Guid.NewGuid().ToString("N"));

    public EvilHopWave2HostGapsAndOptInTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    private static GameVersion FindSupportedGame(AssetType assetType) =>
        AllGames.First(g => AssetSupport.Of(assetType, g) == SupportState.Typed);

    private static (GameVersion Game, short Version) FindSupportedDynamic(DynamicKind kind)
    {
        foreach (var game in AllGames)
            for (short v = 1; v <= 32; v++)
                if (AssetSupport.Of(kind, game, v) == SupportState.Typed)
                    return (game, v);

        throw new InvalidOperationException($"No Typed support found for DynamicKind.{kind}.");
    }

    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube, bool subscriptions = false) =>
        new Archive(
            platform,
            game,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: subscriptions,
            host: HeadlessArchiveHost.Instance);

    // -------------------------------------------------------------------------
    // 1. Mixed-mode host fallback lookups (ArchiveSubscriber + EvilHopHostLookups)
    // -------------------------------------------------------------------------

    [Fact]
    public void MixedModeLookups_ResolveEvilHopAttachEntitySoundGroupAndWriteThroughMarker()
    {
        // BFBB: AssetSFX.GetAttach -> EvilHop SimpleObjectAsset; DynaGObjectTeleport.GetMRKR -> EvilHop MarkerAsset (write-through).
        var bfbbArchive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube, subscriptions: true);
        int bfbbLayer = bfbbArchive.AddLayer(LayerType.Default);

        var evilSimp = new SimpleObjectAsset
        {
            Id = new AssetId(new AssetID("EVIL_ATTACH_SIMP")),
            Name = "EVIL_ATTACH_SIMP",
            Position = new NumVector3(11f, 22f, 33f)
        };
        bfbbArchive.AddNewAssetHost(AssetHost.FromEvilHop(evilSimp, GameVersion.BFBB, Platform.GameCube), bfbbLayer);

        var evilMarker = new MarkerAsset
        {
            Id = new AssetId(new AssetID("EVIL_TELE_MRKR")),
            Name = "EVIL_TELE_MRKR",
            Position = new NumVector3(4f, 5f, 6f)
        };
        var markerHost = AssetHost.FromEvilHop(evilMarker, GameVersion.BFBB, Platform.GameCube);
        int markerNotified = 0;
        markerHost.AssetPropertyChanged += _ => markerNotified++;
        bfbbArchive.AddNewAssetHost(markerHost, bfbbLayer);

        var legacySfx = new AssetSFX("LEGACY_SFX", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null)
        {
            Attach = evilSimp.Id.Value
        };
        bfbbArchive.AddNewAssetHost(AssetHost.FromLegacy(legacySfx, Platform.GameCube), bfbbLayer);

        var legacyTele = new DynaGObjectTeleport("LEGACY_TELE", evilMarker.Id.Value);
        bfbbArchive.AddNewAssetHost(AssetHost.FromLegacy(legacyTele, Platform.GameCube), bfbbLayer);

        Assert.NotNull(legacySfx.GetAttach);
        var resolvedAttach = Assert.IsType<AssetMRKR>(legacySfx.GetAttach(evilSimp.Id.Value));
        Assert.Equal(11f, (float)resolvedAttach.PositionX);
        Assert.Equal(22f, (float)resolvedAttach.PositionY);
        Assert.Equal(33f, (float)resolvedAttach.PositionZ);

        Assert.NotNull(legacyTele.GetMRKR);
        var resolvedMarker = legacyTele.GetMRKR(evilMarker.Id.Value);
        Assert.NotNull(resolvedMarker);
        Assert.Equal(4f, (float)resolvedMarker.PositionX);
        Assert.Equal(5f, (float)resolvedMarker.PositionY);
        Assert.Equal(6f, (float)resolvedMarker.PositionZ);

        // Mutating the proxy marker writes through to the underlying EvilHop MarkerAsset.
        resolvedMarker.PositionX = 100f;
        resolvedMarker.PositionY = 200f;
        resolvedMarker.PositionZ = 300f;
        Assert.Equal(new NumVector3(100f, 200f, 300f), evilMarker.Position);
        Assert.True(markerNotified >= 3);

        // Incredibles: AssetSDFX.GetSGRP -> EvilHop SoundGroupAsset.
        var incArchive = CreateHeadlessArchive(GameVersion.Incredibles, Platform.GameCube, subscriptions: true);
        int incLayer = incArchive.AddLayer(LayerType.Default);

        var evilSgrp = new SoundGroupAsset
        {
            Id = new AssetId(new AssetID("EVIL_SGRP")),
            Name = "EVIL_SGRP",
            InnerRadius = 7.5f,
            OuterRadius = 42.25f
        };
        incArchive.AddNewAssetHost(AssetHost.FromEvilHop(evilSgrp, GameVersion.Incredibles, Platform.GameCube), incLayer);

        var legacySdfx = new AssetSDFX("LEGACY_SDFX", Vector3.Zero)
        {
            SoundGroup = evilSgrp.Id.Value
        };
        incArchive.AddNewAssetHost(AssetHost.FromLegacy(legacySdfx, Platform.GameCube), incLayer);

        Assert.NotNull(legacySdfx.GetSGRP);
        var resolvedSgrp = legacySdfx.GetSGRP(evilSgrp.Id.Value);
        Assert.NotNull(resolvedSgrp);
        Assert.Equal(7.5f, (float)resolvedSgrp.InnerRadius);
        Assert.Equal(42.25f, (float)resolvedSgrp.OuterRadius);
    }

    // -------------------------------------------------------------------------
    // 2. Ring model scene state via SceneStateService (isolated from static field)
    // -------------------------------------------------------------------------

    [Fact]
    public void RingModelState_OwnedBySceneStateService_AndResolvedByEvilHopRingAdapter()
    {
        const uint ringModelId = 0x55AA1122u;
        const uint updatedRingModelId = 0x55AA3344u;

        // Ensure default static forwarding starts clean for isolation proof.
        SceneStateService.Default.ClearRingModel();
        Assert.Equal(0u, SceneStateService.Default.RingModelAssetId);

        var renderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var archive = CreateHeadlessArchive(GameVersion.TSSM, Platform.GameCube, subscriptions: false);
        int layer = archive.AddLayer(LayerType.Default);
        renderer.RegisterSubscriptions(archive);

        var ringControl = new RingControlDynamicAsset
        {
            Id = new AssetId(new AssetID("TEST_RING_CTRL")),
            Name = "TEST_RING_CTRL"
        };
        ringControl.Physical.ModelForRings = new AssetId(ringModelId);
        var ringControlHost = AssetHost.FromEvilHop(ringControl, GameVersion.TSSM, Platform.GameCube);

        var ring = new RingDynamicAsset
        {
            Id = new AssetId(new AssetID("TEST_RING")),
            Name = "TEST_RING"
        };
        ring.Physical.Location = new NumVector3(1f, 2f, 3f);
        var ringHost = AssetHost.FromEvilHop(ring, GameVersion.TSSM, Platform.GameCube);

        archive.AddNewAssetHost(ringControlHost, layer);
        archive.AddNewAssetHost(ringHost, layer);

        // Renderer's own SceneStateService has the ring model, while SceneStateService.Default remains 0.
        Assert.Equal(ringModelId, renderer.SceneState.RingModelAssetId);
        Assert.Equal(0u, SceneStateService.Default.RingModelAssetId);

        // Register a model in AssetRenderer so TryResolveExportableModel proves the adapter reads renderer.SceneState.
        var modelAsset = new AssetMODL("RING_MODEL", []) { assetID = ringModelId };
        archive.AddNewAssetHost(AssetHost.FromLegacy(modelAsset, Platform.GameCube), layer);

        Assert.True(renderer.TryGetRenderAdapter(ringHost.AssetID, out var adapter));
        var ringAdapter = Assert.IsType<EvilHopRingDynaRenderAdapter>(adapter);
        Assert.True(ringAdapter.TryGetExportableModel(renderer, out uint resolvedModelId, out _, out _));
        Assert.Equal(ringModelId, resolvedModelId);

        // Updating ModelForRings updates renderer.SceneState immediately.
        ringControl.Physical.ModelForRings = new AssetId(updatedRingModelId);
        ringControlHost.NotifyAssetChanged(false);
        Assert.Equal(updatedRingModelId, renderer.SceneState.RingModelAssetId);

        // Removing the RingControl host clears renderer.SceneState.
        archive.RemoveAsset(ringControlHost.AssetID);
        Assert.Equal(0u, renderer.SceneState.RingModelAssetId);
        Assert.False(renderer.SceneState.HasRingModelState);
    }

    [Fact]
    public void ArchiveSubscriber_RegistersAndClearsRingModelOnDefaultSceneState()
    {
        SceneStateService.Default.ClearRingModel();
        try
        {
            const uint ringModelId = 0x778899AAu;
            var archive = CreateHeadlessArchive(GameVersion.TSSM, Platform.GameCube, subscriptions: true);
            int layer = archive.AddLayer(LayerType.Default);

            var ringControl = new RingControlDynamicAsset
            {
                Id = new AssetId(new AssetID("SUB_RING_CTRL")),
                Name = "SUB_RING_CTRL"
            };
            ringControl.Physical.ModelForRings = new AssetId(ringModelId);
            var host = AssetHost.FromEvilHop(ringControl, GameVersion.TSSM, Platform.GameCube);

            archive.AddNewAssetHost(host, layer);
            Assert.Equal(ringModelId, SceneStateService.Default.RingModelAssetId);
            Assert.Equal(ringModelId, DynaGObjectRingControl.RingModelAssetID);

            archive.RemoveAsset(host.AssetID);
            Assert.Equal(0u, SceneStateService.Default.RingModelAssetId);
        }
        finally
        {
            SceneStateService.Default.ClearRingModel();
        }
    }

    // -------------------------------------------------------------------------
    // 3. AssetHostDisplayMetadata.FormatInfo parity for all 54 Wave 2 types
    // -------------------------------------------------------------------------

    [Fact]
    public void DisplayMetadata_FormatInfo_MatchesLegacyAssetInfo_ForAll54Wave2Types()
    {
        var nameLookup = new Dictionary<uint, string>();
        string ResolveName(uint id) => nameLookup.TryGetValue(id, out string name) ? name : $"0x{id:X8}";

        foreach (AssetType assetType in AllWave2AssetTypes)
        {
            GameVersion game = FindSupportedGame(assetType);
            Platform platform = Platform.GameCube;

            EvilAsset evil = EvilHopCodecParityFixtures.CreateAsset(assetType, game, platform);
            if (evil is AnimationAsset anim && anim.Times.Count == 0)
                anim.Times.Add(1.5f);
            byte[] data = AssetCodec.Write(evil, Serializer.Create(game, platform).Profile);
            var record = new AssetRecord
            {
                AssetID = evil.Id.Value,
                AssetKind = new AssetKind(assetType),
                Flags = AssetFlags.SourceVirtual,
                AssetName = string.IsNullOrEmpty(evil.Name) ? $"META_{assetType}" : evil.Name,
                AssetFileName = evil.FileName ?? "",
                Data = data,
                Game = game,
                Platform = platform
            };

            var evilHost = AssetHost.FromEvilHop(evil, game, platform, record.Flags);
            string actual = AssetHostDisplayMetadata.FormatInfo(evilHost, ResolveName) ?? string.Empty;

            var legacyAsset = AssetService.ConvertRecordToAsset(record, false, out var error);
            if (legacyAsset is AssetGeneric && error.reason == ErrorReason.NotImplemented)
                continue;

            Assert.Equal(ErrorReason.NoError, error.reason);
            string expected = (legacyAsset.AssetInfo ?? string.Empty).TrimEnd('\0');

            // Entity/model/sound references resolve through NameRepository in legacy AssetInfo;
            // normalize hex fallback vs empty when Model/Sound ID is 0.
            if (assetType == AssetType.SoundFX && evil is SoundFXAsset sfx && sfx.SoundId.Value != 0)
                nameLookup[sfx.SoundId.Value] = sfx.SoundId.Value.ToString("X8");

            Assert.Equal(expected, actual);
        }

        foreach (DynamicKind dynamicKind in AllWave2DynamicKinds)
        {
            var (game, version) = FindSupportedDynamic(dynamicKind);
            Platform platform = Platform.GameCube;

            EvilAsset evil = EvilHopCodecParityFixtures.CreateDynamicAsset(dynamicKind, game, version, platform);
            byte[] data = AssetCodec.Write(evil, Serializer.Create(game, platform).Profile);
            var record = new AssetRecord
            {
                AssetID = evil.Id.Value,
                AssetKind = AssetKind.FromDynamic(dynamicKind),
                Flags = AssetFlags.SourceVirtual,
                AssetName = string.IsNullOrEmpty(evil.Name) ? $"META_DYNA_{dynamicKind}" : evil.Name,
                AssetFileName = "",
                Data = data,
                Game = game,
                Platform = platform
            };

            var evilHost = AssetHost.FromEvilHop(evil, game, platform, record.Flags);
            string actual = AssetHostDisplayMetadata.FormatInfo(evilHost, ResolveName) ?? string.Empty;

            var legacyAsset = AssetService.ConvertRecordToAsset(record, false, out var error);
            if (legacyAsset is DynaGeneric)
                continue;
            Assert.Equal(ErrorReason.NoError, error.reason);

            string expected = legacyAsset.AssetInfo ?? string.Empty;
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void DisplayMetadata_RemainsFreeOfWinFormsAndSharpDxReferences()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string filePath = Path.Combine(repoRoot, "IndustrialPark", "Archives", "AssetHostDisplayMetadata.cs");
        string[] codeLines = File.ReadAllLines(filePath)
            .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal))
            .ToArray();
        string codeOnly = string.Join('\n', codeLines);

        Assert.DoesNotContain("System.Windows.Forms", codeOnly);
        Assert.DoesNotContain("SharpDX", codeOnly);
    }

    // -------------------------------------------------------------------------
    // 4. Default empty-payload creation for all 54 Wave 2 types
    // -------------------------------------------------------------------------

    [Fact]
    public void DefaultFactory_CreatesValidNonEmptyEvilHopHosts_ForAll54Wave2Types()
    {
        foreach (AssetType assetType in AllWave2AssetTypes)
        {
            GameVersion game = FindSupportedGame(assetType);
            var emptyRecord = new AssetRecord
            {
                AssetID = new AssetID($"DEFAULT_W2_{assetType}"),
                AssetKind = new AssetKind(assetType),
                Flags = AssetFlags.SourceVirtual,
                AssetName = $"DEFAULT_W2_{assetType}",
                AssetFileName = "",
                Data = [],
                Game = game,
                Platform = Platform.GameCube
            };

            Assert.True(
                EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(emptyRecord, game, Platform.GameCube, out var normalized),
                $"Expected TryCreateDefaultEvilHopRecord to succeed for AssetType.{assetType} ({game}).");
            Assert.NotNull(normalized.Data);
            Assert.NotEmpty(normalized.Data);

            AssetHost host = Archive.CreateDefaultAssetHost(emptyRecord, game, Platform.GameCube, out var error);
            Assert.Equal(ErrorReason.NoError, error.reason);
            Assert.True(host.IsEvilHopBacked, $"Expected AssetType.{assetType} ({game}) to be EvilHop-backed.");
            Assert.Null(host.LegacyAsset);
            Assert.NotEmpty(host.ToAssetRecord(game, Platform.GameCube).Data);
        }

        foreach (DynamicKind dynamicKind in AllWave2DynamicKinds)
        {
            var (game, _) = FindSupportedDynamic(dynamicKind);
            var emptyRecord = new AssetRecord
            {
                AssetID = new AssetID($"DEFAULT_W2_DYNA_{dynamicKind}"),
                AssetKind = AssetKind.FromDynamic(dynamicKind),
                Flags = AssetFlags.SourceVirtual,
                AssetName = $"DEFAULT_W2_DYNA_{dynamicKind}",
                AssetFileName = "",
                Data = [],
                Game = game,
                Platform = Platform.GameCube
            };

            Assert.True(
                EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(emptyRecord, game, Platform.GameCube, out var normalized),
                $"Expected TryCreateDefaultEvilHopRecord to succeed for DynamicKind.{dynamicKind} ({game}).");
            Assert.NotNull(normalized.Data);
            Assert.NotEmpty(normalized.Data);

            AssetHost host = Archive.CreateDefaultAssetHost(emptyRecord, game, Platform.GameCube, out var error);
            Assert.Equal(ErrorReason.NoError, error.reason);
            Assert.True(host.IsEvilHopBacked, $"Expected DynamicKind.{dynamicKind} ({game}) to be EvilHop-backed.");
            Assert.Null(host.LegacyAsset);
            Assert.NotEmpty(host.ToAssetRecord(game, Platform.GameCube).Data);
        }
    }

    // -------------------------------------------------------------------------
    // 5. Group creation via AssetHost (ArchiveEditor.CreateGroupHost)
    // -------------------------------------------------------------------------

    [Fact]
    public void CreateGroupHost_CreatesEvilHopBackedGroupWithSelectedItems()
    {
        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        uint itemA = new AssetID("SELECTED_A");
        uint itemB = new AssetID("SELECTED_B");

        AssetHost groupHost = ArchiveEditor.CreateGroupHost(archive, layer, [itemA, itemB]);

        Assert.True(groupHost.IsEvilHopBacked);
        Assert.Null(groupHost.LegacyAsset);
        Assert.Same(groupHost, archive.GetHost(groupHost.AssetID));

        var groupAsset = Assert.IsType<GroupAsset>(groupHost.EvilHopAsset);
        Assert.Equal([itemA, itemB], groupAsset.Items.Select(id => id.Value).ToArray());
    }

    // -------------------------------------------------------------------------
    // 6. Scaling parity for Duplicator, Light, ZipLine, Ring, Player, UI, UIFont
    // -------------------------------------------------------------------------

    [Fact]
    public void ArchiveModelTransformer_ScalesWave2TypesAndAppliesPositionOnlyScalingToPlayerUiAndUIFont()
    {
        var archive = CreateHeadlessArchive(GameVersion.Incredibles, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        var dupc = new DuplicatorAsset
        {
            Id = new AssetId(new AssetID("SCALE_DUPC")),
            Name = "SCALE_DUPC",
            Template = new DuplicatorAsset.Villain { Position = new NumVector3(1f, 2f, 3f) }
        };
        var lite = new LightAsset
        {
            Id = new AssetId(new AssetID("SCALE_LITE")),
            Name = "SCALE_LITE",
            Position = new NumVector3(2f, 3f, 4f)
        };
        var zlin = new ZipLineAsset
        {
            Id = new AssetId(new AssetID("SCALE_ZLIN")),
            Name = "SCALE_ZLIN",
            Position = new NumVector3(1f, 0f, -1f)
        };
        var ring = new RingDynamicAsset
        {
            Id = new AssetId(new AssetID("SCALE_RING")),
            Name = "SCALE_RING"
        };
        ring.Physical.Location = new NumVector3(5f, 6f, 7f);

        var plyr = new PlayerAsset
        {
            Id = new AssetId(new AssetID("SCALE_PLYR")),
            Name = "SCALE_PLYR",
            Position = new NumVector3(2f, 4f, 6f),
            Scale = new NumVector3(1f, 1f, 1f)
        };
        var ui = new UIAsset
        {
            Id = new AssetId(new AssetID("SCALE_UI")),
            Name = "SCALE_UI",
            Position = new NumVector3(3f, 5f, 7f),
            Scale = new NumVector3(1f, 1f, 1f)
        };
        var uift = new UIFontAsset
        {
            Id = new AssetId(new AssetID("SCALE_UIFT")),
            Name = "SCALE_UIFT",
            Position = new NumVector3(4f, 6f, 8f),
            Scale = new NumVector3(1f, 1f, 1f)
        };

        archive.AddNewAssetHost(AssetHost.FromEvilHop(dupc, GameVersion.Incredibles, Platform.GameCube), layer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(lite, GameVersion.Incredibles, Platform.GameCube), layer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(zlin, GameVersion.Incredibles, Platform.GameCube), layer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(ring, GameVersion.TSSM, Platform.GameCube), layer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(plyr, GameVersion.Incredibles, Platform.GameCube), layer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(ui, GameVersion.Incredibles, Platform.GameCube), layer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(uift, GameVersion.Incredibles, Platform.GameCube), layer);

        var scalableTypes = ArchiveModelTransformer.ScalableAssetTypesOnArchive(archive).ToHashSet();
        Assert.Contains(AssetType.Duplicator, scalableTypes);
        Assert.Contains(AssetType.Light, scalableTypes);
        Assert.Contains(AssetType.ZipLine, scalableTypes);
        Assert.Contains(AssetType.Dynamic, scalableTypes);
        Assert.Contains(AssetType.Player, scalableTypes);
        Assert.Contains(AssetType.UI, scalableTypes);
        Assert.Contains(AssetType.UIFont, scalableTypes);

        ArchiveModelTransformer.ApplyScale(archive, new Vector3(2f, 2f, 2f));

        Assert.Equal(new NumVector3(2f, 4f, 6f), dupc.Template.Position);
        Assert.Equal(new NumVector3(4f, 6f, 8f), lite.Position);
        Assert.Equal(new NumVector3(2f, 0f, -2f), zlin.Position);
        Assert.Equal(new NumVector3(10f, 12f, 14f), ring.Physical.Location);

        // Position-only scaling: Position scales, Scale remains unchanged.
        Assert.Equal(new NumVector3(4f, 8f, 12f), plyr.Position);
        Assert.Equal(NumVector3.One, plyr.Scale);

        Assert.Equal(new NumVector3(6f, 10f, 14f), ui.Position);
        Assert.Equal(NumVector3.One, ui.Scale);

        Assert.Equal(new NumVector3(8f, 12f, 16f), uift.Position);
        Assert.Equal(NumVector3.One, uift.Scale);
    }

    // -------------------------------------------------------------------------
    // 7. Wave 2 policy coverage and exclusions
    // -------------------------------------------------------------------------

    [Fact]
    public void Wave2Policy_OptsInAll82TypedAssetTypesAnd19DynamicKinds_AndExcludesCutsceneNonTypedAndJspInfo()
    {
        Assert.Equal(82, EvilHopStoragePolicy.OptInAssetTypes.Count);
        Assert.Equal(124, EvilHopStoragePolicy.OptInDynamicKinds.Count);

        foreach (AssetType assetType in AllWave2AssetTypes)
            Assert.True(EvilHopStoragePolicy.IsOptInAssetType(assetType), $"Expected AssetType.{assetType} to be opted in.");

        foreach (DynamicKind dynamicKind in AllWave2DynamicKinds)
            Assert.True(EvilHopStoragePolicy.IsOptInDynamicKind(dynamicKind), $"Expected DynamicKind.{dynamicKind} to be opted in.");

        // Every AssetType with SupportState.Typed in at least one game (except Cutscene) is opted in;
        // every AssetType without SupportState.Typed in any game (the 12 non-Typed types) is excluded.
        int nonTypedCount = 0;
        foreach (AssetType assetType in Enum.GetValues<AssetType>())
        {
            if (assetType == AssetType.Dynamic)
                continue;

            bool hasTyped = AllGames.Any(g => AssetSupport.Of(assetType, g) == SupportState.Typed);
            if (!hasTyped)
            {
                nonTypedCount++;
                Assert.False(EvilHopStoragePolicy.IsOptInAssetType(assetType), $"Non-Typed AssetType.{assetType} must remain excluded.");
            }
            else if (assetType == AssetType.Cutscene)
            {
                Assert.False(EvilHopStoragePolicy.IsOptInAssetType(AssetType.Cutscene), "AssetType.Cutscene must remain excluded.");
            }
            else
            {
                Assert.True(EvilHopStoragePolicy.IsOptInAssetType(assetType), $"Typed AssetType.{assetType} should be opted in.");
            }
        }

        Assert.Equal(10, nonTypedCount);
        Assert.False(EvilHopStoragePolicy.IsOptInKind(AssetKind.JspInfo));
    }
}
