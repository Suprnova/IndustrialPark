using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class EditorUiStateSyncTests
{
    private static Archive CreateTestArchive(string name) =>
        new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, name, false, false, false);

    private static ListView GetListViewAssets(ArchiveEditor editor)
    {
        var field = typeof(ArchiveEditor).GetField("listViewAssets", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var listView = (ListView)field.GetValue(editor);
        Assert.NotNull(listView);
        return listView;
    }

    private static bool GetProgramIsChangingStuff(ArchiveEditor editor)
    {
        var field = typeof(ArchiveEditor).GetField("programIsChangingStuff", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return (bool)field.GetValue(editor);
    }

    private static void SetTargeted(ArchiveEditor editor, bool targeted)
    {
        var field = typeof(ArchiveEditor).GetField("checkBoxTemplateFocus", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var checkBox = (CheckBox)field.GetValue(editor);
        Assert.NotNull(checkBox);
        checkBox.Checked = targeted;
    }

    [Fact]
    public void ApplyProject_HidesAssetsOnNewlyOpenedEditors_AndUnchecksListViewRows()
    {
        RunOnSta(() =>
        {
            using var emptyEditor = new ArchiveEditor(null, null);
            using var loadedEditor = new ArchiveEditor(null, null)
            {
                archive = CreateTestArchive("apply_project_test"),
            };

            int layer = loadedEditor.archive.AddLayer();
            var hiddenAsset = new AssetTRIG("trig_hidden", Vector3.Zero, AssetTemplate.Box_Trigger);
            var visibleAsset = new AssetTRIG("trig_visible", new Vector3(1, 0, 0), AssetTemplate.Box_Trigger);
            loadedEditor.archive.AddNewAsset(hiddenAsset, layer);
            loadedEditor.archive.AddNewAsset(visibleAsset, layer);
            var hiddenHost = loadedEditor.archive.GetHost(hiddenAsset.assetID);
            var visibleHost = loadedEditor.archive.GetHost(visibleAsset.assetID);

            loadedEditor.PopulateLayerComboBox();
            loadedEditor.SelectedLayerIndex = layer;
            loadedEditor.PopulateAssetListAndComboBox();

            var listView = GetListViewAssets(loadedEditor);
            Assert.Equal(2, listView.Items.Count);
            Assert.All(listView.Items.Cast<ListViewItem>(), item => Assert.True(item.Checked));

            // Should skip emptyEditor (null archive) without throwing and hide matching assets on loadedEditor.
            MainForm.ApplyProjectHiddenAssets([emptyEditor, loadedEditor], [hiddenHost.AssetID]);

            Assert.True(hiddenHost.IsInvisible);
            Assert.False(visibleHost.IsInvisible);
            Assert.False(GetProgramIsChangingStuff(loadedEditor));

            var hiddenItem = listView.Items.Cast<ListViewItem>().Single(i => (uint)i.Tag == hiddenHost.AssetID);
            var visibleItem = listView.Items.Cast<ListViewItem>().Single(i => (uint)i.Tag == visibleHost.AssetID);
            Assert.False(hiddenItem.Checked);
            Assert.True(visibleItem.Checked);
        });
    }

    [Fact]
    public void ToolbarArchiveProjection_SkipsNullArchives_AndMapsSelectedEntryByReference()
    {
        RunOnSta(() =>
        {
            using var emptyEditor = new ArchiveEditor(null, null);
            using var firstLoaded = new ArchiveEditor(null, null)
            {
                archive = CreateTestArchive("first_loaded"),
            };
            using var secondLoaded = new ArchiveEditor(null, null)
            {
                archive = CreateTestArchive("second_loaded"),
            };

            SetTargeted(secondLoaded, true);

            var (entries, selectedIndex) = MainForm.BuildToolbarArchiveEntries([emptyEditor, firstLoaded, secondLoaded]);

            Assert.Equal(2, entries.Count);
            Assert.Same(firstLoaded, entries[0].Editor);
            Assert.Same(secondLoaded, entries[1].Editor);
            Assert.Equal(1, selectedIndex);

            Assert.Same(secondLoaded, MainForm.ResolveToolbarActiveArchiveEditor(entries[selectedIndex]));
            Assert.Same(firstLoaded, MainForm.ResolveToolbarActiveArchiveEditor(entries[0]));
            Assert.Null(MainForm.ResolveToolbarActiveArchiveEditor(null));
        });
    }

    private sealed class FakeHideEditor
    {
        public HashSet<AssetHost> Hosts { get; } = [];
        public List<AssetHost> Selected { get; } = [];
        public List<HashSet<AssetHost>> HideCalls { get; } = [];
        public List<HashSet<AssetHost>> UnhideCalls { get; } = [];
        public List<IReadOnlyList<AssetHost>> SetSelectedCalls { get; } = [];
    }

    [Fact]
    public void HideSelectedHosts_UnhidePassesHiddenSubsetToSetSelectedHosts_AndClosePrunesCache()
    {
        var assetA = new AssetTRIG("trig_a", Vector3.Zero, AssetTemplate.Box_Trigger);
        var assetB = new AssetTRIG("trig_b", new Vector3(1, 0, 0), AssetTemplate.Box_Trigger);
        var hostA = AssetHost.FromLegacy(assetA, Platform.GameCube);
        var hostB = AssetHost.FromLegacy(assetB, Platform.GameCube);

        var editorA = new FakeHideEditor();
        editorA.Hosts.Add(hostA);
        editorA.Selected.Add(hostA);

        var editorB = new FakeHideEditor();
        editorB.Hosts.Add(hostB);
        editorB.Selected.Add(hostB);

        var editors = new List<FakeHideEditor> { editorA, editorB };
        HashSet<AssetHost> latestHidden = null;

        // First toggle: hides selected hosts across both archives.
        ArchiveEditorManager.ToggleHideSelectedHosts(
            editors,
            ref latestHidden,
            e => e.Selected,
            (e, h) => e.Hosts.Contains(h),
            (e, set) =>
            {
                e.HideCalls.Add([.. set]);
                e.Selected.Clear();
            },
            (e, set) => e.UnhideCalls.Add([.. set]),
            (e, subset) => e.SetSelectedCalls.Add(subset));

        Assert.True(hostA.IsInvisible);
        Assert.True(hostB.IsInvisible);
        Assert.True(assetA.isInvisible);
        Assert.True(assetB.isInvisible);
        Assert.NotNull(latestHidden);
        Assert.Equal(2, latestHidden.Count);
        Assert.Single(editorA.HideCalls);
        Assert.Single(editorB.HideCalls);

        // Second toggle with empty selection: unhides and passes each editor's matching subset to SetSelectedHosts.
        ArchiveEditorManager.ToggleHideSelectedHosts(
            editors,
            ref latestHidden,
            e => e.Selected,
            (e, h) => e.Hosts.Contains(h),
            (e, set) => e.HideCalls.Add([.. set]),
            (e, set) => e.UnhideCalls.Add([.. set]),
            (e, subset) => e.SetSelectedCalls.Add(subset));

        Assert.False(hostA.IsInvisible);
        Assert.False(hostB.IsInvisible);
        Assert.False(assetA.isInvisible);
        Assert.False(assetB.isInvisible);
        Assert.Null(latestHidden);
        Assert.Single(editorA.SetSelectedCalls);
        Assert.Same(hostA, Assert.Single(editorA.SetSelectedCalls[0]));
        Assert.Single(editorB.SetSelectedCalls);
        Assert.Same(hostB, Assert.Single(editorB.SetSelectedCalls[0]));

        // Hide again, then close editorA (simulating DisposeArchive clearing its hosts and removal from openEditors).
        editorA.Selected.Add(hostA);
        editorB.Selected.Add(hostB);
        ArchiveEditorManager.ToggleHideSelectedHosts(
            editors,
            ref latestHidden,
            e => e.Selected,
            (e, h) => e.Hosts.Contains(h),
            (e, _) => e.Selected.Clear(),
            (_, _) => { },
            (_, _) => { });

        Assert.NotNull(latestHidden);
        Assert.Equal(2, latestHidden.Count);

        editorA.Hosts.Clear();
        editors.Remove(editorA);
        ArchiveEditorManager.PruneClosedEditorHiddenHosts(
            editors,
            editorA,
            ref latestHidden,
            (e, h) => e.Hosts.Contains(h));

        Assert.NotNull(latestHidden);
        Assert.Single(latestHidden);
        Assert.Contains(hostB, latestHidden);
        Assert.DoesNotContain(hostA, latestHidden);

        // Closing the last editor clears latestHiddenHosts completely.
        editors.Remove(editorB);
        ArchiveEditorManager.PruneClosedEditorHiddenHosts(
            editors,
            editorB,
            ref latestHidden,
            (e, h) => e.Hosts.Contains(h));

        Assert.Null(latestHidden);
    }

    [Fact]
    public void RemoveAssets_RemovesOnlyMatchingAssetIDs_AndRestoresMutationScopeOnException()
    {
        // Verify UiMutationScope handles nested scopes and exceptions cleanly.
        bool mutating = false;
        using (UiMutationScope.Enter(ref mutating))
        {
            Assert.True(mutating);
            Assert.Throws<InvalidOperationException>((Action)(() =>
            {
                using var inner = UiMutationScope.Enter(ref mutating);
                Assert.True(mutating);
                throw new InvalidOperationException("simulated failure");
            }));
            Assert.True(mutating);
        }
        Assert.False(mutating);

        RunOnSta(() =>
        {
            using var editor = new ArchiveEditor(null, null)
            {
                archive = CreateTestArchive("remove_assets_test"),
            };

            int layer = editor.archive.AddLayer();
            var keepSelected = new AssetTRIG("trig_keep_selected", Vector3.Zero, AssetTemplate.Box_Trigger);
            var removeUnselected = new AssetTRIG("trig_remove_unselected", new Vector3(1, 0, 0), AssetTemplate.Box_Trigger);
            var keepUnselected = new AssetTRIG("trig_keep_unselected", new Vector3(2, 0, 0), AssetTemplate.Box_Trigger);

            editor.archive.AddNewAsset(keepSelected, layer);
            editor.archive.AddNewAsset(removeUnselected, layer);
            editor.archive.AddNewAsset(keepUnselected, layer);

            editor.PopulateLayerComboBox();
            editor.SelectedLayerIndex = layer;
            editor.PopulateAssetListAndComboBox();

            var listView = GetListViewAssets(editor);
            Assert.Equal(3, listView.Items.Count);

            // Select an unrelated row before calling RemoveAssets with a different asset ID.
            var selectedRow = listView.Items.Cast<ListViewItem>().Single(i => (uint)i.Tag == keepSelected.assetID);
            selectedRow.Selected = true;

            editor.RemoveAssets([(uint)removeUnselected.assetID]);

            Assert.False(GetProgramIsChangingStuff(editor));
            Assert.False(editor.archive.ContainsAsset(removeUnselected.assetID));
            Assert.True(editor.archive.ContainsAsset(keepSelected.assetID));
            Assert.True(editor.archive.ContainsAsset(keepUnselected.assetID));

            var remainingIDs = listView.Items.Cast<ListViewItem>().Select(i => (uint)i.Tag).ToHashSet();
            Assert.Equal(2, remainingIDs.Count);
            Assert.Contains((uint)keepSelected.assetID, remainingIDs);
            Assert.Contains((uint)keepUnselected.assetID, remainingIDs);
            Assert.DoesNotContain((uint)removeUnselected.assetID, remainingIDs);
            Assert.True(listView.Items.Cast<ListViewItem>().Single(i => (uint)i.Tag == keepSelected.assetID).Selected);
        });
    }

    [Fact]
    public void LinkEditor_CheckBoxHexAndTextBoxLeave_NoSelectionDoesNotThrow()
    {
        RunOnSta(() =>
        {
            var ctor = typeof(LinkEditor).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                types: [typeof(GameVersion), typeof(Link[]), typeof(LinkType), typeof(uint)],
                modifiers: null);
            Assert.NotNull(ctor);

            using var linkEditor = (LinkEditor)ctor.Invoke([GameVersion.BFBB, Array.Empty<Link>(), LinkType.Normal, 0u]);

            var listBoxField = typeof(LinkEditor).GetField("listBoxLinks", BindingFlags.Instance | BindingFlags.NonPublic);
            var changingField = typeof(LinkEditor).GetField("ProgramIsChangingStuff", BindingFlags.Instance | BindingFlags.NonPublic);
            var checkBoxHexChanged = typeof(LinkEditor).GetMethod("checkBoxHex_CheckedChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            var textBoxLeave = typeof(LinkEditor).GetMethod("textBox_Leave", BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.NotNull(listBoxField);
            Assert.NotNull(changingField);
            Assert.NotNull(checkBoxHexChanged);
            Assert.NotNull(textBoxLeave);

            var listBox = (ListBox)listBoxField.GetValue(linkEditor);
            Assert.NotNull(listBox);
            Assert.Equal(-1, listBox.SelectedIndex);

            var ex1 = Record.Exception(() => checkBoxHexChanged.Invoke(linkEditor, [null, EventArgs.Empty]));
            Assert.Null(ex1);
            Assert.False((bool)changingField.GetValue(linkEditor));

            var ex2 = Record.Exception(() => textBoxLeave.Invoke(linkEditor, [null, EventArgs.Empty]));
            Assert.Null(ex2);
            Assert.False((bool)changingField.GetValue(linkEditor));
        });
    }

    private sealed class FakeTargetEditor(bool targeted, bool hasArchive)
    {
        public bool Targeted { get; } = targeted;
        public bool HasArchive { get; } = hasArchive;
    }

    [Fact]
    public void GetTargetArchiveEditor_SkipsNullAndEmptyEditors_AndReturnsTargetedLoadedEditor()
    {
        var targetedEmpty = new FakeTargetEditor(targeted: true, hasArchive: false);
        var untargetedLoaded = new FakeTargetEditor(targeted: false, hasArchive: true);
        var targetedLoaded = new FakeTargetEditor(targeted: true, hasArchive: true);

        Assert.Null(ArchiveEditorManager.GetTargetArchiveEditor<FakeTargetEditor>(
            null,
            e => e.Targeted,
            e => e.HasArchive));

        Assert.Null(ArchiveEditorManager.GetTargetArchiveEditor(
            [null, targetedEmpty, untargetedLoaded],
            e => e.Targeted,
            e => e.HasArchive));

        var resolved = ArchiveEditorManager.GetTargetArchiveEditor(
            [null, targetedEmpty, untargetedLoaded, targetedLoaded],
            e => e.Targeted,
            e => e.HasArchive);
        Assert.Same(targetedLoaded, resolved);

        Assert.Throws<ArgumentNullException>(() =>
            ArchiveEditorManager.GetTargetArchiveEditor([targetedLoaded], null, e => e.HasArchive));
        Assert.Throws<ArgumentNullException>(() =>
            ArchiveEditorManager.GetTargetArchiveEditor([targetedLoaded], e => e.Targeted, null));
    }

    private sealed class FakeSelectionEditor(bool hasArchive = true)
    {
        public bool HasArchive { get; } = hasArchive;
        public Dictionary<uint, AssetHost> HostsById { get; } = [];
        public List<(IReadOnlyList<AssetHost> Hosts, bool ClearIfEmpty)> SetSelectedCalls { get; } = [];

        public void AddHost(AssetHost host) => HostsById[host.AssetID] = host;

        public bool OwnsHost(AssetHost host) =>
            HostsById.TryGetValue(host.AssetID, out var found) && ReferenceEquals(found, host);

        public AssetHost ResolveOwnedHost(Asset asset) =>
            HostsById.TryGetValue(asset.assetID, out var found) && ReferenceEquals(found.LegacyAsset, asset)
                ? found
                : null;
    }

    [Fact]
    public void SetSelectedHosts_FiltersPerEditorByHostOwnership_HandlesCollidingIdsAndClearIfEmpty()
    {
        var hostA1 = AssetHost.FromLegacy(new AssetTRIG("sel_host_a1", Vector3.Zero, AssetTemplate.Box_Trigger), Platform.GameCube);
        var hostB1 = AssetHost.FromLegacy(new AssetTRIG("sel_host_b1", Vector3.Zero, AssetTemplate.Box_Trigger), Platform.GameCube);
        var collidingHostA = AssetHost.FromLegacy(new AssetTRIG("sel_host_shared", Vector3.Zero, AssetTemplate.Box_Trigger), Platform.GameCube);
        var collidingHostB = AssetHost.FromLegacy(new AssetTRIG("sel_host_shared", Vector3.Zero, AssetTemplate.Box_Trigger), Platform.GameCube);

        Assert.Equal(collidingHostA.AssetID, collidingHostB.AssetID);
        Assert.NotSame(collidingHostA, collidingHostB);

        var emptyEditor = new FakeSelectionEditor(hasArchive: false);
        var editorA = new FakeSelectionEditor();
        editorA.AddHost(hostA1);
        editorA.AddHost(collidingHostA);

        var editorB = new FakeSelectionEditor();
        editorB.AddHost(hostB1);
        editorB.AddHost(collidingHostB);

        var editorC = new FakeSelectionEditor();

        var editors = new List<FakeSelectionEditor> { null, emptyEditor, editorA, editorB, editorC };

        // Multi-archive broadcast with clearIfEmpty: true filters per editor by host instance ownership.
        ArchiveEditorManager.SetSelectedHosts(
            editors,
            [hostA1, null, collidingHostA, hostB1],
            clearIfEmpty: true,
            e => e.HasArchive,
            (e, h) => e.OwnsHost(h),
            (e, hosts, clear) => e.SetSelectedCalls.Add((hosts, clear)));

        Assert.Empty(emptyEditor.SetSelectedCalls);

        Assert.Single(editorA.SetSelectedCalls);
        Assert.True(editorA.SetSelectedCalls[0].ClearIfEmpty);
        Assert.Equal(2, editorA.SetSelectedCalls[0].Hosts.Count);
        Assert.Same(hostA1, editorA.SetSelectedCalls[0].Hosts[0]);
        Assert.Same(collidingHostA, editorA.SetSelectedCalls[0].Hosts[1]);

        Assert.Single(editorB.SetSelectedCalls);
        Assert.True(editorB.SetSelectedCalls[0].ClearIfEmpty);
        Assert.Same(hostB1, Assert.Single(editorB.SetSelectedCalls[0].Hosts));

        Assert.Single(editorC.SetSelectedCalls);
        Assert.True(editorC.SetSelectedCalls[0].ClearIfEmpty);
        Assert.Empty(editorC.SetSelectedCalls[0].Hosts);

        // Colliding AssetID owned by editorB with clearIfEmpty: false does not match editorA and propagates clearIfEmpty.
        ArchiveEditorManager.SetSelectedHosts(
            editors,
            [collidingHostB],
            clearIfEmpty: false,
            e => e.HasArchive,
            (e, h) => e.OwnsHost(h),
            (e, hosts, clear) => e.SetSelectedCalls.Add((hosts, clear)));

        Assert.Equal(2, editorA.SetSelectedCalls.Count);
        Assert.False(editorA.SetSelectedCalls[1].ClearIfEmpty);
        Assert.Empty(editorA.SetSelectedCalls[1].Hosts);

        Assert.Equal(2, editorB.SetSelectedCalls.Count);
        Assert.False(editorB.SetSelectedCalls[1].ClearIfEmpty);
        Assert.Same(collidingHostB, Assert.Single(editorB.SetSelectedCalls[1].Hosts));

        Assert.Equal(2, editorC.SetSelectedCalls.Count);
        Assert.False(editorC.SetSelectedCalls[1].ClearIfEmpty);
        Assert.Empty(editorC.SetSelectedCalls[1].Hosts);

        // Null editors collection is a no-op; null delegates throw ArgumentNullException.
        Assert.Null(Record.Exception(() =>
            ArchiveEditorManager.SetSelectedHosts<FakeSelectionEditor>(
                null,
                [hostA1],
                clearIfEmpty: true,
                e => e.HasArchive,
                (e, h) => e.OwnsHost(h),
                (e, hosts, clear) => e.SetSelectedCalls.Add((hosts, clear)))));

        Assert.Throws<ArgumentNullException>(() =>
            ArchiveEditorManager.SetSelectedHosts(editors, [hostA1], true, null, (e, h) => e.OwnsHost(h), (_, _, _) => { }));
        Assert.Throws<ArgumentNullException>(() =>
            ArchiveEditorManager.SetSelectedHosts(editors, [hostA1], true, e => e.HasArchive, null, (_, _, _) => { }));
        Assert.Throws<ArgumentNullException>(() =>
            ArchiveEditorManager.SetSelectedHosts(editors, [hostA1], true, e => e.HasArchive, (e, h) => e.OwnsHost(h), null));
    }

    [Fact]
    public void SetSelectedAssets_ResolvesOwnedHostsPerEditor_HandlesCollidingIdsAndClearIfEmpty()
    {
        var assetA = new AssetTRIG("sel_legacy_a", Vector3.Zero, AssetTemplate.Box_Trigger);
        var assetB = new AssetTRIG("sel_legacy_b", Vector3.Zero, AssetTemplate.Box_Trigger);
        var collidingAssetA = new AssetTRIG("sel_legacy_shared", Vector3.Zero, AssetTemplate.Box_Trigger);
        var collidingAssetB = new AssetTRIG("sel_legacy_shared", Vector3.Zero, AssetTemplate.Box_Trigger);
        var foreignAsset = new AssetTRIG("sel_legacy_foreign", Vector3.Zero, AssetTemplate.Box_Trigger);

        Assert.Equal(collidingAssetA.assetID, collidingAssetB.assetID);
        Assert.NotSame(collidingAssetA, collidingAssetB);

        var hostA = AssetHost.FromLegacy(assetA, Platform.GameCube);
        var hostB = AssetHost.FromLegacy(assetB, Platform.GameCube);
        var collidingHostA = AssetHost.FromLegacy(collidingAssetA, Platform.GameCube);
        var collidingHostB = AssetHost.FromLegacy(collidingAssetB, Platform.GameCube);

        var emptyEditor = new FakeSelectionEditor(hasArchive: false);
        var editorA = new FakeSelectionEditor();
        editorA.AddHost(hostA);
        editorA.AddHost(collidingHostA);

        var editorB = new FakeSelectionEditor();
        editorB.AddHost(hostB);
        editorB.AddHost(collidingHostB);

        var editorC = new FakeSelectionEditor();

        var editors = new List<FakeSelectionEditor> { null, emptyEditor, editorA, editorB, editorC };

        // Multi-archive legacy asset broadcast resolves owned AssetHosts by ReferenceEquals on LegacyAsset.
        ArchiveEditorManager.SetSelectedAssets(
            editors,
            [assetA, null, collidingAssetA, foreignAsset, assetB],
            clearIfEmpty: true,
            e => e.HasArchive,
            (e, a) => e.ResolveOwnedHost(a),
            (e, hosts, clear) => e.SetSelectedCalls.Add((hosts, clear)));

        Assert.Empty(emptyEditor.SetSelectedCalls);

        Assert.Single(editorA.SetSelectedCalls);
        Assert.True(editorA.SetSelectedCalls[0].ClearIfEmpty);
        Assert.Equal(2, editorA.SetSelectedCalls[0].Hosts.Count);
        Assert.Same(hostA, editorA.SetSelectedCalls[0].Hosts[0]);
        Assert.Same(collidingHostA, editorA.SetSelectedCalls[0].Hosts[1]);

        Assert.Single(editorB.SetSelectedCalls);
        Assert.True(editorB.SetSelectedCalls[0].ClearIfEmpty);
        Assert.Same(hostB, Assert.Single(editorB.SetSelectedCalls[0].Hosts));

        Assert.Single(editorC.SetSelectedCalls);
        Assert.True(editorC.SetSelectedCalls[0].ClearIfEmpty);
        Assert.Empty(editorC.SetSelectedCalls[0].Hosts);

        // Colliding legacy asset owned by editorB with clearIfEmpty: false does not resolve in editorA.
        ArchiveEditorManager.SetSelectedAssets(
            editors,
            [collidingAssetB],
            clearIfEmpty: false,
            e => e.HasArchive,
            (e, a) => e.ResolveOwnedHost(a),
            (e, hosts, clear) => e.SetSelectedCalls.Add((hosts, clear)));

        Assert.Equal(2, editorA.SetSelectedCalls.Count);
        Assert.False(editorA.SetSelectedCalls[1].ClearIfEmpty);
        Assert.Empty(editorA.SetSelectedCalls[1].Hosts);

        Assert.Equal(2, editorB.SetSelectedCalls.Count);
        Assert.False(editorB.SetSelectedCalls[1].ClearIfEmpty);
        Assert.Same(collidingHostB, Assert.Single(editorB.SetSelectedCalls[1].Hosts));

        Assert.Equal(2, editorC.SetSelectedCalls.Count);
        Assert.False(editorC.SetSelectedCalls[1].ClearIfEmpty);
        Assert.Empty(editorC.SetSelectedCalls[1].Hosts);

        // Null editors collection is a no-op; null delegates throw ArgumentNullException.
        Assert.Null(Record.Exception(() =>
            ArchiveEditorManager.SetSelectedAssets<FakeSelectionEditor>(
                null,
                [assetA],
                clearIfEmpty: true,
                e => e.HasArchive,
                (e, a) => e.ResolveOwnedHost(a),
                (e, hosts, clear) => e.SetSelectedCalls.Add((hosts, clear)))));

        Assert.Throws<ArgumentNullException>(() =>
            ArchiveEditorManager.SetSelectedAssets(editors, [assetA], true, null, (e, a) => e.ResolveOwnedHost(a), (_, _, _) => { }));
        Assert.Throws<ArgumentNullException>(() =>
            ArchiveEditorManager.SetSelectedAssets(editors, [assetA], true, e => e.HasArchive, null, (_, _, _) => { }));
        Assert.Throws<ArgumentNullException>(() =>
            ArchiveEditorManager.SetSelectedAssets(editors, [assetA], true, e => e.HasArchive, (e, a) => e.ResolveOwnedHost(a), null));
    }

    [Fact]
    public void EmptyArchiveEditor_ViewportActionsAndTargeting_DoNotThrowAndSkipEmptyEditors()
    {
        RunOnSta(() =>
        {
            using var emptyEditor = new ArchiveEditor(null, null);
            using var loadedEditor = new ArchiveEditor(null, null)
            {
                archive = CreateTestArchive("empty_guard_loaded_test"),
            };

            try
            {
                int layer = loadedEditor.archive.AddLayer();
                var hiddenAsset = new AssetTRIG("trig_hidden_empty_guard", Vector3.Zero, AssetTemplate.Box_Trigger);
                loadedEditor.archive.AddNewAsset(hiddenAsset, layer);
                var hiddenHost = loadedEditor.archive.GetHost(hiddenAsset.assetID);
                hiddenHost.IsInvisible = true;

                loadedEditor.PopulateLayerComboBox();
                loadedEditor.SelectedLayerIndex = layer;
                loadedEditor.PopulateAssetListAndComboBox();

                Assert.False(emptyEditor.UnhideAllAssets());
                Assert.Null(Record.Exception(() => emptyEditor.HideAssets([hiddenHost])));
                Assert.Null(Record.Exception(() => emptyEditor.PasteAssets()));
                Assert.Null(emptyEditor.PlaceTemplateHosts(AssetTemplate.Box_Trigger, Vector3.Zero));

                emptyEditor.SetTargetedOn();
                Assert.False(emptyEditor.Targeted);

                Program.ArchiveManager.ArchiveEditors.Add(emptyEditor);
                Program.ArchiveManager.ArchiveEditors.Add(loadedEditor);

                // Even if an empty editor were marked targeted, GetTargetArchiveEditor must ignore it.
                SetTargeted(emptyEditor, true);
                Assert.Null(Program.ArchiveManager.GetTargetArchiveEditor());

                SetTargeted(loadedEditor, true);
                Assert.Same(loadedEditor, Program.ArchiveManager.GetTargetArchiveEditor());

                // UnhideAllAssets must skip empty editors and still unhide loaded editors.
                Assert.True(Program.ArchiveManager.UnhideAllAssets());
                Assert.False(hiddenHost.IsInvisible);
            }
            finally
            {
                loadedEditor.DisposeArchive();
            }
        });
    }

    [Fact]
    public void DisposeArchive_ClearsTargetFocusAndDisablesTemplateFocusCheckBox()
    {
        RunOnSta(() =>
        {
            using var editor = new ArchiveEditor(null, null)
            {
                archive = CreateTestArchive("dispose_target_clear_test"),
            };

            var checkBoxField = typeof(ArchiveEditor).GetField("checkBoxTemplateFocus", BindingFlags.Instance | BindingFlags.NonPublic);
            var setMenuItemsEnabled = typeof(ArchiveEditor).GetMethod("SetMenuItemsEnabled", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(checkBoxField);
            Assert.NotNull(setMenuItemsEnabled);
            var checkBox = (CheckBox)checkBoxField.GetValue(editor);
            Assert.NotNull(checkBox);

            Program.ArchiveManager.ArchiveEditors.Add(editor);
            setMenuItemsEnabled.Invoke(editor, null);
            SetTargeted(editor, true);

            Assert.True(editor.Targeted);
            Assert.True(checkBox.Enabled);
            Assert.Same(editor, Program.ArchiveManager.GetTargetArchiveEditor());

            editor.DisposeArchive();

            Assert.Null(editor.archive);
            Assert.False(editor.Targeted);
            Assert.False(checkBox.Checked);
            Assert.False(checkBox.Enabled);
            Assert.Null(Program.ArchiveManager.GetTargetArchiveEditor());

            // Defense in depth: SetMenuItemsEnabled also clears Checked when archive is null.
            checkBox.Checked = true;
            setMenuItemsEnabled.Invoke(editor, null);
            Assert.False(checkBox.Checked);
            Assert.False(editor.Targeted);
        });
    }

    private static void RunOnSta(Action action, TimeSpan? timeout = null)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);

            var previousArchiveManager = Program.ArchiveManager;
            var previousNameRepository = Program.NameRepository;
            var previousUndoBuffer = Program.UndoBuffer;
            try
            {
                Program.ArchiveManager = new ArchiveEditorManager();
                Program.NameRepository = new NameRepository();
                Program.UndoBuffer = new UndoBuffer();
                action();
            }
            catch (Exception exception) { failure = exception; }
            finally
            {
                Program.ArchiveManager = previousArchiveManager;
                Program.NameRepository = previousNameRepository;
                Program.UndoBuffer = previousUndoBuffer;
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(timeout ?? TimeSpan.FromSeconds(30)), "Editor UI state sync test did not complete within timeout.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
