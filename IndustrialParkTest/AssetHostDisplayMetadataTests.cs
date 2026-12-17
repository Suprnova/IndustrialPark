using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using EvilLink = EvilHop.Assets.Link;
using LegacyAsset = IndustrialPark.Assets.Asset;
using LegacyLink = IndustrialPark.Assets.Link;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class AssetHostDisplayMetadataTests
{
    private sealed class TestPayloadAsset(EvilHop.Common.AssetType type) : PayloadAsset(type)
    {
    }
    private sealed class HostAwareArchiveSession : IArchiveSession
    {
        public bool HasArchive { get; set; } = true;
        public string CurrentFilePath { get; set; } = "/levels/test.hip";
        public string LevelName { get; set; } = "TEST";
        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public bool AutoLayers { get; set; }
        public bool UnsavedChanges { get; set; }
        public bool Targeted { get; set; }
        public bool HasSelectedAssets { get; set; }
        public int SelectedLayerIndex { get; set; }

        public List<LegacyAsset> AssetList { get; } = [];
        public List<AssetHost> HostList { get; } = [];
        public IEnumerable<LegacyAsset> Assets => AssetList;
        public IEnumerable<AssetHost> Hosts => HostList;
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<LegacyAsset> SelectedAssets => [];
        public IEnumerable<uint> SelectedAssetIDs => [];

        public bool ContainsAsset(uint assetID) => false;
        public bool ContainsAsset(LegacyAsset asset) => false;
        public bool IsSameArchive(Archive other) => false;
        public void BeginTransaction() { }
        public void EndTransaction() { }
        public IDisposable BeginTransactionScope() => null;
        public void CommitAssetPropertyChanges(IEnumerable<LegacyAsset> assets, bool hard) { }
        public void CollectReferencedTransformAssets(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs, ICollection<LegacyAsset> destination) { }
        public void HideAssets(IEnumerable<uint> assetIDs) { }
        public void CloseArchiveEditor() { }
    }

    private sealed class LegacyOnlyArchiveSession : IArchiveSession
    {
        public bool HasArchive { get; set; } = true;
        public string CurrentFilePath { get; set; } = "/levels/legacy.hip";
        public string LevelName { get; set; } = "LEGC";
        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public bool AutoLayers { get; set; }
        public bool UnsavedChanges { get; set; }
        public bool Targeted { get; set; }
        public bool HasSelectedAssets { get; set; }
        public int SelectedLayerIndex { get; set; }

        public List<LegacyAsset> AssetList { get; } = [];
        public IEnumerable<LegacyAsset> Assets => AssetList;
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<LegacyAsset> SelectedAssets => [];
        public IEnumerable<uint> SelectedAssetIDs => [];

        public bool ContainsAsset(uint assetID) => false;
        public bool ContainsAsset(LegacyAsset asset) => false;
        public bool IsSameArchive(Archive other) => false;
        public void BeginTransaction() { }
        public void EndTransaction() { }
        public IDisposable BeginTransactionScope() => null;
        public void CommitAssetPropertyChanges(IEnumerable<LegacyAsset> assets, bool hard) { }
        public void CollectReferencedTransformAssets(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs, ICollection<LegacyAsset> destination) { }
        public void HideAssets(IEnumerable<uint> assetIDs) { }
        public void CloseArchiveEditor() { }
    }

    private sealed class FakeProjectTarget : IProjectWorkspaceTarget
    {
        public List<IArchiveSession> Sessions { get; } = [];
        public IEnumerable<IArchiveSession> OpenSessions => Sessions;
        public IAssetVisibilityRegistry VisibilityRegistry => null;
        public bool IsDisposed { get; set; }
        public bool PauseMatrixRecalculation { get; set; }
        public Vector3 CameraPosition { get; set; }
        public float CameraYaw { get; set; }
        public float CameraPitch { get; set; }
        public float CameraFieldOfView { get; set; }
        public float CameraFarPlane { get; set; }
        public Color4 BackgroundColor { get; set; }
        public RendererColors Colors { get; set; } = new();
        public Vector3 Grid { get; set; }
        public bool IsDrawingUI { get; set; }

        public void ClearTextures() { }
        public void RecalculateAllMatrices() { }
        public Task OpenArchiveAsync(string path, Platform? scoobyPlatform, bool showEditors, CancellationToken cancellationToken) => Task.CompletedTask;
        public void OnProjectVersionMismatch(int projectVersion, int currentVersion) { }
        public void OnArchiveFileNotFound(string path) { }
        public void SyncVisibilityUi() { }
    }

    [Fact]
    public void CaptureProject_PreservesHiddenEvilHopAndLegacyHosts()
    {
        var coordinator = new SettingsAndProjectCoordinator();

        var legacyHidden = new AssetCNTR("HIDDEN_LEGACY_CNTR") { isInvisible = true };
        var legacyVisible = new AssetCNTR("VISIBLE_LEGACY_CNTR") { isInvisible = false };
        var legacyHiddenHost = AssetHost.FromLegacy(legacyHidden, Platform.GameCube);
        var legacyVisibleHost = AssetHost.FromLegacy(legacyVisible, Platform.GameCube);

        var evilHidden = new CollisionTableAsset
        {
            Id = new AssetId(0xAABBCC01u),
            Name = "HIDDEN_EVIL_COLL"
        };
        var evilVisible = new CollisionTableAsset
        {
            Id = new AssetId(0xAABBCC02u),
            Name = "VISIBLE_EVIL_COLL"
        };
        var evilHiddenHost = AssetHost.FromEvilHop(evilHidden, GameVersion.BFBB, Platform.GameCube);
        evilHiddenHost.IsInvisible = true;
        var evilVisibleHost = AssetHost.FromEvilHop(evilVisible, GameVersion.BFBB, Platform.GameCube);
        evilVisibleHost.IsInvisible = false;

        var hostSession = new HostAwareArchiveSession
        {
            CurrentFilePath = "/levels/mixed.hip",
            Platform = Platform.GameCube,
        };
        hostSession.AssetList.Add(legacyHidden);
        hostSession.AssetList.Add(legacyVisible);
        hostSession.HostList.AddRange([legacyHiddenHost, legacyVisibleHost, evilHiddenHost, evilVisibleHost]);

        // Also verify default interface implementation of IArchiveSession.Hosts on legacy-only fakes.
        var legacyOnlyHidden = new AssetTIMR("LEGACY_ONLY_HIDDEN_TIMR") { isInvisible = true };
        var legacyOnlySession = new LegacyOnlyArchiveSession
        {
            CurrentFilePath = "/levels/legacy_only.hip",
            Platform = Platform.Xbox,
        };
        legacyOnlySession.AssetList.Add(legacyOnlyHidden);

        var target = new FakeProjectTarget();
        target.Sessions.Add(hostSession);
        target.Sessions.Add(legacyOnlySession);

        ProjectJson captured = coordinator.CaptureProject(target);

        Assert.Contains(legacyHidden.assetID, captured.hiddenAssets);
        Assert.Contains(evilHiddenHost.AssetID, captured.hiddenAssets);
        Assert.Contains(legacyOnlyHidden.assetID, captured.hiddenAssets);
        Assert.DoesNotContain(legacyVisible.assetID, captured.hiddenAssets);
        Assert.DoesNotContain(evilVisibleHost.AssetID, captured.hiddenAssets);
        Assert.Equal(3, captured.hiddenAssets.Count);
    }

    [Fact]
    public void FormatInfo_CoversAllFourteenOptedInEvilHopTypes()
    {
        static string FormatId(uint id) => $"ASSET_{id:X8}";

        // 1. CollisionTable
        var coll = new CollisionTableAsset { Id = new AssetId(1), Name = "COLL" };
        coll.Entries.Add(new CollisionTableAsset.Entry());
        coll.Entries.Add(new CollisionTableAsset.Entry());
        Assert.Equal("2 entries", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(coll, GameVersion.BFBB, Platform.GameCube), FormatId));

        // 2. JawDataTable
        var jaw = new JawDataTableAsset { Id = new AssetId(2), Name = "JAW" };
        jaw.Entries.Add(new JawDataTableAsset.Entry());
        Assert.Equal("1 entries", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(jaw, GameVersion.BFBB, Platform.GameCube), FormatId));

        // 3. LODTable
        var lodt = new LODTableAsset { Id = new AssetId(3), Name = "LODT" };
        lodt.Entries.Add(new LODTableAsset.Entry());
        lodt.Entries.Add(new LODTableAsset.Entry());
        lodt.Entries.Add(new LODTableAsset.Entry());
        Assert.Equal("3 entries", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(lodt, GameVersion.BFBB, Platform.GameCube), FormatId));

        // 4. PipeInfoTable
        var pipt = new PipeInfoTableAsset { Id = new AssetId(4), Name = "PIPT" };
        pipt.Entries.Add(new PipeInfoTableAsset.Entry());
        Assert.Equal("1 entries", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(pipt, GameVersion.BFBB, Platform.GameCube), FormatId));

        // 5. SimpleShadowTable
        var shdw = new SimpleShadowTableAsset { Id = new AssetId(5), Name = "SHDW" };
        shdw.Entries.Add(new SimpleShadowTableAsset.Entry());
        shdw.Entries.Add(new SimpleShadowTableAsset.Entry());
        Assert.Equal("2 entries", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(shdw, GameVersion.BFBB, Platform.GameCube), FormatId));

        // 6. SoundInfo (PS2, Xbox, GameCube V1, GameCube V2)
        var sndiPs2 = new SoundInfoAsset { Id = new AssetId(6), Name = "SNDI_PS2" };
        sndiPs2.Effects.Add(new SoundInfoAsset.VagHeader { SoundAssetId = new AssetId(10) });
        sndiPs2.Streams.Add(new SoundInfoAsset.VagHeader { SoundAssetId = new AssetId(11) });
        sndiPs2.Cutscenes.Add(new SoundInfoAsset.VagHeader { SoundAssetId = new AssetId(12) });
        Assert.Equal("PS2, 2 entries", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(sndiPs2, GameVersion.BFBB, Platform.PlayStation2), FormatId));

        var sndiXbox = new SoundInfoAsset { Id = new AssetId(7), Name = "SNDI_XBOX" };
        sndiXbox.Effects.Add(new SoundInfoAsset.WaveHeader { SoundAssetId = new AssetId(20) });
        sndiXbox.Streams.Add(new SoundInfoAsset.WaveHeader { SoundAssetId = new AssetId(21) });
        sndiXbox.Cutscenes.Add(new SoundInfoAsset.WaveHeader { SoundAssetId = new AssetId(22) });
        Assert.Equal("Xbox, 3 entries", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(sndiXbox, GameVersion.BFBB, Platform.Xbox), FormatId));

        var sndiGcnV1 = new SoundInfoAsset { Id = new AssetId(8), Name = "SNDI_GCN1" };
        sndiGcnV1.Effects.Add(new SoundInfoAsset.DspHeader { SoundAssetId = new AssetId(30) });
        sndiGcnV1.Cutscenes.Add(new SoundInfoAsset.DspHeader { SoundAssetId = new AssetId(31) });
        Assert.Equal("GameCube BFBB, 2 entries", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(sndiGcnV1, GameVersion.BFBB, Platform.GameCube), FormatId));

        var sndiGcnV2 = new SoundInfoAsset { Id = new AssetId(9), Name = "SNDI_GCN2" };
        sndiGcnV2.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(40) });
        sndiGcnV2.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(41) });
        sndiGcnV2.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(42) });
        Assert.Equal("GameCube Incredibles, 3 entries", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(sndiGcnV2, GameVersion.Incredibles, Platform.GameCube), FormatId));

        // 7. CameraCurve
        var ccrv = new CameraCurveAsset { Id = new AssetId(10), Name = "CCRV", CurveId1 = new AssetId(0x1234ABCDu) };
        Assert.Equal("ASSET_1234ABCD", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(ccrv, GameVersion.Incredibles, Platform.GameCube), FormatId));
        Assert.Equal("0x1234ABCD", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(ccrv, GameVersion.Incredibles, Platform.GameCube)));

        // 8. Credits
        var crdt = new CreditsAsset { Id = new AssetId(11), Name = "CRDT", Duration = 42.5f };
        Assert.Equal($"{42.5f} seconds", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(crdt, GameVersion.BFBB, Platform.GameCube), FormatId));

        // 9. CutsceneTable
        var ctoc = new CutsceneTableAsset { Id = new AssetId(12), Name = "CTOC" };
        ctoc.Cutscenes.Add(new());
        ctoc.Cutscenes.Add(new());
        Assert.Equal("2 cutscenes", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(ctoc, GameVersion.Incredibles, Platform.GameCube), FormatId));

        // 10. OneLiner
        var onel = new OneLinerAsset { Id = new AssetId(13), Name = "ONEL" };
        onel.Entries.Add(new OneLinerAsset.Entry());
        onel.Entries.Add(new OneLinerAsset.Entry());
        Assert.Equal("2 entries", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(onel, GameVersion.Incredibles, Platform.GameCube), FormatId));

        // 11. ReactiveAnimation (singular + plural)
        var ranmSingle = new ReactiveAnimationAsset { Id = new AssetId(14), Name = "RANM_1" };
        ranmSingle.Rows.Add(new ReactiveAnimationAsset.Row());
        Assert.Equal("1 animation", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(ranmSingle, GameVersion.Incredibles, Platform.GameCube), FormatId));

        var ranmPlural = new ReactiveAnimationAsset { Id = new AssetId(15), Name = "RANM_2" };
        ranmPlural.Rows.Add(new ReactiveAnimationAsset.Row());
        ranmPlural.Rows.Add(new ReactiveAnimationAsset.Row());
        Assert.Equal("2 animations", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(ranmPlural, GameVersion.Incredibles, Platform.GameCube), FormatId));

        // 12. Subtitles (singular + plural)
        var subtSingle = new SubtitlesAsset { Id = new AssetId(16), Name = "SUBT_1" };
        subtSingle.Lines.Add(new SubtitlesAsset.Line { Text = "Hello" });
        Assert.Equal("1 line", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(subtSingle, GameVersion.Incredibles, Platform.GameCube), FormatId));

        var subtPlural = new SubtitlesAsset { Id = new AssetId(17), Name = "SUBT_0" };
        Assert.Equal("0 lines", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(subtPlural, GameVersion.Incredibles, Platform.GameCube), FormatId));

        // 13. ThrowableTable
        var trwt = new ThrowableTableAsset { Id = new AssetId(18), Name = "TRWT" };
        trwt.Rows.Add(new ThrowableTableAsset.Entry());
        trwt.Rows.Add(new ThrowableTableAsset.Entry());
        Assert.Equal("2 entries", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(trwt, GameVersion.Incredibles, Platform.GameCube), FormatId));

        // 14. VillainProperties (legacy AssetVILP inherits empty AssetInfo)
        var vilp = new VillainPropertiesAsset { Id = new AssetId(19), Name = "VILP" };
        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromEvilHop(vilp, GameVersion.BFBB, Platform.GameCube), FormatId));

        // Legacy host preserves exact AssetInfo, null host returns empty string.
        var legacyCounter = new AssetCNTR("LEGACY_CNTR") { Count = 7 };
        Assert.Equal("Count: 7", AssetHostDisplayMetadata.FormatInfo(
            AssetHost.FromLegacy(legacyCounter, Platform.GameCube), FormatId));
        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(null, FormatId));
    }

    [Fact]
    public void FormatLinkCount_HandlesLegacyEvilHopAndNullHosts()
    {
        var legacyBase = new AssetCNTR("CNTR_WITH_LINKS")
        {
            Links = [new LegacyLink(GameVersion.BFBB), new LegacyLink(GameVersion.BFBB)]
        };
        Assert.Equal("2", AssetHostDisplayMetadata.FormatLinkCount(AssetHost.FromLegacy(legacyBase, Platform.GameCube)));

        var legacyNonBase = new AssetCOLL("LEGACY_COLL");
        Assert.Equal("-", AssetHostDisplayMetadata.FormatLinkCount(AssetHost.FromLegacy(legacyNonBase, Platform.GameCube)));

        var evilBase = new CameraCurveAsset { Id = new AssetId(100), Name = "EVIL_CCRV" };
        evilBase.Links.Add(new EvilLink());
        evilBase.Links.Add(new EvilLink());
        evilBase.Links.Add(new EvilLink());
        Assert.Equal("3", AssetHostDisplayMetadata.FormatLinkCount(AssetHost.FromEvilHop(evilBase, GameVersion.Incredibles, Platform.GameCube)));

        var evilNonBase = new CollisionTableAsset { Id = new AssetId(101), Name = "EVIL_COLL" };
        Assert.Equal("-", AssetHostDisplayMetadata.FormatLinkCount(AssetHost.FromEvilHop(evilNonBase, GameVersion.BFBB, Platform.GameCube)));

        Assert.Equal("-", AssetHostDisplayMetadata.FormatLinkCount(null));
    }

    [Fact]
    public void GetIconSubtype_ResolvesLegacyAndEvilHopSubtypes()
    {
        // Legacy PLAT / TRIG / BUTN
        var legacyPlat = new AssetPLAT("LEGACY_PLAT", Vector3.Zero, AssetTemplate.Hovering_Platform)
        {
            PlatformType = PlatType.FallingPlatform
        };
        Assert.Equal("FallingPlatform", AssetHostDisplayMetadata.GetIconSubtype(AssetHost.FromLegacy(legacyPlat, Platform.GameCube)));

        var legacyTrig = new AssetTRIG("LEGACY_TRIG", Vector3.Zero, AssetTemplate.Sphere_Trigger);
        Assert.Equal("Sphere", AssetHostDisplayMetadata.GetIconSubtype(AssetHost.FromLegacy(legacyTrig, Platform.GameCube)));

        var legacyButn = new AssetBUTN("LEGACY_BUTN", Vector3.Zero, AssetTemplate.Pressure_Plate);
        Assert.Equal("PressurePlate", AssetHostDisplayMetadata.GetIconSubtype(AssetHost.FromLegacy(legacyButn, Platform.GameCube)));

        // EvilHop PlatformAsset (including enum name parity for Falling, ForwardReturn, Breakaway)
        var evilPlatFalling = new PlatformAsset { Id = new AssetId(201), Name = "EVIL_PLAT_FALL" };
        evilPlatFalling.Physical.PlatformType = PlatformType.Falling;
        Assert.Equal("FallingPlatform", AssetHostDisplayMetadata.GetIconSubtype(
            AssetHost.FromEvilHop(evilPlatFalling, GameVersion.BFBB, Platform.GameCube)));

        var evilPlatFr = new PlatformAsset { Id = new AssetId(202), Name = "EVIL_PLAT_FR" };
        evilPlatFr.Physical.PlatformType = PlatformType.ForwardReturn;
        Assert.Equal("FR", AssetHostDisplayMetadata.GetIconSubtype(
            AssetHost.FromEvilHop(evilPlatFr, GameVersion.BFBB, Platform.GameCube)));

        var evilPlatBreakaway = new PlatformAsset { Id = new AssetId(203), Name = "EVIL_PLAT_BRK" };
        evilPlatBreakaway.Physical.PlatformType = PlatformType.Breakaway;
        Assert.Equal("BreakawayPlatform", AssetHostDisplayMetadata.GetIconSubtype(
            AssetHost.FromEvilHop(evilPlatBreakaway, GameVersion.BFBB, Platform.GameCube)));

        var evilPlatSpring = new PlatformAsset { Id = new AssetId(204), Name = "EVIL_PLAT_SPR" };
        evilPlatSpring.Physical.PlatformType = PlatformType.Springboard;
        Assert.Equal("Springboard", AssetHostDisplayMetadata.GetIconSubtype(
            AssetHost.FromEvilHop(evilPlatSpring, GameVersion.BFBB, Platform.GameCube)));

        // EvilHop TriggerAsset
        var evilTrig = new TriggerAsset { Id = new AssetId(205), Name = "EVIL_TRIG", Kind = TriggerAsset.Shape.Cylinder };
        Assert.Equal("Cylinder", AssetHostDisplayMetadata.GetIconSubtype(
            AssetHost.FromEvilHop(evilTrig, GameVersion.BFBB, Platform.GameCube)));

        // EvilHop ButtonAsset (Latching -> Button, PressurePlate -> PressurePlate)
        var evilButnLatch = new ButtonAsset { Id = new AssetId(206), Name = "EVIL_BUTN_LATCH", Kind = ButtonAsset.ButtonKind.Latching };
        Assert.Equal("Button", AssetHostDisplayMetadata.GetIconSubtype(
            AssetHost.FromEvilHop(evilButnLatch, GameVersion.BFBB, Platform.GameCube)));

        var evilButnPlate = new ButtonAsset { Id = new AssetId(207), Name = "EVIL_BUTN_PLATE", Kind = ButtonAsset.ButtonKind.PressurePlate };
        Assert.Equal("PressurePlate", AssetHostDisplayMetadata.GetIconSubtype(
            AssetHost.FromEvilHop(evilButnPlate, GameVersion.BFBB, Platform.GameCube)));

        // Unrelated & null hosts
        var evilColl = new CollisionTableAsset { Id = new AssetId(208), Name = "EVIL_COLL" };
        Assert.Null(AssetHostDisplayMetadata.GetIconSubtype(AssetHost.FromEvilHop(evilColl, GameVersion.BFBB, Platform.GameCube)));
        Assert.Null(AssetHostDisplayMetadata.GetIconSubtype((AssetHost)null));
    }

    [Fact]
    public void TryGetModelFileNameWithoutExtension_HandlesLegacyAndEvilHopModels()
    {
        var legacyModl = new AssetMODL("hero_mesh.dff", []);
        Assert.True(AssetHostDisplayMetadata.TryGetModelFileNameWithoutExtension(
            AssetHost.FromLegacy(legacyModl, Platform.GameCube), out string legacyModlAlias));
        Assert.Equal("hero_mesh", legacyModlAlias);

        var legacyMinf = new AssetMINF("enemy_bind.MINF");
        Assert.True(AssetHostDisplayMetadata.TryGetModelFileNameWithoutExtension(
            AssetHost.FromLegacy(legacyMinf, Platform.GameCube), out string legacyMinfAlias));
        Assert.Equal("enemy_bind", legacyMinfAlias);

        var evilModel = new TestPayloadAsset(EvilHop.Common.AssetType.Model)
        {
            Id = new AssetId(new AssetID("robot_model.dff")),
            Name = "robot_model.dff"
        };
        var evilModelHost = AssetHost.FromEvilHop(
            evilModel,
            GameVersion.Incredibles,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.Model));
        Assert.True(AssetHostDisplayMetadata.TryGetModelFileNameWithoutExtension(evilModelHost, out string evilModelAlias));
        Assert.Equal("robot_model", evilModelAlias);

        var evilMinf = new ModelInfoAsset
        {
            Id = new AssetId(new AssetID("boss_info.MINF")),
            Name = "boss_info.MINF"
        };
        var evilMinfHost = AssetHost.FromEvilHop(evilMinf, GameVersion.Incredibles, Platform.GameCube);
        Assert.True(AssetHostDisplayMetadata.TryGetModelFileNameWithoutExtension(evilMinfHost, out string evilMinfAlias));
        Assert.Equal("boss_info", evilMinfAlias);

        // Extension-only / empty names return false.
        var emptyModel = new TestPayloadAsset(EvilHop.Common.AssetType.Model) { Id = new AssetId(301), Name = ".dff" };
        Assert.False(AssetHostDisplayMetadata.TryGetModelFileNameWithoutExtension(
            AssetHost.FromEvilHop(emptyModel, GameVersion.Incredibles, Platform.GameCube, assetKindOverride: new AssetKind(AssetType.Model)),
            out _));

        // Unrelated & null hosts return false.
        var evilColl = new CollisionTableAsset { Id = new AssetId(302), Name = "table.dff" };
        Assert.False(AssetHostDisplayMetadata.TryGetModelFileNameWithoutExtension(
            AssetHost.FromEvilHop(evilColl, GameVersion.Incredibles, Platform.GameCube),
            out _));
        Assert.False(AssetHostDisplayMetadata.TryGetModelFileNameWithoutExtension(null, out _));
    }

    [Fact]
    public void ArchiveEditor_FormatHostListInfo_FormatsEvilHopInfoLinksAndNull()
    {
        var coll = new CollisionTableAsset { Id = new AssetId(401), Name = "COLL_LIST" };
        coll.Entries.Add(new CollisionTableAsset.Entry());
        coll.Entries.Add(new CollisionTableAsset.Entry());
        var (collInfo, collLinks) = ArchiveEditor.FormatHostListInfo(
            AssetHost.FromEvilHop(coll, GameVersion.BFBB, Platform.GameCube));
        Assert.Equal("2 entries", collInfo);
        Assert.Equal("-", collLinks);

        var subt = new SubtitlesAsset { Id = new AssetId(402), Name = "SUBT_LIST" };
        subt.Lines.Add(new SubtitlesAsset.Line { Text = "Line 1" });
        subt.Links.Add(new EvilLink());
        subt.Links.Add(new EvilLink());
        var (subtInfo, subtLinks) = ArchiveEditor.FormatHostListInfo(
            AssetHost.FromEvilHop(subt, GameVersion.Incredibles, Platform.GameCube));
        Assert.Equal("1 line", subtInfo);
        Assert.Equal("2", subtLinks);

        var (nullInfo, nullLinks) = ArchiveEditor.FormatHostListInfo(null);
        Assert.Equal(string.Empty, nullInfo);
        Assert.Equal("-", nullLinks);
    }

    [Fact]
    public void AssetIconPackLoader_GetImageKey_ResolvesEvilHopSubtypes()
    {
        var availableKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "Default",
            "PlatFallingIcon",
            "TrigSphereIcon",
            "ButnPlateIcon",
            "ButnLatchIcon"
        };

        using var loader = new AssetIconPackLoader();
        loader.ConfigureHeadlessForTests(
            availableKeys.Contains,
            [
                "[Headless Subtype Pack]",
                "Platform_FallingPlatform = PlatFallingIcon",
                "Trigger_Sphere = TrigSphereIcon",
                "Button_PressurePlate = ButnPlateIcon",
                "Button_Button = ButnLatchIcon"
            ]);

        var evilPlat = new PlatformAsset { Id = new AssetId(501), Name = "PLAT_FALL" };
        evilPlat.Physical.PlatformType = PlatformType.Falling;
        Assert.Equal("PlatFallingIcon", loader.GetImageKey(
            AssetHost.FromEvilHop(evilPlat, GameVersion.BFBB, Platform.GameCube)));

        var evilTrig = new TriggerAsset { Id = new AssetId(502), Name = "TRIG_SPHERE", Kind = TriggerAsset.Shape.Sphere };
        Assert.Equal("TrigSphereIcon", loader.GetImageKey(
            AssetHost.FromEvilHop(evilTrig, GameVersion.BFBB, Platform.GameCube)));

        var evilButnPlate = new ButtonAsset { Id = new AssetId(503), Name = "BUTN_PLATE", Kind = ButtonAsset.ButtonKind.PressurePlate };
        Assert.Equal("ButnPlateIcon", loader.GetImageKey(
            AssetHost.FromEvilHop(evilButnPlate, GameVersion.BFBB, Platform.GameCube)));

        var evilButnLatch = new ButtonAsset { Id = new AssetId(504), Name = "BUTN_LATCH", Kind = ButtonAsset.ButtonKind.Latching };
        Assert.Equal("ButnLatchIcon", loader.GetImageKey(
            AssetHost.FromEvilHop(evilButnLatch, GameVersion.BFBB, Platform.GameCube)));

        Assert.Null(loader.GetImageKey((AssetHost)null));
    }

    [Fact]
    public void NameRepository_TracksEvilHopModelAndModelInfoAliases_OnAddRemoveAndReset()
    {
        var nameRepo = new NameRepository { Persistent = false };
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.Incredibles,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        int layer = archive.AddLayer(LayerType.Default);

        nameRepo.RegisterSubscriptions(archive);

        var modelHost = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.Model) { Id = new AssetId(new AssetID("hero_suit.dff")), Name = "hero_suit.dff" },
            GameVersion.Incredibles,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.Model));

        var minfHost = AssetHost.FromEvilHop(
            new ModelInfoAsset { Id = new AssetId(new AssetID("omnidroid.MINF")), Name = "omnidroid.MINF" },
            GameVersion.Incredibles,
            Platform.GameCube);

        archive.AddNewAssetHost(modelHost, layer);
        archive.AddNewAssetHost(minfHost, layer);

        uint modelAliasId = new AssetID("hero_suit");
        uint minfAliasId = new AssetID("omnidroid");

        // Add registers both full asset names and stripped aliases when Game >= Incredibles.
        Assert.Equal("hero_suit.dff", nameRepo.Get(modelHost.AssetID));
        Assert.Equal("hero_suit", nameRepo.Get(modelAliasId));
        Assert.Equal("omnidroid.MINF", nameRepo.Get(minfHost.AssetID));
        Assert.Equal("omnidroid", nameRepo.Get(minfAliasId));

        // Remove clears both full asset names and stripped aliases.
        archive.RemoveAsset(modelHost.AssetID);
        archive.RemoveAsset(minfHost.AssetID);

        Assert.Equal($"0x{modelHost.AssetID:X8}", nameRepo.Get(modelHost.AssetID));
        Assert.Equal($"0x{modelAliasId:X8}", nameRepo.Get(modelAliasId));
        Assert.Equal($"0x{minfHost.AssetID:X8}", nameRepo.Get(minfHost.AssetID));
        Assert.Equal($"0x{minfAliasId:X8}", nameRepo.Get(minfAliasId));

        // BFBB (< Incredibles) should NOT add stripped aliases.
        var bfbbModelHost = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.Model) { Id = new AssetId(new AssetID("spongebob.dff")), Name = "spongebob.dff" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.Model));
        archive.AddNewAssetHost(bfbbModelHost, layer);
        uint bfbbAliasId = new AssetID("spongebob");
        Assert.Equal("spongebob.dff", nameRepo.Get(bfbbModelHost.AssetID));
        Assert.Equal($"0x{bfbbAliasId:X8}", nameRepo.Get(bfbbAliasId));

        // Reset repopulates EvilHop model/MINF aliases for Game >= Incredibles and omits them for BFBB.
        nameRepo.Reset([modelHost, minfHost, bfbbModelHost]);

        Assert.Equal("hero_suit.dff", nameRepo.Get(modelHost.AssetID));
        Assert.Equal("hero_suit", nameRepo.Get(modelAliasId));
        Assert.Equal("omnidroid.MINF", nameRepo.Get(minfHost.AssetID));
        Assert.Equal("omnidroid", nameRepo.Get(minfAliasId));
        Assert.Equal("spongebob.dff", nameRepo.Get(bfbbModelHost.AssetID));
        Assert.Equal($"0x{bfbbAliasId:X8}", nameRepo.Get(bfbbAliasId));
    }
}
