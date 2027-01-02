using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.AssetEditors;
using IndustrialPark.Assets;
using IndustrialPark.MainWindow.Other;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest.MainWindow;

public class MainWindowDockingCoordinatorTests
{
    private sealed class FakeNativeWindowDragService : INativeWindowDragService
    {
        public int ReleaseCaptureCalls { get; private set; }
        public List<IntPtr> TitleBarDragHandles { get; } = [];

        public void ReleaseCapture() => ReleaseCaptureCalls++;
        public void BeginTitleBarDrag(IntPtr windowHandle) => TitleBarDragHandles.Add(windowHandle);
    }

    private sealed class FakeTabEntry(string tabToken, string editorToken, Rectangle tabRect, int width = 300, IntPtr handle = default)
    {
        public string TabToken { get; } = tabToken;
        public string EditorToken { get; } = editorToken;
        public Rectangle TabRect { get; } = tabRect;
        public int Width { get; } = width;
        public IntPtr Handle { get; set; } = handle == IntPtr.Zero ? new IntPtr(0x1000) : handle;
        public bool HandleReady { get; set; } = true;
    }

    private sealed class FakeMainWindowDockHost : IMainWindowDockHost
    {
        public bool IsFormLive { get; set; } = true;
        public bool IsFormHandleReady { get; set; } = true;
        public bool IsTabControlLive { get; set; } = true;
        public bool IsTabControlHandleReady { get; set; } = true;
        public bool IsLeftSplitContainerLive { get; set; } = true;
        public bool IsLeftPanelLive { get; set; } = true;
        public bool IsRightSplitContainerLive { get; set; } = true;
        public bool IsRightSplitContainerHandleReady { get; set; } = true;

        public bool IsLeftSplitContainerReadyForSave { get; set; } = true;
        public int LeftSplitterDistance { get; set; } = 240;
        public bool IsRightSplitContainerReadyForSave { get; set; } = true;
        public int RightPanelWidth { get; set; } = 320;

        public bool IsLeftDockPanelCollapsed { get; set; } = true;
        public bool IsRightDockPanelCollapsed { get; set; } = true;

        public Rectangle RightSplitContainerScreenBounds { get; set; } = new(100, 50, 1000, 600);
        public Rectangle TabControlScreenBounds { get; set; } = new(700, 50, 300, 600);
        public Point CursorPosition { get; set; } = new(500, 200);
        public bool ShowToolbar { get; set; } = true;

        public List<FakeTabEntry> Tabs { get; } = [];
        public object SelectedTab { get; private set; }
        public int SuspendLayoutCalls { get; private set; }
        public List<bool> ResumeLayoutCalls { get; } = [];
        public List<int> ClosedTabIndices { get; } = [];
        public List<object> DisposedTabTokens { get; } = [];
        public List<(object EditorToken, Point Location)> ShownFloatingEditors { get; } = [];
        public List<(object TabToken, object EditorToken, int Index)> RestoredTabs { get; } = [];
        public List<int> AppliedLeftDockWidths { get; } = [];
        public List<int> AppliedRightDockWidths { get; } = [];
        public int UndockAllArchiveEditorsCalls { get; private set; }
        public int DockTargetArchiveEditorCalls { get; private set; }
        public bool TryDockTargetArchiveEditorResult { get; set; } = true;
        public int TabBoundsReadCount { get; private set; }

        public Action<object, Point> OnShowFloatingEditor { get; set; }
        public Action<Func<InternalEditor, bool>> OnCloseDockedEditorsMatching { get; set; }

        public int DockedEditorsCount => Tabs.Count;

        public void SetLeftDockPanelCollapsed(bool collapsed) => IsLeftDockPanelCollapsed = collapsed;
        public void SetRightDockPanelCollapsed(bool collapsed) => IsRightDockPanelCollapsed = collapsed;

        public bool TryApplyLeftDockWidth(int desiredWidth)
        {
            AppliedLeftDockWidths.Add(desiredWidth);
            return true;
        }

        public bool TryApplyRightDockWidth(int desiredWidth)
        {
            AppliedRightDockWidths.Add(desiredWidth);
            return true;
        }

        public Rectangle GetRightSplitContainerScreenBounds() => RightSplitContainerScreenBounds;

        public Rectangle GetTabControlScreenBounds()
        {
            TabBoundsReadCount++;
            return TabControlScreenBounds;
        }

        public void SuspendTabControlLayout() => SuspendLayoutCalls++;
        public void ResumeTabControlLayout(bool performLayout) => ResumeLayoutCalls.Add(performLayout);

        public bool TryFindTabIndexAt(Point clientLocation, out int index)
        {
            for (int i = 0; i < Tabs.Count; i++)
            {
                if (Tabs[i].TabRect.Contains(clientLocation))
                {
                    index = i;
                    return true;
                }
            }

            index = -1;
            return false;
        }

        public void CloseDockedEditorAt(int index) => ClosedTabIndices.Add(index);

        public bool TryGetDockedEditorAt(int index, out object tabToken, out object editorToken)
        {
            if (index >= 0 && index < Tabs.Count)
            {
                tabToken = Tabs[index].TabToken;
                editorToken = Tabs[index].EditorToken;
                return true;
            }

            tabToken = null;
            editorToken = null;
            return false;
        }

        public void DetachEditorFromTab(int index, object tabToken, object editorToken)
        {
            if (index >= 0 && index < Tabs.Count)
                Tabs.RemoveAt(index);
        }

        public int GetEditorWidth(object editorToken)
        {
            foreach (var entry in Tabs)
            {
                if (ReferenceEquals(entry.EditorToken, editorToken))
                    return entry.Width;
            }

            return 300;
        }

        public void ShowFloatingEditor(object editorToken, Point location)
        {
            ShownFloatingEditors.Add((editorToken, location));
            OnShowFloatingEditor?.Invoke(editorToken, location);
        }

        public void RestoreUndockedEditorToTab(object tabToken, object editorToken, int index)
        {
            RestoredTabs.Add((tabToken, editorToken, index));
            int insertIndex = Math.Clamp(index, 0, Tabs.Count);
            Tabs.Insert(insertIndex, new FakeTabEntry((string)tabToken, (string)editorToken, new Rectangle(0, 0, 80, 24)));
            SelectedTab = tabToken;
        }

        public void DisposeTabToken(object tabToken) => DisposedTabTokens.Add(tabToken);

        public bool IsEditorHandleReady(object editorToken) => EditorHandleReadyMap.TryGetValue(editorToken, out bool ready) ? ready : true;
        public IntPtr GetEditorHandle(object editorToken) => EditorHandleMap.TryGetValue(editorToken, out IntPtr handle) ? handle : new IntPtr(0x2000);

        public Dictionary<object, bool> EditorHandleReadyMap { get; } = [];
        public Dictionary<object, IntPtr> EditorHandleMap { get; } = [];

        public bool CanDockEditor(InternalEditor editor) => editor != null;
        public bool TryFindTabTokenForEditor(InternalEditor editor, out object tabToken) { tabToken = null; return false; }
        public void ActivateAlreadyDockedEditor(InternalEditor editor) { }
        public object AttachEditorToNewTab(InternalEditor editor) => "new-tab";
        public void TrySelectTabToken(object tabToken) => SelectedTab = tabToken;
        public bool TryRemoveAndDisposeTabForEditor(InternalEditor editor) => false;
        public void EvictOverflowDockedEditors(int maxDockedEditors) { }

        public void CloseDockedEditorsMatching(Func<InternalEditor, bool> shouldKeep) =>
            OnCloseDockedEditorsMatching?.Invoke(shouldKeep);

        public void UndockAllDockedArchiveEditors() => UndockAllArchiveEditorsCalls++;

        public bool TryDockTargetArchiveEditor(ArchiveEditor archiveEditor)
        {
            DockTargetArchiveEditorCalls++;
            return TryDockTargetArchiveEditorResult;
        }
    }

    [Fact]
    public void SplitterPersistence_ClampsNegativesIgnoresCollapsedOrZeroAndSavesVisibleWidths()
    {
        var host = new FakeMainWindowDockHost();
        var drag = new FakeNativeWindowDragService();
        var coordinator = new MainWindowDockingCoordinator(host, drag);

        coordinator.SetDockLeftSizeInit(-10);
        coordinator.SetDockRightSizeInit(-42);
        Assert.Equal(0, coordinator.DockLeftSizeInit);
        Assert.Equal(0, coordinator.DockLeftSizeSave);
        Assert.Equal(0, coordinator.DockRightSizeInit);
        Assert.Equal(0, coordinator.DockRightSizeSave);

        coordinator.SetDockLeftSizeInit(240);
        coordinator.SetDockRightSizeInit(310);
        Assert.Equal(240, coordinator.DockLeftSizeSave);
        Assert.Equal(310, coordinator.DockRightSizeSave);

        // Collapsed panels must not overwrite saved widths.
        host.IsLeftSplitContainerReadyForSave = false;
        host.IsRightSplitContainerReadyForSave = false;
        host.LeftSplitterDistance = 120;
        host.RightPanelWidth = 150;
        coordinator.SaveDockPanelDistances();
        Assert.Equal(240, coordinator.DockLeftSizeSave);
        Assert.Equal(310, coordinator.DockRightSizeSave);

        // Zero-width panels must not overwrite saved widths.
        host.IsLeftSplitContainerReadyForSave = true;
        host.IsRightSplitContainerReadyForSave = true;
        host.LeftSplitterDistance = 0;
        host.RightPanelWidth = 0;
        coordinator.SaveDockPanelDistances();
        Assert.Equal(240, coordinator.DockLeftSizeSave);
        Assert.Equal(310, coordinator.DockRightSizeSave);

        // Visible positive widths update saved distances.
        host.LeftSplitterDistance = 275;
        host.RightPanelWidth = 385;
        coordinator.SaveDockPanelDistances();
        Assert.Equal(275, coordinator.DockLeftSizeSave);
        Assert.Equal(385, coordinator.DockRightSizeSave);
    }

    [Fact]
    public void TabDrag_ResetsOnMouseUpCaptureLossAndNonLeftMove_AndUndocksOutsideBounds()
    {
        var host = new FakeMainWindowDockHost
        {
            TabControlScreenBounds = new Rectangle(700, 100, 300, 500),
            CursorPosition = new Point(750, 150)
        };
        var tab0 = new FakeTabEntry("tab-0", "editor-0", new Rectangle(0, 0, 80, 24), width: 300);
        host.Tabs.Add(tab0);
        host.EditorHandleMap[tab0.EditorToken] = new IntPtr(0xABCD);
        var drag = new FakeNativeWindowDragService();
        var coordinator = new MainWindowDockingCoordinator(host, drag);

        // Mouse up resets drag state.
        coordinator.HandleTabMouseDown(MouseButtons.Left, new Point(12, 14));
        Assert.True(coordinator.IsDraggingTab);
        Assert.Equal(new Point(12, 14), coordinator.DragStartPoint);
        Assert.Equal(host.TabControlScreenBounds, coordinator.InitialDragRectangle);

        coordinator.HandleTabMouseUp();
        Assert.False(coordinator.IsDraggingTab);
        Assert.Equal(Point.Empty, coordinator.DragStartPoint);
        Assert.Equal(Rectangle.Empty, coordinator.InitialDragRectangle);

        // Capture loss resets drag state.
        coordinator.HandleTabMouseDown(MouseButtons.Left, new Point(16, 18));
        Assert.True(coordinator.IsDraggingTab);
        coordinator.HandleTabMouseCaptureChanged();
        Assert.False(coordinator.IsDraggingTab);

        // Non-left mouse move resets drag state without undocking.
        coordinator.HandleTabMouseDown(MouseButtons.Left, new Point(20, 10));
        host.CursorPosition = new Point(10, 10);
        coordinator.HandleTabMouseMove(MouseButtons.None);
        Assert.False(coordinator.IsDraggingTab);
        Assert.Single(host.Tabs);
        Assert.Empty(drag.TitleBarDragHandles);

        // Left drag staying inside initial bounds keeps dragging without undocking.
        coordinator.HandleTabMouseDown(MouseButtons.Left, new Point(20, 10));
        host.CursorPosition = new Point(800, 200);
        coordinator.HandleTabMouseMove(MouseButtons.Left);
        Assert.True(coordinator.IsDraggingTab);
        Assert.Single(host.Tabs);

        // Left drag leaving initial bounds resets drag state and triggers undock on matching tab.
        host.CursorPosition = new Point(400, 200);
        coordinator.HandleTabMouseMove(MouseButtons.Left);
        Assert.False(coordinator.IsDraggingTab);
        Assert.Empty(host.Tabs);
        Assert.Single(host.ShownFloatingEditors);
        Assert.Equal(new Point(250, 185), host.ShownFloatingEditors[0].Location);
        Assert.Equal([new IntPtr(0xABCD)], drag.TitleBarDragHandles);
    }

    [Fact]
    public void MiddleClickTab_ClosesMatchingTabAndIgnoresOtherButtons()
    {
        var host = new FakeMainWindowDockHost();
        host.Tabs.Add(new FakeTabEntry("tab-0", "editor-0", new Rectangle(0, 0, 80, 24)));
        host.Tabs.Add(new FakeTabEntry("tab-1", "editor-1", new Rectangle(80, 0, 80, 24)));
        var coordinator = new MainWindowDockingCoordinator(host, new FakeNativeWindowDragService());

        coordinator.HandleTabMouseClick(MouseButtons.Left, new Point(90, 10));
        Assert.Empty(host.ClosedTabIndices);

        coordinator.HandleTabMouseClick(MouseButtons.Middle, new Point(90, 10));
        Assert.Equal([1], host.ClosedTabIndices);
    }

    [Fact]
    public void BatchUpdates_NestSafelyDeferTabSelectionAndRecoverOnException()
    {
        var host = new FakeMainWindowDockHost();
        var coordinator = new MainWindowDockingCoordinator(host, new FakeNativeWindowDragService());

        // Extra EndDockedBatchUpdate when depth is 0 is a safe no-op.
        coordinator.EndDockedBatchUpdate();
        Assert.False(coordinator.IsDockedBatchUpdating);
        Assert.Empty(host.ResumeLayoutCalls);

        coordinator.RunDockedBatchUpdate(() =>
        {
            Assert.True(coordinator.IsDockedBatchUpdating);
            Assert.Equal(1, host.SuspendLayoutCalls);

            coordinator.SelectOrDeferTab("tab-1");
            Assert.Null(host.SelectedTab);

            coordinator.RunDockedBatchUpdate(() =>
            {
                Assert.True(coordinator.IsDockedBatchUpdating);
                Assert.Equal(1, host.SuspendLayoutCalls);
                coordinator.SelectOrDeferTab("tab-2");
                Assert.Null(host.SelectedTab);
            });

            // Still inside outer batch: selection must remain deferred and layout still suspended.
            Assert.True(coordinator.IsDockedBatchUpdating);
            Assert.Null(host.SelectedTab);
            Assert.Empty(host.ResumeLayoutCalls);
        });

        Assert.False(coordinator.IsDockedBatchUpdating);
        Assert.Equal("tab-2", host.SelectedTab);
        Assert.Equal([true], host.ResumeLayoutCalls);

        // Exception inside RunDockedBatchUpdate must decrement depth and resume layout.
        Assert.Throws<InvalidOperationException>(() =>
            coordinator.RunDockedBatchUpdate(() =>
            {
                coordinator.SelectOrDeferTab("tab-3");
                throw new InvalidOperationException("boom");
            }));

        Assert.False(coordinator.IsDockedBatchUpdating);
        Assert.Equal("tab-3", host.SelectedTab);
        Assert.Equal([true, true], host.ResumeLayoutCalls);
        Assert.Throws<ArgumentNullException>(() => coordinator.RunDockedBatchUpdate(null));
    }

    [Fact]
    public void UndockEditor_RollsBackWhenShowThrows_AndGuardsNativeDragOnHandleReadiness()
    {
        var host = new FakeMainWindowDockHost();
        var tab = new FakeTabEntry("tab-0", "editor-0", new Rectangle(0, 0, 80, 24));
        host.Tabs.Add(tab);
        host.OnShowFloatingEditor = (_, _) => throw new InvalidOperationException("show failed");
        var drag = new FakeNativeWindowDragService();
        var coordinator = new MainWindowDockingCoordinator(host, drag);

        coordinator.UndockEditor(0);

        Assert.Single(host.RestoredTabs);
        Assert.Equal("tab-0", host.RestoredTabs[0].TabToken);
        Assert.Empty(host.DisposedTabTokens);
        Assert.Empty(drag.TitleBarDragHandles);
        Assert.Single(host.Tabs);

        // When editor handle is not ready after show, undock succeeds without invoking native drag.
        host.OnShowFloatingEditor = null;
        host.EditorHandleReadyMap["editor-0"] = false;
        host.IsRightDockPanelCollapsed = false;

        coordinator.UndockEditor(0);

        Assert.Empty(host.Tabs);
        Assert.Equal(["tab-0"], host.DisposedTabTokens);
        Assert.True(host.IsRightDockPanelCollapsed);
        Assert.Empty(drag.TitleBarDragHandles);

        // When form becomes non-live after show, native drag is also skipped.
        var tab2 = new FakeTabEntry("tab-1", "editor-1", new Rectangle(0, 0, 80, 24));
        host.Tabs.Add(tab2);
        host.EditorHandleReadyMap["editor-1"] = true;
        host.OnShowFloatingEditor = (_, _) => host.IsFormLive = false;

        coordinator.UndockEditor(0);

        Assert.Empty(drag.TitleBarDragHandles);
    }

    [Fact]
    public void ClearDockedAssetEditors_RestoresCollapseFlagOnExceptionAndCollapsesWhenEmpty()
    {
        var host = new FakeMainWindowDockHost { IsRightDockPanelCollapsed = false };
        var coordinator = new MainWindowDockingCoordinator(host, new FakeNativeWindowDragService());

        bool collapseObservedInsideClear = true;
        host.OnCloseDockedEditorsMatching = _ =>
        {
            collapseObservedInsideClear = coordinator.CollapseOnEmpty;
            throw new InvalidOperationException("close failure");
        };

        Assert.Throws<InvalidOperationException>(() =>
            coordinator.ClearDockedAssetEditors(Array.Empty<AssetHost>()));

        Assert.False(collapseObservedInsideClear);
        Assert.True(coordinator.CollapseOnEmpty);

        // Legacy Asset overload also restores CollapseOnEmpty on exception.
        Assert.Throws<InvalidOperationException>(() =>
            coordinator.ClearDockedAssetEditors(Array.Empty<Asset>()));
        Assert.True(coordinator.CollapseOnEmpty);

        // Subsequent CloseDockPanelIfEmpty captures bounds and collapses when empty.
        coordinator.CloseDockPanelIfEmpty();
        Assert.True(host.IsRightDockPanelCollapsed);
        Assert.Equal(host.TabControlScreenBounds, coordinator.ImaginaryDockingZone);
    }

    [Fact]
    public void DockingZone_UsesImaginaryZoneWhenEmptyAndTabBoundsWhenOccupied()
    {
        var host = new FakeMainWindowDockHost
        {
            RightSplitContainerScreenBounds = new Rectangle(100, 50, 1000, 600),
            TabControlScreenBounds = new Rectangle(600, 50, 200, 600)
        };
        var coordinator = new MainWindowDockingCoordinator(host, new FakeNativeWindowDragService());

        coordinator.UpdateInitialDockingArea();
        Assert.Equal(new Rectangle(740, 50, 360, 600), coordinator.ImaginaryDockingZone);

        host.CursorPosition = new Point(800, 100);
        Assert.True(coordinator.IsPointerInDockingZone());

        host.CursorPosition = new Point(650, 100);
        Assert.False(coordinator.IsPointerInDockingZone());

        // With a docked editor, active tab bounds are checked instead of imaginary zone.
        host.Tabs.Add(new FakeTabEntry("tab-0", "editor-0", new Rectangle(0, 0, 80, 24)));
        Assert.True(coordinator.IsPointerInDockingZone());

        // Handle not ready returns false without reading bounds.
        int readsBefore = host.TabBoundsReadCount;
        host.IsFormHandleReady = false;
        Assert.False(coordinator.IsPointerInDockingZone());
        Assert.Equal(readsBefore, host.TabBoundsReadCount);
    }

    [Fact]
    public void AssetListDocking_EnforcesAutoDockShowToolbarLivenessAndFirstOpenSplitterWidth()
    {
        var host = new FakeMainWindowDockHost
        {
            IsLeftDockPanelCollapsed = true,
            ShowToolbar = true
        };
        var coordinator = new MainWindowDockingCoordinator(host, new FakeNativeWindowDragService())
        {
            AutoDockArchiveEditors = false
        };
        coordinator.SetDockLeftSizeInit(260);

        // AutoDockArchiveEditors == false -> RefreshAssetListDock undocks instead of docking.
        host.IsLeftDockPanelCollapsed = false;
        coordinator.RefreshAssetListDock();
        Assert.Equal(1, host.UndockAllArchiveEditorsCalls);
        Assert.Equal(0, host.DockTargetArchiveEditorCalls);
        Assert.True(host.IsLeftDockPanelCollapsed);
        Assert.Empty(host.AppliedLeftDockWidths);

        // AutoDockArchiveEditors == true but ShowToolbar == false -> still undocks.
        coordinator.AutoDockArchiveEditors = true;
        host.ShowToolbar = false;
        host.IsLeftDockPanelCollapsed = false;
        coordinator.RefreshAssetListDock();
        Assert.Equal(2, host.UndockAllArchiveEditorsCalls);
        Assert.Equal(0, host.DockTargetArchiveEditorCalls);
        Assert.True(host.IsLeftDockPanelCollapsed);

        // Both true -> docks, uncollapses, and applies first-open splitter width once.
        host.ShowToolbar = true;
        coordinator.RefreshAssetListDock();
        Assert.Equal(3, host.UndockAllArchiveEditorsCalls);
        Assert.Equal(1, host.DockTargetArchiveEditorCalls);
        Assert.False(host.IsLeftDockPanelCollapsed);
        Assert.Equal([260], host.AppliedLeftDockWidths);

        // Second dock does not re-apply initial splitter width.
        coordinator.DockAssetList();
        Assert.Equal(2, host.DockTargetArchiveEditorCalls);
        Assert.Equal([260], host.AppliedLeftDockWidths);

        // Non-live panel safely no-ops.
        host.IsLeftPanelLive = false;
        coordinator.RefreshAssetListDock();
        coordinator.DockAssetList();
        coordinator.UndockAssetList();
        Assert.Equal(2, host.DockTargetArchiveEditorCalls);
    }
}
