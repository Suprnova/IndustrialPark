using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using IndustrialPark.Other.Async;
using IndustrialPark.Undo;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Undo.Actions;
using IndustrialPark.AssetEditors;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;
using LegacyAsset = IndustrialPark.Assets.Asset;
using NumVector2 = System.Numerics.Vector2;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.AssetEditors;

[Collection("Asset reference display")]
public sealed class AssetEditorExtractedCoordinatorsTests
{
    private static Archive CreateArchive(
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube) =>
        new(
            platform,
            game,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2026-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

    private static byte[] CreateMinimalModelBytes()
    {
        var clump = new Clump_0010(
            frameList: new FrameList_000E([], []),
            geometryList: new GeometryList_001A([]),
            atomicList: [],
            clumpExtension: new Extension_0003());

        return ReadFileMethods.ExportRenderWareFile(clump, new RWVersion(3, 5, 0, 0));
    }

    #region InternalEditorActionHelper

    [Fact]
    public void InternalEditorActionHelper_CanDockAndCanView_HandlesEvilHopAndLegacyHosts()
    {
        Assert.False(InternalEditorActionHelper.CanDockAssetEditor((AssetHost)null));

        var legacySound = new AssetSound("LEGACY_SND", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, []);
        var legacyFog = new DynaEnemyIN2Rat("LEGACY_SIMP", SharpDX.Vector3.Zero);
        var legacyJspInfo = new AssetJSP_INFO("LEGACY_JSP_INFO", GameVersion.BFBB, Platform.GameCube);

        Assert.False(InternalEditorActionHelper.CanDockAssetEditor(legacySound));
        Assert.True(InternalEditorActionHelper.CanDockAssetEditor(legacyFog));
        Assert.True(InternalEditorActionHelper.CanDockAssetEditor(legacyJspInfo));
        Assert.False(InternalEditorActionHelper.CanDockAssetEditor(AssetHost.FromLegacy(legacySound, Platform.GameCube)));
        Assert.True(InternalEditorActionHelper.CanDockAssetEditor(AssetHost.FromLegacy(legacyFog, Platform.GameCube)));
        Assert.True(InternalEditorActionHelper.CanDockAssetEditor(AssetHost.FromLegacy(legacyJspInfo, Platform.GameCube)));

        var evilTextHost = AssetHost.FromEvilHop(new TextAsset { Id = new AssetId(0x91000001u), Name = "EVIL_TEXT" }, GameVersion.BFBB, Platform.GameCube);
        var evilMarkerHost = AssetHost.FromEvilHop(new MarkerAsset { Id = new AssetId(0x91000002u), Name = "EVIL_MRKR" }, GameVersion.BFBB, Platform.GameCube);
        var evilPositionalSfx = AssetHost.FromEvilHop(new SoundFXAsset { Id = new AssetId(0x91000003u), Name = "EVIL_SFX_3D", Positional = true }, GameVersion.BFBB, Platform.GameCube);
        var evilNonPositionalSfx = AssetHost.FromEvilHop(new SoundFXAsset { Id = new AssetId(0x91000004u), Name = "EVIL_SFX_2D", Positional = false }, GameVersion.BFBB, Platform.GameCube);

        Assert.True(InternalEditorActionHelper.CanDockAssetEditor(evilTextHost));

        Assert.False(InternalEditorActionHelper.CanViewAssetHost(null));
        Assert.True(InternalEditorActionHelper.CanViewAssetHost(evilMarkerHost));
        Assert.True(InternalEditorActionHelper.CanViewAssetHost(evilPositionalSfx));
        Assert.False(InternalEditorActionHelper.CanViewAssetHost(evilNonPositionalSfx));
        Assert.False(InternalEditorActionHelper.CanViewAssetHost(evilTextHost));
    }

    [Fact]
    public void InternalEditorActionHelper_WikiUrlConfirmedActionEditHeaderViewAndClipboard_WorkHeadlessly()
    {
        var archive = CreateArchive();
        try
        {
            var evilGroup = new GroupAsset { Id = new AssetId(0x91000010u), Name = "EVIL_GRUP" };
            var evilHost = AssetHost.FromEvilHop(evilGroup, GameVersion.BFBB, Platform.GameCube);
            archive.AddNewAssetHost(evilHost, archive.GetOrCreateLayerOfType(LayerType.Default));

            Assert.Null(InternalEditorActionHelper.BuildWikiUrl(null));
            Assert.Equal(AboutBox.WikiLink + "GRUP", InternalEditorActionHelper.BuildWikiUrl(evilHost));

            ProcessStartInfo capturedStart = null;
            Assert.True(InternalEditorActionHelper.TryOpenWikiUrl("https://example.invalid/wiki/GRUP", info => capturedStart = info));
            Assert.NotNull(capturedStart);
            Assert.True(capturedStart.UseShellExecute);
            Assert.False(InternalEditorActionHelper.TryOpenWikiUrl(" ", _ => { }));
            Assert.False(InternalEditorActionHelper.TryOpenWikiUrl("https://example.invalid/wiki/GRUP", null));

            Exception capturedError = null;
            Assert.False(InternalEditorActionHelper.TryRunConfirmedAction(
                canStart: () => true,
                confirm: () => true,
                canApplyAfterConfirm: () => true,
                apply: () => throw new InvalidOperationException("boom"),
                onError: ex => capturedError = ex));
            Assert.IsType<InvalidOperationException>(capturedError);

            AssetHost opened = null;
            Assert.True(InternalEditorActionHelper.TryEditHeader(evilHost, h => h, h => opened = h));
            Assert.Same(evilHost, opened);
            Assert.False(InternalEditorActionHelper.TryEditHeader(evilHost, _ => null, _ => { }));

            var camera = new SharpCamera();
            var markerHost = AssetHost.FromEvilHop(new MarkerAsset { Id = new AssetId(0x91000011u), Name = "EVIL_MRKR" }, GameVersion.BFBB, Platform.GameCube);
            Assert.True(InternalEditorActionHelper.TryViewHost(markerHost, camera));
            Assert.False(InternalEditorActionHelper.TryViewHost(evilHost, camera));
            Assert.False(InternalEditorActionHelper.TryViewHost(markerHost, null));

            string singleJson = InternalEditorActionHelper.SerializeHostForClipboard(evilHost, archive);
            string hierarchyJson = InternalEditorActionHelper.SerializeHostHierarchyForClipboard(evilHost, archive, workspace: null);
            Assert.False(string.IsNullOrWhiteSpace(singleJson));
            Assert.False(string.IsNullOrWhiteSpace(hierarchyJson));
            Assert.Null(InternalEditorActionHelper.SerializeHostForClipboard(null, archive));
            Assert.Null(InternalEditorActionHelper.SerializeHostHierarchyForClipboard(evilHost, null));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void DynamicKindWikiSlugTable_CoversAllOptInDynamicKindsWithMatchingHeavyIronSlugs()
    {
        static uint ComputeBkdrHash(string value)
        {
            uint hash = 0;
            foreach (char ch in value.ToUpperInvariant())
                hash = unchecked(hash * 131u + ch);
            return hash;
        }

        Assert.NotEmpty(EvilHopStoragePolicy.OptInDynamicKinds);

        foreach (DynamicKind kind in EvilHopStoragePolicy.OptInDynamicKinds)
        {
            Assert.True(
                DynamicKindWikiSlugTable.TryGetWikiSlug(kind, out string slug),
                $"Missing Heavy Iron wiki slug mapping for opted-in DynamicKind.{kind}.");
            Assert.False(
                string.IsNullOrWhiteSpace(slug),
                $"Resolved wiki slug for DynamicKind.{kind} must not be empty or whitespace.");
            Assert.Equal(slug, DynamicKindWikiSlugTable.GetWikiSlugOrFallback(kind));
            Assert.Equal((uint)kind, ComputeBkdrHash(slug));
        }
    }

    [Fact]
    public void InternalEditorActionHelper_BuildWikiUrl_ResolvesEvilHopDynasLegacyPrecedenceAndFallbacks()
    {
        // EvilHop-backed DYNA hosts (LegacyAsset == null) resolve to exact Heavy Iron slugs
        var busStopHost = AssetHost.FromEvilHop(
            new BusStopDynamicAsset { Id = new AssetId(0x91000021u), Name = "EVIL_BUSSTOP" },
            GameVersion.BFBB,
            Platform.GameCube);
        var enemyStandardHost = AssetHost.FromEvilHop(
            new EnemySBStandardDynamicAsset { Id = new AssetId(0x91000022u), Name = "EVIL_ENEMY" },
            GameVersion.TSSM,
            Platform.GameCube);
        var effectLightHost = AssetHost.FromEvilHop(
            new EffectLightDynamicAsset { Id = new AssetId(0x91000023u), Name = "EVIL_LIGHT" },
            GameVersion.BFBB,
            Platform.GameCube);
        var pointerHost = AssetHost.FromEvilHop(
            new PointerDynamicAsset { Id = new AssetId(0x91000024u), Name = "EVIL_POINTER" },
            GameVersion.BFBB,
            Platform.GameCube);
        var teleportHost = AssetHost.FromEvilHop(
            new TeleportDynamicAsset { Id = new AssetId(0x91000025u), Name = "EVIL_TELEPORT" },
            GameVersion.BFBB,
            Platform.GameCube);

        Assert.Null(busStopHost.LegacyAsset);
        Assert.Equal(AboutBox.WikiLink + "DYNA/game_object:BusStop", InternalEditorActionHelper.BuildWikiUrl(busStopHost));
        Assert.Equal(AboutBox.WikiLink + "DYNA/Enemy:SB:Standard", InternalEditorActionHelper.BuildWikiUrl(enemyStandardHost));
        Assert.Equal(AboutBox.WikiLink + "DYNA/effect:light", InternalEditorActionHelper.BuildWikiUrl(effectLightHost));
        Assert.Equal(AboutBox.WikiLink + "DYNA/pointer", InternalEditorActionHelper.BuildWikiUrl(pointerHost));
        Assert.Equal(AboutBox.WikiLink + "DYNA/game_object:Teleport", InternalEditorActionHelper.BuildWikiUrl(teleportHost));

        // Legacy DYNA precedence: host.LegacyAsset and explicit legacyAsset parameter take priority over lookup table
        var legacySceneProperties = new DynaSceneProperties("LEGACY_SCENE_PROPERTIES");
        var legacyScenePropertiesHost = AssetHost.FromLegacy(legacySceneProperties, Platform.GameCube);
        Assert.Equal(
            AboutBox.WikiLink + "DYNA/Scene Properties",
            InternalEditorActionHelper.BuildWikiUrl(legacyScenePropertiesHost));
        Assert.Equal(
            AboutBox.WikiLink + "DYNA/Scene Properties",
            InternalEditorActionHelper.BuildWikiUrl(busStopHost, legacySceneProperties));

        // Null DynamicKind on an AssetType.Dynamic host omits subtype suffix and returns base DYNA wiki URL
        var nullDynamicKindHost = AssetHost.FromRecord(
            new AssetRecord
            {
                AssetID = 0x91000026u,
                AssetName = "NULL_DYNA_KIND",
                AssetKind = new AssetKind(AssetType.Dynamic),
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube,
                Data = []
            },
            preferEvilHop: false);
        Assert.Null(nullDynamicKindHost.LegacyAsset);
        Assert.Null(nullDynamicKindHost.AssetKind.DynamicKind);
        Assert.Equal(AboutBox.WikiLink + "DYNA", InternalEditorActionHelper.BuildWikiUrl(nullDynamicKindHost));

        // Unmapped DynamicKind values (Unknown1-Unknown5 and custom hashes) fall back to DynamicKind.ToString() without throwing
        var unknownDynamicKindHost = AssetHost.FromRecord(
            new AssetRecord
            {
                AssetID = 0x91000027u,
                AssetName = "UNKNOWN_DYNA_KIND",
                AssetKind = AssetKind.FromDynamic(DynamicKind.Unknown2),
                Game = GameVersion.Incredibles,
                Platform = Platform.GameCube,
                Data = []
            },
            preferEvilHop: false);
        Assert.Equal(
            AboutBox.WikiLink + "DYNA/Unknown2",
            InternalEditorActionHelper.BuildWikiUrl(unknownDynamicKindHost));

        const DynamicKind customDynamicKind = (DynamicKind)0x12345678u;
        var customDynamicKindHost = AssetHost.FromRecord(
            new AssetRecord
            {
                AssetID = 0x91000028u,
                AssetName = "CUSTOM_DYNA_KIND",
                AssetKind = AssetKind.FromDynamic(customDynamicKind),
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube,
                Data = []
            },
            preferEvilHop: false);
        Assert.Equal(
            AboutBox.WikiLink + $"DYNA/{customDynamicKind}",
            InternalEditorActionHelper.BuildWikiUrl(customDynamicKindHost));
    }

    #endregion

    #region PropertyGridNavigationHelper

    private sealed class FakePropertyDescriptor(string name) : PropertyDescriptor(name, null)
    {
        public override Type ComponentType => typeof(object);
        public override bool IsReadOnly => true;
        public override Type PropertyType => typeof(string);
        public override bool CanResetValue(object component) => false;
        public override object GetValue(object component) => null;
        public override void ResetValue(object component) { }
        public override void SetValue(object component, object value) { }
        public override bool ShouldSerializeValue(object component) => false;
    }

    private sealed class FakeGridItem : GridItem
    {
        private readonly GridItemCollection children;
        private readonly GridItemType itemType;
        private readonly string label;
        private readonly GridItem parent;
        private readonly PropertyDescriptor descriptor;

        public bool Selected { get; private set; }

        public FakeGridItem(GridItemType itemType, string label, GridItem parent = null, string propertyName = null, params FakeGridItem[] children)
        {
            this.itemType = itemType;
            this.label = label;
            this.parent = parent;
            this.descriptor = propertyName != null ? new FakePropertyDescriptor(propertyName) : null;
            this.children = CreateCollection(children);
        }

        private static GridItemCollection CreateCollection(FakeGridItem[] items)
        {
            if (items == null || items.Length == 0)
                return GridItemCollection.Empty;

            var ctor = typeof(GridItemCollection).GetConstructor(
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                null,
                [typeof(GridItem[])],
                null);
            return (GridItemCollection)ctor.Invoke([items.Cast<GridItem>().ToArray()]);
        }

        public override GridItemCollection GridItems => children;
        public override GridItemType GridItemType => itemType;
        public override string Label => label;
        public override GridItem Parent => parent;
        public override PropertyDescriptor PropertyDescriptor => descriptor;
        public override object Value => null;

        public override bool Select()
        {
            Selected = true;
            return true;
        }
    }

    [Fact]
    public void PropertyGridNavigationHelper_TraversesPathsAndSelectsFirstProperty()
    {
        Assert.Empty(PropertyGridNavigationHelper.GetPropertyPath(null));
        Assert.Null(PropertyGridNavigationHelper.FindFirstPropertyRecursive(null));
        Assert.Null(Record.Exception((Action)(() => PropertyGridNavigationHelper.SelectFirstProperty(null))));

        var leafProp = new FakeGridItem(GridItemType.Property, "X", propertyName: "X");
        var category = new FakeGridItem(GridItemType.Category, "Transform", children: [leafProp]);
        var root = new FakeGridItem(GridItemType.Root, "Root", children: [category]);

        // Build parented chain for GetPropertyPath + SelectFirstProperty
        var parentRoot = new FakeGridItem(GridItemType.Root, "Root");
        var parentCat = new FakeGridItem(GridItemType.Category, "Transform", parent: parentRoot);
        var posProp = new FakeGridItem(GridItemType.Property, "Position", parent: parentCat, propertyName: "Position");
        var xProp = new FakeGridItem(GridItemType.Property, "X", parent: posProp, propertyName: "X");

        Assert.Equal(["Position", "X"], PropertyGridNavigationHelper.GetPropertyPath(xProp));
        Assert.Same(leafProp, PropertyGridNavigationHelper.FindFirstPropertyRecursive(root));

        PropertyGridNavigationHelper.SelectFirstProperty(root);
        Assert.True(leafProp.Selected);
    }

    #endregion

    #region AssetEditorShortcutRouter

    [Fact]
    public void AssetEditorShortcutRouter_RoutesUndoRedoAndRespectsTextInputFocus()
    {
        var undoBuffer = new UndoBuffer();
        int value = 0;
        undoBuffer.AddAction(new MultiAction(null, [new TestUndoAction(
            undo: () => value = 1,
            redo: () => value = 2)]));

        var undoArgs = new KeyEventArgs(Keys.Control | Keys.Z);
        Assert.False(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(undoArgs, isTextInputFocused: true, undoBuffer));
        Assert.False(undoArgs.Handled);
        Assert.Equal(0, value);

        Assert.True(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(undoArgs, isTextInputFocused: false, undoBuffer));
        Assert.True(undoArgs.Handled);
        Assert.True(undoArgs.SuppressKeyPress);
        Assert.Equal(1, value);

        var redoYArgs = new KeyEventArgs(Keys.Control | Keys.Y);
        Assert.True(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(redoYArgs, isTextInputFocused: false, undoBuffer));
        Assert.Equal(2, value);

        Assert.True(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(new KeyEventArgs(Keys.Control | Keys.Z), isTextInputFocused: false, undoBuffer));
        Assert.Equal(1, value);

        var redoShiftZArgs = new KeyEventArgs(Keys.Control | Keys.Shift | Keys.Z);
        Assert.True(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(redoShiftZArgs, isTextInputFocused: false, undoBuffer));
        Assert.Equal(2, value);

        Assert.False(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(null, isTextInputFocused: false, undoBuffer));
        Assert.False(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(new KeyEventArgs(Keys.A), isTextInputFocused: false, undoBuffer));
        Assert.False(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(new KeyEventArgs(Keys.Control | Keys.Z), isTextInputFocused: false, undoBuffer: null));
        Assert.False(AssetEditorShortcutRouter.IsTextInputFocused(null));
    }

    private sealed class TestUndoAction(Action undo, Action redo) : IReversibleAction
    {
        public void Undo() => undo();
        public void Redo() => redo();
    }

    #endregion

    #region AssetEditorFactory and AutoDockPlanner

    [Fact]
    public void AssetEditorFactory_ResolvesAndMatchesEvilHopAndLegacyHosts()
    {
        var legacyFog = new DynaEnemyIN2Rat("LEGACY_SIMP", SharpDX.Vector3.Zero);
        var legacyHost1 = AssetHost.FromLegacy(legacyFog, Platform.GameCube);
        var legacyHost2 = AssetHost.FromLegacy(legacyFog, Platform.GameCube);
        var otherLegacyHost = AssetHost.FromLegacy(new DynaEnemyIN2Rat("OTHER_SIMP", SharpDX.Vector3.Zero), Platform.GameCube);

        var evilText = new TextAsset { Id = new AssetId(0x92000001u), Name = "EVIL_TEXT" };
        var evilHost1 = AssetHost.FromEvilHop(evilText, GameVersion.BFBB, Platform.GameCube);
        var evilHost2 = AssetHost.FromEvilHop(evilText, GameVersion.BFBB, Platform.GameCube);
        var otherEvilHost = AssetHost.FromEvilHop(new TextAsset { Id = new AssetId(0x92000002u), Name = "OTHER_EVIL" }, GameVersion.BFBB, Platform.GameCube);

        Assert.True(AssetEditorFactory.MatchesHost(legacyHost1, legacyFog, legacyHost1));
        Assert.True(AssetEditorFactory.MatchesHost(legacyHost1, legacyFog, legacyHost2));
        Assert.False(AssetEditorFactory.MatchesHost(legacyHost1, legacyFog, otherLegacyHost));

        Assert.True(AssetEditorFactory.MatchesHost(evilHost1, null, evilHost1));
        Assert.True(AssetEditorFactory.MatchesHost(evilHost1, null, evilHost2));
        Assert.False(AssetEditorFactory.MatchesHost(evilHost1, null, otherEvilHost));
        Assert.False(AssetEditorFactory.MatchesHost((InternalEditor)null, evilHost1));
        Assert.False(AssetEditorFactory.MatchesHost(evilHost1, null, null));

        var resolvedFallback = AssetEditorFactory.ResolveHostForAsset(legacyFog, _ => null);
        Assert.Same(legacyFog, resolvedFallback.LegacyAsset);
        Assert.Equal(Platform.GameCube, resolvedFallback.Platform);

        Assert.Throws<ArgumentNullException>((Action)(() => AssetEditorFactory.CreateAssetEditor(null, null)));
    }

    [Fact]
    public void AutoDockPlanner_FiltersNonDockableDeduplicatesAndKeepsMostRecentMixedHosts()
    {
        var evilA = AssetHost.FromEvilHop(new TextAsset { Id = new AssetId(0x93000001u), Name = "EVIL_A" }, GameVersion.BFBB, Platform.GameCube);
        var evilADup = AssetHost.FromEvilHop(evilA.EvilHopAsset, GameVersion.BFBB, Platform.GameCube);
        var legacyFog = new DynaEnemyIN2Rat("LEGACY_B", SharpDX.Vector3.Zero);
        var legacyB = AssetHost.FromLegacy(legacyFog, Platform.GameCube);
        var legacyBDup = AssetHost.FromLegacy(legacyFog, Platform.GameCube);
        var legacySound = AssetHost.FromLegacy(new AssetSound("SND", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, []), Platform.GameCube);
        var evilC = AssetHost.FromEvilHop(new MarkerAsset { Id = new AssetId(0x93000002u), Name = "EVIL_C" }, GameVersion.BFBB, Platform.GameCube);

        var planned = AutoDockPlanner.PlanAutoDockedHosts([evilA, legacySound, legacyB, evilADup, legacyBDup, evilC], maxDockedEditors: 2);
        Assert.Equal(2, planned.Count);
        Assert.Same(legacyBDup, planned[0]);
        Assert.Same(evilC, planned[1]);

        Assert.Empty(AutoDockPlanner.PlanAutoDockedHosts(null));
        Assert.Empty(AutoDockPlanner.PlanAutoDockedHosts([evilA], maxDockedEditors: 0));
    }

    #endregion

    #region RwAnalyzeWindowController

    private sealed class FakeRwAnalyzeWindow : IRwAnalyzeWindow
    {
        public object InnerSender { get; } = new();
        public bool IsDisposed { get; set; }
        public bool Disposing { get; set; }
        public int ShowCount { get; private set; }
        public int CloseCount { get; private set; }
        public int DisposeCount { get; private set; }
        public RWSection[] LastSections { get; private set; }
        public IWin32Window LastOwner { get; private set; }
        public bool ThrowOnSetData { get; set; }
        public bool ThrowOnShow { get; set; }
        public bool HasFormClosedSubscribers => FormClosed != null;

        public event FormClosedEventHandler FormClosed;

        public bool MatchesSender(object sender) => ReferenceEquals(this, sender) || ReferenceEquals(InnerSender, sender);

        public void SetData(RWSection[] sections)
        {
            if (ThrowOnSetData)
                throw new InvalidOperationException("corrupt RW");
            LastSections = sections;
        }

        public void Show(IWin32Window owner)
        {
            LastOwner = owner;
            ShowCount++;
            if (ThrowOnShow)
                throw new InvalidOperationException("show failed");
        }

        public void Close()
        {
            CloseCount++;
            IsDisposed = true;
        }

        public void Dispose()
        {
            DisposeCount++;
            IsDisposed = true;
        }

        public void RaiseFormClosed(object sender = null)
        {
            FormClosed?.Invoke(sender ?? this, new FormClosedEventArgs(CloseReason.UserClosing));
        }
    }

    private sealed class StubWin32Owner(IntPtr handle, bool throwObjectDisposed = false) : IWin32Window
    {
        public IntPtr Handle => throwObjectDisposed ? throw new ObjectDisposedException(nameof(StubWin32Owner)) : handle;
    }

    [Fact]
    public void RwAnalyzeWindowController_ManagesOpenReplaceRefreshFailureAndCloseLifecycle()
    {
        var created = new List<FakeRwAnalyzeWindow>();
        var controller = new RwAnalyzeWindowController(sections =>
        {
            var win = new FakeRwAnalyzeWindow();
            win.SetData(sections);
            created.Add(win);
            return win;
        });

        Assert.False(controller.IsOpen);
        Assert.False(controller.RefreshIfOpen(() => []));

        controller.Open([], owner: null);
        Assert.True(controller.IsOpen);
        Assert.Single(created);
        Assert.Equal(1, created[0].ShowCount);

        // Refresh succeeds while open
        RWSection[] updated = [new Extension_0003 { extensionSectionList = [] }];
        Assert.True(controller.RefreshIfOpen(() => updated));
        Assert.Same(updated, created[0].LastSections);

        // Opening a second window closes the first
        controller.Open([], owner: null);
        Assert.Equal(2, created.Count);
        Assert.Equal(1, created[0].CloseCount);
        Assert.True(controller.IsOpen);

        // Refresh failure closes and detaches the current window
        created[1].ThrowOnSetData = true;
        Assert.False(controller.RefreshIfOpen(() => updated));
        Assert.False(controller.IsOpen);
        Assert.Equal(1, created[1].CloseCount);

        // FormClosed detaches window without throwing (including when sender is the wrapped inner Form before disposal)
        controller.Open([], owner: null);
        Assert.True(controller.IsOpen);
        Assert.Same(created[2], controller.CurrentWindow);
        created[2].RaiseFormClosed(created[2].InnerSender);
        Assert.False(controller.IsOpen);
        Assert.Null(controller.CurrentWindow);
        Assert.Null(controller.CurrentForm);
        controller.Close();
        Assert.Equal(0, created[2].CloseCount);
    }

    [Fact]
    public void RwAnalyzeWindowController_Open_RejectsInvalidOwnersAndPermitsNullOrLiveOwner()
    {
        var created = new List<FakeRwAnalyzeWindow>();
        var controller = new RwAnalyzeWindowController(sections =>
        {
            var win = new FakeRwAnalyzeWindow();
            win.SetData(sections);
            created.Add(win);
            return win;
        });

        // Null owner is permitted for unowned/headless paths.
        controller.Open([], owner: null);
        Assert.True(controller.IsOpen);
        Assert.Single(created);
        Assert.Null(created[0].LastOwner);

        // Zero-handle and ObjectDisposedException-throwing IWin32Window owners are rejected without closing existing window.
        controller.Open([], owner: new StubWin32Owner(IntPtr.Zero));
        controller.Open([], owner: new StubWin32Owner(IntPtr.Zero, throwObjectDisposed: true));
        Assert.Single(created);
        Assert.Equal(0, created[0].CloseCount);
        Assert.Same(created[0], controller.CurrentWindow);

        // Disposed Control and disposed/closing MainForm owners are rejected.
        var disposedControl = (Control)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Control));
        MarkControlDisposedHeadless(disposedControl);
        controller.Open([], owner: disposedControl);

        var disposedMainForm = (MainForm)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
        MarkControlDisposedHeadless(disposedMainForm);
        controller.Open([], owner: disposedMainForm);

        var closingMainForm = (MainForm)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
        var lifecycleCoordinator = new MainFormAsyncLifecycleCoordinator();
        lifecycleCoordinator.CancelShutdown();
        typeof(MainForm).GetField("lifecycleCoordinator", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(closingMainForm, lifecycleCoordinator);
        controller.Open([], owner: closingMainForm);

        Assert.Single(created);
        Assert.Equal(0, created[0].CloseCount);
        Assert.Same(created[0], controller.CurrentWindow);

        // Live non-null IWin32Window owner is accepted and passed through to Show(owner).
        var liveOwner = new StubWin32Owner(new IntPtr(0x1234));
        controller.Open([], owner: liveOwner);
        Assert.Equal(2, created.Count);
        Assert.Equal(1, created[0].CloseCount);
        Assert.Same(created[1], controller.CurrentWindow);
        Assert.Same(liveOwner, created[1].LastOwner);
    }

    [Fact]
    public void RwAnalyzeWindowController_Open_RollsBackWhenShowThrows()
    {
        bool throwOnShow = true;
        var created = new List<FakeRwAnalyzeWindow>();
        var controller = new RwAnalyzeWindowController(sections =>
        {
            var win = new FakeRwAnalyzeWindow { ThrowOnShow = throwOnShow };
            win.SetData(sections);
            created.Add(win);
            return win;
        });

        Assert.Throws<InvalidOperationException>(() => controller.Open([], owner: null));

        var failed = Assert.Single(created);
        Assert.False(controller.IsOpen);
        Assert.Null(controller.CurrentWindow);
        Assert.Equal(1, failed.ShowCount);
        Assert.Equal(1, failed.DisposeCount);
        Assert.True(failed.IsDisposed);
        Assert.False(failed.HasFormClosedSubscribers);

        // Subsequent open succeeds cleanly after rollback.
        throwOnShow = false;
        controller.Open([], owner: null);
        Assert.Equal(2, created.Count);
        Assert.True(controller.IsOpen);
        Assert.Same(created[1], controller.CurrentWindow);
        Assert.True(created[1].HasFormClosedSubscribers);
    }

    private static void MarkControlDisposedHeadless(Control control)
    {
        var setState = typeof(Control).GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .FirstOrDefault(m =>
                m.Name == "SetState" &&
                m.GetParameters().Length == 2 &&
                m.GetParameters()[1].ParameterType == typeof(bool));
        Assert.NotNull(setState);
        var flagType = setState.GetParameters()[0].ParameterType;
        object disposedFlag = flagType.IsEnum
            ? Enum.Parse(flagType, "Disposed")
            : 0x00000800;
        setState.Invoke(control, [disposedFlag, true]);
    }

    #endregion

    #region ModelEditorWorkflowCoordinator

    [Fact]
    public void ModelEditorWorkflowCoordinator_ApplyImportedCollisionBytes_HandlesMissingExistingAndReplacingCollEntry()
    {
        var archive = CreateArchive();
        try
        {
            byte[] modelBytes = CreateMinimalModelBytes();
            var model = new AssetMODL("TEST_MODEL", modelBytes);
            archive.AddNewAsset(model, archive.GetOrCreateLayerOfType(LayerType.Model));

            var collController = new ModelCollTableController(new TableManagerCollAccess(() => archive.TableManager));
            string collName = model.assetName + "_COLL";
            uint expectedCollId = new AssetMODL(collName, modelBytes).assetID;

            // No COLL entry yet -> returns false and does not add *_COLL
            Assert.False(ModelEditorWorkflowCoordinator.ApplyImportedCollisionBytes(archive, model, collController, modelBytes));
            Assert.False(archive.ContainsAsset(expectedCollId));

            // Add EvilHop COLL entry for model -> succeeds and adds *_COLL
            var collHost = archive.TableManager.GetCOLLHost(true);
            var evilColl = Assert.IsType<CollisionTableAsset>(collHost.EvilHopAsset);
            evilColl.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(model.assetID) });

            bool callbackRan = false;
            Assert.True(ModelEditorWorkflowCoordinator.ApplyImportedCollisionBytes(
                archive,
                model,
                collController,
                modelBytes,
                onCollisionApplied: () => callbackRan = true));
            Assert.True(callbackRan);
            Assert.True(archive.ContainsAsset(expectedCollId));
            Assert.Equal(expectedCollId, evilColl.Entries.Single(e => e.ModelId.Value == model.assetID).CollisionModelId.Value);

            // Atomic flag validation + work item creation
            Assert.False(ModelEditorWorkflowCoordinator.TryBuildUpdatedAtomicFlags(null, 0, AtomicFlags.Render, out _));
            Assert.False(ModelEditorWorkflowCoordinator.TryBuildUpdatedAtomicFlags([AtomicFlags.None], 5, AtomicFlags.Render, out _));
            Assert.True(ModelEditorWorkflowCoordinator.TryBuildUpdatedAtomicFlags([AtomicFlags.None], 0, AtomicFlags.Render, out var updatedFlags));
            Assert.Equal(AtomicFlags.Render, updatedFlags[0]);

            Assert.True(ModelEditorWorkflowCoordinator.TryReadValidatedMaterials(model, out var materials, out var error));
            Assert.Null(error);
            Assert.NotNull(materials);

            var scaleWork = ModelEditorWorkflowCoordinator.CreateScaleTransformWork(model, new Vector3(2f));
            Assert.Equal("Applying Scale", scaleWork.Title);
            Assert.Contains("TEST_MODEL", scaleWork.StatusMessage);
        }
        finally
        {
            archive.Dispose();
        }
    }

    #endregion

    #region SoundTransferWorkflowCoordinator

    [Fact]
    public async Task SoundTransferWorkflowCoordinator_HandlesRawEncodedJawAndPlaybackTransitions()
    {
        var ct = TestContext.Current.CancellationToken;
        var archive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        try
        {
            var sound = new AssetSound("TEST_SND", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, [1, 2, 3, 4]);
            archive.AddNewAsset(sound, archive.GetOrCreateLayerOfType(LayerType.Default));

            Assert.True(SoundTransferWorkflowCoordinator.CanStartTransfer(isClosed: false, isDisposed: false, isBusy: false, archive));
            Assert.False(SoundTransferWorkflowCoordinator.CanStartTransfer(isClosed: false, isDisposed: false, isBusy: false, archive: null));

            // Raw import without SNDI updates asset data and runs post-commit callback
            bool postCommitCalled = false;
            byte[] newRaw = [9, 8, 7, 6];
            Assert.True(SoundTransferWorkflowCoordinator.ApplyRawImport(
                archive,
                sound,
                newRaw,
                sendToSndi: false,
                ps2Looping: false,
                onAfterCommit: () => postCommitCalled = true));
            Assert.Equal(newRaw, sound.Data);
            Assert.True(postCommitCalled);

            // JAW data persistence on EvilHop JawDataTableAsset
            byte[] jawBytes = [0x10, 0x20, 0x30];
            Assert.True(SoundTransferWorkflowCoordinator.ApplyJawData(archive, sound, jawBytes));
            var jawHost = archive.TableManager.GetJAWHost(false);
            var evilJaw = Assert.IsType<JawDataTableAsset>(jawHost.EvilHopAsset);
            var jawEntry = Assert.Single(evilJaw.Entries, e => e.SoundId.Value == sound.assetID);
            Assert.Equal(jawBytes, jawEntry.JawData.ToArray());

            // Playback workflow disables actions during play and restores afterwards
            using var runner = new AsyncOperationRunner();
            var actionStates = new List<bool>();
            bool played = await SoundTransferWorkflowCoordinator.ExecutePlaybackAsync(
                runner,
                canBeginPlayback: () => true,
                isAssetCurrent: () => true,
                shouldRestoreActions: () => true,
                setActionsEnabled: enabled => actionStates.Add(enabled),
                playAsync: (_, token) => Task.CompletedTask);
            Assert.True(played);
            Assert.Equal([false, true], actionStates);

            // Encoded import workflow restores idle labels when run does not execute
            var observedLabels = new List<SoundEditorImportLabelState>();
            var importResult = await SoundTransferWorkflowCoordinator.ExecuteEncodedImportAsync(
                canBeginImport: () => true,
                isClosed: () => false,
                isDisposed: () => false,
                applyLabelState: state => observedLabels.Add(state),
                runGuardedAsync: _ => Task.FromResult(new AsyncProgressResult<byte[]>(Executed: false, Canceled: false, Value: null, Error: null)));
            Assert.False(importResult.Executed);
            Assert.Equal(2, observedLabels.Count);
            Assert.Equal(SoundEditorImportLabelState.InProgress, observedLabels[0]);
            Assert.Equal(SoundEditorImportLabelState.Idle, observedLabels[1]);

            // Raw sound file write helper
            string tempPath = Path.Combine(Path.GetTempPath(), $"ip_sound_test_{Guid.NewGuid():N}.bin");
            try
            {
                await SoundTransferWorkflowCoordinator.WriteRawSoundFileAsync(tempPath, newRaw, ct);
                Assert.Equal(newRaw, await File.ReadAllBytesAsync(tempPath, ct));
            }
            finally
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    #endregion

    #region FlyFrameHostCodec and FlyEditorSessionController

    [Fact]
    public void FlyFrameHostCodec_RoundTripsEvilHopKeysAndPersistsToEvilHopAndLegacyHosts()
    {
        var keys = new List<FlyAsset.Key>
        {
            new()
            {
                Frame = 3,
                Right = new NumVector3(1f, 0f, 0f),
                Up = new NumVector3(0f, 1f, 0f),
                At = new NumVector3(0f, 0f, 1f),
                Position = new NumVector3(10f, 20f, 30f),
                Aperture = new NumVector2(0.98f, 0.735f),
                FocalLength = 26.5f,
            }
        };

        FlyFrame[] frames = FlyFrameHostCodec.ToFlyFrames(keys);
        Assert.Single(frames);
        Assert.Equal(3, frames[0].FrameNumber);
        Assert.Equal(10f, (float)frames[0].CameraPosition.X);
        Assert.Equal(26.5f, (float)frames[0].Focal);

        // Negative frame numbers clamp to 0 when converting back to EvilHop FlyAsset.Key
        frames[0].FrameNumber = -5;
        List<FlyAsset.Key> roundTripped = FlyFrameHostCodec.ToFlyKeys(frames);
        Assert.Single(roundTripped);
        Assert.Equal(0, roundTripped[0].Frame);
        Assert.Equal(new NumVector3(10f, 20f, 30f), roundTripped[0].Position);
        Assert.Equal(new NumVector2(0.98f, 0.735f), roundTripped[0].Aperture);

        // EvilHop host persistence + playback controller rebuild
        var evilFly = new FlyAsset { Id = new AssetId(0x94000001u), Name = "EVIL_FLY" };
        var evilHost = AssetHost.FromEvilHop(evilFly, GameVersion.BFBB, Platform.GameCube);
        var playback = new FlyPlaybackController();

        var prepared = FlyFrameHostCodec.PrepareFramesForSave([new FlyFrame { FrameNumber = 7 }, null, new FlyFrame { FrameNumber = 9 }], renumber: true);
        Assert.Equal([0, 1], prepared.Select(f => f.FrameNumber).ToArray());

        bool evilNotified = false;
        evilHost.AssetPropertyChanged += _ => evilNotified = true;
        FlyFrameHostCodec.SyncFramesToHost(prepared, evilHost, playback);
        Assert.True(evilNotified);
        Assert.Equal(2, evilFly.Keys.Count);
        Assert.Equal(2, playback.IndexedFrameCount);
        Assert.Equal(2, FlyFrameHostCodec.GetFrames(evilHost).Length);
    }

    [Fact]
    public void FlyEditorSessionController_TransitionsPlayRecordAndStopStatesCleanly()
    {
        var session = new FlyEditorSessionController();
        var playback = new FlyPlaybackController();

        Assert.Equal(FlyToggleAction.Ignore, session.EvaluatePlayToggle(hasRenderer: false));
        Assert.Equal(FlyToggleAction.Start, session.EvaluatePlayToggle(hasRenderer: true));

        var playButtons = session.StartPlaying();
        Assert.True(session.IsPlaying);
        Assert.False(session.IsRecording);
        Assert.Equal("Stop Preview", playButtons.PlayButtonText);
        Assert.False(playButtons.AddEnabled);
        Assert.Equal(FlyEditorCloseAction.CancelClose, session.EvaluateCloseAction(CloseReason.UserClosing, forceClose: false));
        Assert.Equal(FlyEditorCloseAction.StopAndClose, session.EvaluateCloseAction(CloseReason.UserClosing, forceClose: true));

        var stopPlay = session.Stop(playback, drainRecordedFrames: false);
        Assert.True(stopPlay.WasPlaying);
        Assert.False(stopPlay.WasRecording);
        Assert.False(session.IsPlaying);
        Assert.Equal("Preview", stopPlay.ButtonState.PlayButtonText);
        Assert.True(stopPlay.ButtonState.AddEnabled);

        playback.BeginRecording(0, null);
        Assert.True(playback.TryBufferRecordedFrame(new FlyFrame { CameraPosition = new WireVector(1, 2, 3) }, out int frameNum));
        Assert.Equal(0, frameNum);

        var recButtons = session.StartRecording();
        Assert.True(session.IsRecording);
        Assert.Equal("Stop Recording", recButtons.RecordButtonText);
        Assert.False(recButtons.PlayEnabled);

        var stopRec = session.Stop(playback, drainRecordedFrames: true);
        Assert.True(stopRec.WasRecording);
        Assert.Single(stopRec.BufferedFrames);
        Assert.Equal("Start Recording", stopRec.ButtonState.RecordButtonText);
        Assert.False(session.IsRecording);

        // SetState updates session flags consistently for close-action evaluation
        session.SetState(isPlaying: true, isRecording: false);
        Assert.True(session.IsPlaying);
        Assert.False(session.IsRecording);
        Assert.Equal(FlyEditorCloseAction.CancelClose, session.EvaluateCloseAction(CloseReason.UserClosing, forceClose: false));
        Assert.Equal(FlyEditorCloseAction.StopAndClose, session.EvaluateCloseAction(CloseReason.UserClosing, forceClose: true));
    }

    #endregion

    #region ReferenceGridWindow

    [Fact]
    public void ReferenceGridWindow_ResolveShouldSerializeComponent_HandlesSingleAndMultiSelectMergedDescriptors()
    {
        var asset1 = new DynaEnemyIN2Rat("multi_simp_1", SharpDX.Vector3.Zero);
        var asset2 = new DynaEnemyIN2Rat("multi_simp_2", new SharpDX.Vector3(1f, 0f, 0f));
        var desc1 = DynamicTypeDescriptor.Create(asset1);
        var desc2 = DynamicTypeDescriptor.Create(asset2);
        var selectedObjects = new object[] { desc1, desc2 };

        var rootItem = new StubGridItem(GridItemType.Root, parent: null, value: null);
        var categoryItem = new StubGridItem(GridItemType.Category, parent: rootItem, value: null);
        var nestedPropertyItem = new StubGridItem(GridItemType.Property, parent: rootItem, value: asset1);

        // Single-select unwraps ICustomTypeDescriptor to the underlying asset
        PropertyDescriptor modelProp = ((ICustomTypeDescriptor)desc1).GetProperties()[nameof(IndustrialPark.Assets.DynaEnemy.Model)];
        Assert.NotNull(modelProp);
        object singleTarget = ReferenceGridWindow.ResolveShouldSerializeComponent(
            modelProp,
            selectedObject: desc1,
            selectedObjects: [desc1],
            parent: categoryItem);
        Assert.Same(asset1, singleTarget);

        // Multi-select passes the SelectedObjects array so MergePropertyDescriptor.ShouldSerializeValue does not throw InvalidCastException
        var mergedProp = new ArrayExpectingPropertyDescriptor(nameof(IndustrialPark.Assets.DynaEnemy.Model));
        object multiTarget = ReferenceGridWindow.ResolveShouldSerializeComponent(
            mergedProp,
            selectedObject: desc1,
            selectedObjects: selectedObjects,
            parent: categoryItem);
        Assert.Same(selectedObjects, multiTarget);
        Assert.True(mergedProp.ShouldSerializeValue(multiTarget));

        // Multi-select nested property with non-Array parent value returns null instead of throwing InvalidCastException
        object incompatibleNestedTarget = ReferenceGridWindow.ResolveShouldSerializeComponent(
            mergedProp,
            selectedObject: desc1,
            selectedObjects: selectedObjects,
            parent: nestedPropertyItem);
        Assert.Null(incompatibleNestedTarget);
    }

    private sealed class StubGridItem(GridItemType type, GridItem parent, object value) : GridItem
    {
        public override GridItemCollection GridItems => GridItemCollection.Empty;
        public override GridItemType GridItemType => type;
        public override string Label => string.Empty;
        public override GridItem Parent => parent;
        public override PropertyDescriptor PropertyDescriptor => null;
        public override object Value => value;
        public override bool Select() => false;
    }

    private sealed class ArrayExpectingPropertyDescriptor(string name) : PropertyDescriptor(name, null)
    {
        public override Type ComponentType => typeof(Array);
        public override bool IsReadOnly => false;
        public override Type PropertyType => typeof(AssetID);
        public override bool CanResetValue(object component) => false;
        public override object GetValue(object component) => ((Array)component).GetValue(0);
        public override void ResetValue(object component) { }
        public override void SetValue(object component, object value) { }
        public override bool ShouldSerializeValue(object component) => ((Array)component).Length > 1;
    }

    #endregion
}
