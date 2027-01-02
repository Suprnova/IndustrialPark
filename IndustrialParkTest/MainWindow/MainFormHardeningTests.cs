using DiscordRPC;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.MainWindow;

[Collection("Asset reference display")]
public class MainFormHardeningTests
{
    [Theory]
    [InlineData(200, 800, 4, 25, 25, 200)]
    [InlineData(5, 800, 4, 25, 25, 25)]
    [InlineData(900, 800, 4, 25, 25, 771)]
    [InlineData(100, 40, 4, 25, 25, null)]
    public void MainForm_TryClampSplitterDistance_ClampsWithinValidPanelBounds(
        int desired,
        int totalSize,
        int splitterWidth,
        int panel1MinSize,
        int panel2MinSize,
        int? expected)
    {
        int? clamped = MainForm.TryClampSplitterDistance(desired, totalSize, splitterWidth, panel1MinSize, panel2MinSize);
        Assert.Equal(expected, clamped);
    }

    [Fact]
    public void MainForm_EvictOverflowDockedEditors_BreaksWhenEditorCancelsClose()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var tabControl = new TabControl();
            hostForm.Controls.Add(tabControl);
            int closeAttempts = 0;

            var uncancellableEditor = new Form { TopLevel = false };
            uncancellableEditor.FormClosing += (_, e) =>
            {
                closeAttempts++;
                e.Cancel = true;
            };

            var page1 = new TabPage("Editor1");
            page1.Controls.Add(uncancellableEditor);
            tabControl.TabPages.Add(page1);

            var secondEditor = new Form { TopLevel = false };
            var page2 = new TabPage("Editor2");
            page2.Controls.Add(secondEditor);
            tabControl.TabPages.Add(page2);

            try
            {
                hostForm.Show();
                uncancellableEditor.Show();
                Assert.True(uncancellableEditor.IsHandleCreated);

                // MaxDockedEditors = 1, current count = 2, oldest cancels close -> must break instead of looping forever.
                MainForm.EvictOverflowDockedEditors(tabControl, maxDockedEditors: 1);

                Assert.Equal(1, closeAttempts);
                Assert.Equal(2, tabControl.TabPages.Count);
            }
            finally
            {
                uncancellableEditor.Dispose();
                secondEditor.Dispose();
            }
        });
    }

    [Fact]
    public void MainForm_MarshalToUiThread_MarshalsCrossThreadCallsAndSkipsDisposedControls()
    {
        RunOnSta(() =>
        {
            int uiThreadId = Thread.CurrentThread.ManagedThreadId;
            int invokedThreadId = -1;
            using var done = new ManualResetEventSlim(false);

            using var hostForm = new Form();
            _ = hostForm.Handle; // Ensure handle is created on STA thread

            Thread worker = new Thread(() =>
            {
                MainForm.MarshalToUiThread(hostForm, () =>
                {
                    invokedThreadId = Thread.CurrentThread.ManagedThreadId;
                    done.Set();
                });
            });
            worker.Start();

            // Pump messages until BeginInvoke executes on the STA thread.
            DateTime deadline = DateTime.UtcNow.AddSeconds(30);
            while (!done.IsSet && DateTime.UtcNow < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            worker.Join(TimeSpan.FromSeconds(30));

            Assert.True(done.IsSet, "Cross-thread marshaled action was not invoked.");
            Assert.Equal(uiThreadId, invokedThreadId);

            // Disposed control must no-op cleanly.
            hostForm.Dispose();
            bool ranAfterDispose = false;
            MainForm.MarshalToUiThread(hostForm, () => ranAfterDispose = true);
            Assert.False(ranAfterDispose);
        });
    }

    [Fact]
    public void MainForm_CleanupMainFormSubscriptionsAndWindows_UnsubscribesAndDisposesBoxes()
    {
        RunOnSta(() =>
        {
            var previousLogger = Program.Logger;
            var previousUndoBuffer = Program.UndoBuffer;
            try
            {
                Program.Logger = new Logger();
                Program.UndoBuffer = new UndoBuffer();

                var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
                var loggerBox = new ScrollableMessageBox("Log", "", true);
                var undoBox = new ScrollableMessageBox("Undo", "", true);

                int loggerCalls = 0;
                int undoCalls = 0;
                Logger.OutputHandler loggerHandler = (_, _) => loggerCalls++;
                Action undoHandler = () => undoCalls++;

                Program.Logger.Subscribe(loggerHandler);
                Program.UndoBuffer.Changed += undoHandler;

                typeof(MainForm).GetField("loggerBox", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mainForm, loggerBox);
                typeof(MainForm).GetField("undoBox", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mainForm, undoBox);
                typeof(MainForm).GetField("loggerOutputHandler", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mainForm, loggerHandler);
                typeof(MainForm).GetField("undoBoxChangedHandler", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mainForm, undoHandler);

                mainForm.CleanupMainFormSubscriptionsAndWindows();

                Assert.True(loggerBox.IsDisposed);
                Assert.True(undoBox.IsDisposed);

                Program.Logger.Log("after cleanup");
                Assert.Equal(0, loggerCalls);

                var changedField = typeof(UndoBuffer).GetField("Changed", BindingFlags.Instance | BindingFlags.NonPublic);
                var changedDelegate = (Delegate)changedField?.GetValue(Program.UndoBuffer);
                if (changedDelegate != null)
                    Assert.DoesNotContain(changedDelegate.GetInvocationList(), d => d.Equals(undoHandler));
                Assert.Equal(0, undoCalls);
            }
            finally
            {
                Program.Logger = previousLogger;
                Program.UndoBuffer = previousUndoBuffer;
            }
        });
    }

    [Fact]
    public void MainForm_CleanupMainFormSubscriptionsAndWindows_DisposesDiscordRpcResources()
    {
        RunOnSta(() =>
        {
            var previousFactory = DiscordRPCController.ClientFactory;
            var previousAutoInit = DiscordRPCController.AutoInitializeClient;
            var previousArchiveEditors = DiscordRPCController.archiveEditors;

            try
            {
                DiscordRPCController.CleanupResources();
                DiscordRPCController.AutoInitializeClient = false;
                DiscordRPCController.ClientFactory = () => new DiscordRpcClient("000000000000000000");
                DiscordRPCController.archiveEditors = new List<ArchiveEditor>();

                DiscordRPCController.ToggleDiscordRichPresence(true);
                var createdClient = DiscordRPCController.client;
                var createdTimer = DiscordRPCController.timer1;
                Assert.NotNull(createdClient);
                Assert.NotNull(createdTimer);

                var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
                mainForm.CleanupMainFormSubscriptionsAndWindows();

                Assert.Null(DiscordRPCController.client);
                Assert.Null(DiscordRPCController.timer1);
                Assert.True(createdClient.IsDisposed);
                Assert.False(createdTimer.Enabled);
            }
            finally
            {
                DiscordRPCController.CleanupResources();
                DiscordRPCController.ClientFactory = previousFactory;
                DiscordRPCController.AutoInitializeClient = previousAutoInit;
                DiscordRPCController.archiveEditors = previousArchiveEditors;
            }
        });
    }

    [Fact]
    public void MainForm_DockWidthSeeding_PreservesLoadedWidthsAcrossCollapsedPanelsAndUpdatesOnSplitterMove()
    {
        RunOnSta(() =>
        {
            var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            mainForm.SetDockLeftSizeInit(240);
            mainForm.SetDockRightSizeInit(310);

            Assert.Equal(240, GetPrivateField<int>(mainForm, "dockLeftSizeInit"));
            Assert.Equal(240, GetPrivateField<int>(mainForm, "dockLeftSizeSave"));
            Assert.Equal(310, GetPrivateField<int>(mainForm, "dockRightSizeInit"));
            Assert.Equal(310, GetPrivateField<int>(mainForm, "dockRightSizeSave"));

            mainForm.SetDockLeftSizeInit(-25);
            mainForm.SetDockRightSizeInit(-80);
            Assert.Equal(0, GetPrivateField<int>(mainForm, "dockLeftSizeInit"));
            Assert.Equal(0, GetPrivateField<int>(mainForm, "dockLeftSizeSave"));
            Assert.Equal(0, GetPrivateField<int>(mainForm, "dockRightSizeInit"));
            Assert.Equal(0, GetPrivateField<int>(mainForm, "dockRightSizeSave"));

            mainForm.SetDockLeftSizeInit(240);
            mainForm.SetDockRightSizeInit(310);

            using var hostForm = new Form { Size = new Size(1000, 600) };
            using var splitContainer1 = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1000, 600) };
            using var splitContainer2 = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(800, 600) };
            splitContainer1.Panel2.Controls.Add(splitContainer2);
            hostForm.Controls.Add(splitContainer1);

            SetPrivateField(mainForm, "splitContainer1", splitContainer1);
            SetPrivateField(mainForm, "splitContainer2", splitContainer2);

            splitContainer1.Panel1Collapsed = true;
            splitContainer2.Panel2Collapsed = true;
            hostForm.Show();

            // Collapsed panels must not overwrite seeded dock widths with 0.
            mainForm.SaveDockPanelDistances(splitContainer1, new SplitterEventArgs(0, 0, 0, 0));
            Assert.Equal(240, GetPrivateField<int>(mainForm, "dockLeftSizeSave"));
            Assert.Equal(310, GetPrivateField<int>(mainForm, "dockRightSizeSave"));

            // Expanding panels and moving splitters updates the saved widths.
            splitContainer1.Panel1Collapsed = false;
            splitContainer2.Panel2Collapsed = false;
            splitContainer1.SplitterDistance = 260;
            splitContainer2.SplitterDistance = 420;
            hostForm.PerformLayout();

            int expectedLeft = splitContainer1.SplitterDistance;
            int expectedRight = splitContainer2.Panel2.Width;
            Assert.True(expectedLeft > 0);
            Assert.True(expectedRight > 0);

            mainForm.SaveDockPanelDistances(splitContainer1, new SplitterEventArgs(0, 0, 0, 0));
            Assert.Equal(expectedLeft, GetPrivateField<int>(mainForm, "dockLeftSizeSave"));
            Assert.Equal(expectedRight, GetPrivateField<int>(mainForm, "dockRightSizeSave"));
        });
    }

    [Fact]
    public void MainForm_InitAdvancedDocking_ClearsTabDragStateOnMouseUpCaptureLossAndNonLeftMove()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form { Size = new Size(800, 600) };
            using var splitContainer1 = new SplitContainer();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl { Dock = DockStyle.Fill };
            using var renderPanel = new Panel();

            hostForm.Controls.Add(tabControlRight);
            hostForm.Show();

            var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            SetPrivateField(mainForm, "splitContainer1", splitContainer1);
            SetPrivateField(mainForm, "splitContainer2", splitContainer2);
            SetPrivateField(mainForm, "tabControlRight", tabControlRight);
            SetPrivateField(mainForm, "renderPanel", renderPanel);

            mainForm.InitAdvancedDocking();

            MethodInfo onMouseDown = typeof(Control).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic)!;
            MethodInfo onMouseUp = typeof(Control).GetMethod("OnMouseUp", BindingFlags.Instance | BindingFlags.NonPublic)!;
            MethodInfo onMouseCaptureChanged = typeof(Control).GetMethod("OnMouseCaptureChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
            MethodInfo onMouseMove = typeof(Control).GetMethod("OnMouseMove", BindingFlags.Instance | BindingFlags.NonPublic)!;

            // MouseUp clears active drag state.
            onMouseDown.Invoke(tabControlRight, [new MouseEventArgs(MouseButtons.Left, 1, 12, 14, 0)]);
            Assert.True(GetPrivateField<bool>(mainForm, "isDraggingTab"));
            Assert.Equal(new Point(12, 14), GetPrivateField<Point>(mainForm, "dragStartPoint"));
            Assert.NotEqual(Rectangle.Empty, GetPrivateField<Rectangle>(mainForm, "initialDragRectangle"));

            onMouseUp.Invoke(tabControlRight, [new MouseEventArgs(MouseButtons.Left, 1, 12, 14, 0)]);
            Assert.False(GetPrivateField<bool>(mainForm, "isDraggingTab"));
            Assert.Equal(Point.Empty, GetPrivateField<Point>(mainForm, "dragStartPoint"));
            Assert.Equal(Rectangle.Empty, GetPrivateField<Rectangle>(mainForm, "initialDragRectangle"));

            // MouseCaptureChanged clears active drag state.
            onMouseDown.Invoke(tabControlRight, [new MouseEventArgs(MouseButtons.Left, 1, 16, 18, 0)]);
            Assert.True(GetPrivateField<bool>(mainForm, "isDraggingTab"));

            onMouseCaptureChanged.Invoke(tabControlRight, [EventArgs.Empty]);
            Assert.False(GetPrivateField<bool>(mainForm, "isDraggingTab"));
            Assert.Equal(Point.Empty, GetPrivateField<Point>(mainForm, "dragStartPoint"));
            Assert.Equal(Rectangle.Empty, GetPrivateField<Rectangle>(mainForm, "initialDragRectangle"));

            // Non-left MouseMove clears stale drag state.
            onMouseDown.Invoke(tabControlRight, [new MouseEventArgs(MouseButtons.Left, 1, 20, 22, 0)]);
            Assert.True(GetPrivateField<bool>(mainForm, "isDraggingTab"));

            onMouseMove.Invoke(tabControlRight, [new MouseEventArgs(MouseButtons.None, 0, 25, 25, 0)]);
            Assert.False(GetPrivateField<bool>(mainForm, "isDraggingTab"));
            Assert.Equal(Point.Empty, GetPrivateField<Point>(mainForm, "dragStartPoint"));
            Assert.Equal(Rectangle.Empty, GetPrivateField<Rectangle>(mainForm, "initialDragRectangle"));
        });
    }

    [Fact]
    public void MainForm_TryGetDockedEditor_AndUndockEditor_NoOpSafelyOnInvalidTabs()
    {
        RunOnSta(() =>
        {
            Assert.False(MainForm.TryGetDockedEditor(null, 0, out _, out _));

            var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            mainForm.UndockEditor(0); // null tabControlRight must no-op

            using var hostForm = new Form { Size = new Size(600, 300) };
            using var tabControl = new TabControl { Dock = DockStyle.Fill };
            hostForm.Controls.Add(tabControl);

            var emptyPage = new TabPage("Empty");
            var nonEditorPage = new TabPage("NonEditor");
            nonEditorPage.Controls.Add(new Panel());

            var disposedEditor = new TestDockedInternalEditor(new DynaEnemyIN2Rat("disposed_dock_test", SharpDX.Vector3.Zero)) { TopLevel = false };
            var disposedPage = new TabPage("DisposedEditor");
            disposedPage.Controls.Add(disposedEditor);

            var liveEditor = new TestDockedInternalEditor(new DynaEnemyIN2Rat("live_dock_test", SharpDX.Vector3.Zero)) { TopLevel = false };
            var livePage = new TabPage("LiveEditor");
            livePage.Controls.Add(liveEditor);

            tabControl.TabPages.Add(emptyPage);
            tabControl.TabPages.Add(nonEditorPage);
            tabControl.TabPages.Add(disposedPage);
            tabControl.TabPages.Add(livePage);

            try
            {
                disposedEditor.Dispose();

                Assert.False(MainForm.TryGetDockedEditor(tabControl, -1, out _, out _));
                Assert.False(MainForm.TryGetDockedEditor(tabControl, tabControl.TabPages.Count, out _, out _));
                Assert.False(MainForm.TryGetDockedEditor(tabControl, 0, out _, out _));
                Assert.False(MainForm.TryGetDockedEditor(tabControl, 1, out _, out _));
                Assert.False(MainForm.TryGetDockedEditor(tabControl, 2, out _, out _));

                Assert.True(MainForm.TryGetDockedEditor(tabControl, 3, out TabPage resolvedPage, out InternalEditor resolvedEditor));
                Assert.Same(livePage, resolvedPage);
                Assert.Same(liveEditor, resolvedEditor);

                SetPrivateField(mainForm, "tabControlRight", tabControl);
                mainForm.UndockEditor(-1);
                mainForm.UndockEditor(99);
                mainForm.UndockEditor(0);
                mainForm.UndockEditor(1);
                mainForm.UndockEditor(2);
                Assert.Equal(4, tabControl.TabPages.Count);

                tabControl.Dispose();
                Assert.False(MainForm.TryGetDockedEditor(tabControl, 3, out _, out _));
                mainForm.UndockEditor(3);
            }
            finally
            {
                if (!disposedEditor.IsDisposed)
                    disposedEditor.Dispose();
                if (!liveEditor.IsDisposed)
                    liveEditor.Dispose();
            }
        });
    }

    [Fact]
    public void MainForm_UndockEditor_RestoresTabAndKeepsTabPageAliveWhenShowThrows()
    {
        RunOnSta(() =>
        {
            var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            using var hostForm = new Form { Size = new Size(600, 300) };
            using var tabControl = new TabControl { Dock = DockStyle.Fill };
            hostForm.Controls.Add(tabControl);

            var failingEditor = new TestDockedInternalEditor(new DynaEnemyIN2Rat("failing_show_test", SharpDX.Vector3.Zero))
            {
                TopLevel = false,
                FormBorderStyle = FormBorderStyle.None,
                Dock = DockStyle.Fill,
                IsDocked = true,
                ThrowOnShow = true,
            };
            var page = new TabPage("FailingEditor");
            page.Controls.Add(failingEditor);
            tabControl.TabPages.Add(page);

            SetPrivateField(mainForm, "tabControlRight", tabControl);

            try
            {
                mainForm.UndockEditor(0);

                Assert.False(page.IsDisposed);
                Assert.Single(tabControl.TabPages);
                Assert.Same(page, tabControl.TabPages[0]);
                Assert.Same(page, tabControl.SelectedTab);
                Assert.False(failingEditor.TopLevel);
                Assert.Equal(FormBorderStyle.None, failingEditor.FormBorderStyle);
                Assert.Equal(DockStyle.Fill, failingEditor.Dock);
                Assert.True(failingEditor.IsDocked);
                Assert.True(page.Controls.Contains(failingEditor));
            }
            finally
            {
                if (!failingEditor.IsDisposed)
                    failingEditor.Dispose();
            }
        });
    }

    [Fact]
    public void MainForm_AssetListDocking_AndPanelLeft_NoOpSafelyWhenControlsAreNullOrNotLive()
    {
        var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));

        Assert.Null(mainForm.PanelLeft);

        // Must no-op safely when splitContainer1 / PanelLeft are null.
        mainForm.DockAssetList();
        mainForm.UndockAssetList();
        mainForm.RefreshAssetListDock();
    }

    [Fact]
    public void ArchiveEditor_DockingAndVisibilityGuards_NoOpSafelyWhenMainFormControlsAndMenuItemsAreNull()
    {
        MainForm previousMainForm = Program.MainForm;
        try
        {
            Program.MainForm = null;
            var editor = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
            var teardown = new ArchiveEditorTeardownCoordinator(
                hasActiveOperation: () => false,
                cancelOperations: () => { },
                cancelAndDrainAsync: _ => System.Threading.Tasks.Task.CompletedTask,
                disposeUiResources: () => { },
                disposeArchiveAndSubscriptions: _ => { },
                disposeCoordinators: () => { },
                tryPostToUiThread: _ => false,
                onDeferredArchiveDisposalSkipped: () => { },
                unregisterArchiveSubscriptions: () => { });
            teardown.BeginClosing();
            SetPrivateField(editor, "teardownCoordinator", teardown);

            // Null controls, null menu items, and null MainForm must not throw.
            editor.SetTargetedOn();
            editor.MoveAssetListToControl(null);
            editor.AssetListDocked = true;
            editor.MoveAssetListBack(null);
            Assert.False(editor.AssetListDocked);

            editor.AssetListDocked = true;
            editor.DisposeEditorUiResources();
            Assert.False(editor.AssetListDocked);
        }
        finally
        {
            Program.MainForm = previousMainForm;
        }
    }

    [Fact]
    public void MainForm_TabControlMiddleClick_NoOpsOnInvalidTabsAndClosesLiveEditorRespectingCancellation()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form { Size = new Size(600, 300) };
            using var tabControl = new TabControl { Dock = DockStyle.Fill };
            hostForm.Controls.Add(tabControl);

            var emptyPage = new TabPage("Empty");
            var nonEditorPage = new TabPage("NonEditor");
            nonEditorPage.Controls.Add(new Panel());

            var disposedEditor = new TestDockedInternalEditor(new DynaEnemyIN2Rat("disposed_click_test", SharpDX.Vector3.Zero)) { TopLevel = false };
            var disposedPage = new TabPage("DisposedEditor");
            disposedPage.Controls.Add(disposedEditor);

            var liveEditor = new TestDockedInternalEditor(new DynaEnemyIN2Rat("live_click_test", SharpDX.Vector3.Zero))
            {
                TopLevel = false,
                CancelClose = true,
            };
            var livePage = new TabPage("LiveEditor");
            livePage.Controls.Add(liveEditor);

            tabControl.TabPages.Add(emptyPage);
            tabControl.TabPages.Add(nonEditorPage);
            tabControl.TabPages.Add(disposedPage);
            tabControl.TabPages.Add(livePage);

            var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            MethodInfo mouseClick = typeof(MainForm).GetMethod("tabControl1_MouseClick", BindingFlags.Instance | BindingFlags.NonPublic)!;

            try
            {
                tabControl.SelectedTab = livePage;
                hostForm.Show();
                liveEditor.Show();
                Assert.True(liveEditor.IsHandleCreated);
                disposedEditor.Dispose();

                // Non-TabControl sender must no-op cleanly.
                using var nonTabControl = new Panel();
                mouseClick.Invoke(mainForm, [nonTabControl, new MouseEventArgs(MouseButtons.Middle, 1, 5, 5, 0)]);

                // Empty, non-editor, and disposed-editor tabs must no-op cleanly.
                for (int i = 0; i < 3; i++)
                {
                    Rectangle rect = tabControl.GetTabRect(i);
                    Point center = new Point(rect.Left + (rect.Width / 2), rect.Top + (rect.Height / 2));
                    mouseClick.Invoke(mainForm, [tabControl, new MouseEventArgs(MouseButtons.Middle, 1, center.X, center.Y, 0)]);
                }

                // Live editor middle-click calls Close() and preserves user-initiated FormClosing cancellation.
                Rectangle liveRect = tabControl.GetTabRect(3);
                Point liveCenter = new Point(liveRect.Left + (liveRect.Width / 2), liveRect.Top + (liveRect.Height / 2));
                mouseClick.Invoke(mainForm, [tabControl, new MouseEventArgs(MouseButtons.Middle, 1, liveCenter.X, liveCenter.Y, 0)]);

                Assert.Equal(1, liveEditor.CloseAttempts);
                Assert.False(liveEditor.IsDisposed);

                // Allowing close succeeds cleanly.
                liveEditor.CancelClose = false;
                mouseClick.Invoke(mainForm, [tabControl, new MouseEventArgs(MouseButtons.Middle, 1, liveCenter.X, liveCenter.Y, 0)]);

                Assert.Equal(2, liveEditor.CloseAttempts);
                Assert.True(liveEditor.IsDisposed);

                // Disposed TabControl sender must no-op cleanly.
                tabControl.Dispose();
                mouseClick.Invoke(mainForm, [tabControl, new MouseEventArgs(MouseButtons.Middle, 1, liveCenter.X, liveCenter.Y, 0)]);
            }
            finally
            {
                if (!disposedEditor.IsDisposed)
                    disposedEditor.Dispose();
                if (!liveEditor.IsDisposed)
                    liveEditor.Dispose();
            }
        });
    }

    [Fact]
    public void MainForm_TrySaveProject_UpdatesCurrentPathAndWritesJsonOnSuccess()
    {
        string currentPath = @"C:\projects\initial.json";
        string createdDirectory = null;
        string writtenPath = null;
        string writtenContent = null;
        int onSavedCalls = 0;
        int onErrorCalls = 0;

        bool savedExplicit = MainForm.TrySaveProject(
            requestedPath: @"C:\projects\sub\saved.json",
            defaultProjectPath: @"C:\projects\default.json",
            ref currentPath,
            captureProject: () => new ProjectJson(),
            writeAllText: (path, content) =>
            {
                writtenPath = path;
                writtenContent = content;
            },
            createDirectory: dir => createdDirectory = dir,
            onSaved: () => onSavedCalls++,
            onError: (_, _) => onErrorCalls++);

        Assert.True(savedExplicit);
        Assert.Equal(@"C:\projects\sub\saved.json", currentPath);
        Assert.Equal(@"C:\projects\sub\saved.json", writtenPath);
        Assert.Equal(Path.GetDirectoryName(@"C:\projects\sub\saved.json"), createdDirectory);
        Assert.False(string.IsNullOrWhiteSpace(writtenContent));
        Assert.Equal(1, onSavedCalls);
        Assert.Equal(0, onErrorCalls);

        bool savedDefault = MainForm.TrySaveProject(
            requestedPath: "   ",
            defaultProjectPath: @"C:\projects\default.json",
            ref currentPath,
            captureProject: () => new ProjectJson(),
            writeAllText: (path, _) => writtenPath = path,
            createDirectory: _ => { },
            onSaved: () => onSavedCalls++,
            onError: (_, _) => onErrorCalls++);

        Assert.True(savedDefault);
        Assert.Equal(@"C:\projects\default.json", currentPath);
        Assert.Equal(@"C:\projects\default.json", writtenPath);
        Assert.Equal(2, onSavedCalls);
        Assert.Equal(0, onErrorCalls);
    }

    [Fact]
    public void MainForm_TrySaveProject_PreservesCurrentPathAndReportsPersistenceErrorsOnFailure()
    {
        string currentPath = @"C:\projects\existing.json";
        int onSavedCalls = 0;
        string errorPath = null;
        Exception capturedException = null;

        bool savedIoFailure = MainForm.TrySaveProject(
            requestedPath: @"C:\projects\readonly.json",
            defaultProjectPath: @"C:\projects\default.json",
            ref currentPath,
            captureProject: () => new ProjectJson(),
            writeAllText: (_, _) => throw new IOException("Disk full"),
            createDirectory: _ => { },
            onSaved: () => onSavedCalls++,
            onError: (path, ex) =>
            {
                errorPath = path;
                capturedException = ex;
            });

        Assert.False(savedIoFailure);
        Assert.Equal(@"C:\projects\existing.json", currentPath);
        Assert.Equal(0, onSavedCalls);
        Assert.Equal(@"C:\projects\readonly.json", errorPath);
        Assert.IsType<IOException>(capturedException);

        bool savedAccessFailure = MainForm.TrySaveProject(
            requestedPath: "",
            defaultProjectPath: @"C:\projects\default.json",
            ref currentPath,
            captureProject: () => new ProjectJson(),
            writeAllText: (_, _) => throw new UnauthorizedAccessException("Access denied"),
            createDirectory: _ => { },
            onSaved: () => onSavedCalls++,
            onError: (path, ex) =>
            {
                errorPath = path;
                capturedException = ex;
            });

        Assert.False(savedAccessFailure);
        Assert.Equal(@"C:\projects\existing.json", currentPath);
        Assert.Equal(0, onSavedCalls);
        Assert.Equal(@"C:\projects\default.json", errorPath);
        Assert.IsType<UnauthorizedAccessException>(capturedException);

        var logged = new List<string>();
        bool settingsSaved = false;
        MainForm.PersistShutdownState(
            autoSaveProject: true,
            saveProject: () =>
            {
                currentPath = MainForm.SaveProjectToPath(
                    @"C:\projects\shutdown_fail.json",
                    @"C:\projects\default.json",
                    () => new ProjectJson(),
                    writeAllText: (_, _) => throw new IOException("Read-only"),
                    createDirectory: _ => { });
            },
            saveSettings: () => settingsSaved = true,
            saveNameRepository: () => { },
            logError: logged.Add);

        Assert.Equal(@"C:\projects\existing.json", currentPath);
        Assert.True(settingsSaved);
        Assert.Single(logged);
        Assert.Contains("save project", logged[0]);
        Assert.Contains("Read-only", logged[0]);
    }

    [Fact]
    public void MainForm_DisplayMenuToggles_GuardAgainstUnavailableRendererAndDevice()
    {
        RunOnSta(() =>
        {
            var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            using var backfaceItem = new ToolStripMenuItem("Backface Culling") { Checked = false };
            using var wireframeItem = new ToolStripMenuItem("Wireframe") { Checked = false };
            using var wireframeButton = new ToolStripButton("Wireframe") { Checked = false };
            using var texturesItem = new ToolStripMenuItem("Textures") { Checked = true, CheckOnClick = true };

            SetPrivateField(mainForm, "backfaceCullingToolStripMenuItem", backfaceItem);
            SetPrivateField(mainForm, "wireframeToolStripMenuItem", wireframeItem);
            SetPrivateField(mainForm, "toolStripButtonWireframe", wireframeButton);
            SetPrivateField(mainForm, "texturesToolStripMenuItem", texturesItem);

            MethodInfo backfaceClick = typeof(MainForm).GetMethod("backfaceCullingToolStripMenuItem_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            MethodInfo wireframeClick = typeof(MainForm).GetMethod("wireframeToolStripMenuItem_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            MethodInfo texturesClick = typeof(MainForm).GetMethod("texturesToolStripMenuItem_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            texturesItem.Click += (sender, args) => texturesClick.Invoke(mainForm, [sender, args]);

            FieldInfo rendererField = typeof(MainForm).GetField("<renderer>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;
            FieldInfo disposedField = typeof(SharpRenderer).GetField("disposed", BindingFlags.Instance | BindingFlags.NonPublic)!;
            FieldInfo recoveryField = typeof(SharpRenderer).GetField("_recoveryState", BindingFlags.Instance | BindingFlags.NonPublic)!;

            var nullDeviceRenderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
            recoveryField.SetValue(nullDeviceRenderer, DeviceRecoverySnapshot.Active);

            var lostDeviceRenderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
            lostDeviceRenderer.device = (SharpDevice)RuntimeHelpers.GetUninitializedObject(typeof(SharpDevice));
            recoveryField.SetValue(lostDeviceRenderer, new DeviceRecoverySnapshot(DeviceRecoveryState.Recovering, DxgiDeviceLossKind.DeviceRemoved, 1, 5, 1000));

            var disposedRenderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
            disposedRenderer.device = (SharpDevice)RuntimeHelpers.GetUninitializedObject(typeof(SharpDevice));
            recoveryField.SetValue(disposedRenderer, DeviceRecoverySnapshot.Active);
            disposedField.SetValue(disposedRenderer, true);

            SharpRenderer[] unavailableRenderers = [null, nullDeviceRenderer, lostDeviceRenderer, disposedRenderer];
            foreach (SharpRenderer unavailable in unavailableRenderers)
            {
                rendererField.SetValue(mainForm, unavailable);
                Assert.False(mainForm.IsRendererDeviceReady);

                backfaceClick.Invoke(mainForm, [backfaceItem, EventArgs.Empty]);
                Assert.False(backfaceItem.Checked);

                wireframeClick.Invoke(mainForm, [wireframeItem, EventArgs.Empty]);
                Assert.False(wireframeItem.Checked);
                Assert.False(wireframeButton.Checked);

                texturesItem.Checked = true;
                texturesItem.PerformClick();
                Assert.True(texturesItem.Checked);

                texturesItem.Checked = false;
                texturesItem.PerformClick();
                Assert.False(texturesItem.Checked);
            }

            var readyRenderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
            readyRenderer.device = (SharpDevice)RuntimeHelpers.GetUninitializedObject(typeof(SharpDevice));
            recoveryField.SetValue(readyRenderer, DeviceRecoverySnapshot.Active);
            rendererField.SetValue(mainForm, readyRenderer);
            Assert.True(mainForm.IsRendererDeviceReady);
        });
    }

    [Fact]
    public void AssetIDGenerator_FormatAssetIds_HandlesNullEmptyAndMultipleLines()
    {
        Assert.Equal(string.Empty, AssetIDGenerator.FormatAssetIds(null));
        Assert.Equal(string.Empty, AssetIDGenerator.FormatAssetIds(Array.Empty<string>()));

        string[] lines = ["hb01", null, "", "PLAYER"];
        string expected =
            BKDRHash.Calculate("hb01").ToString("X8") + "\r\n" +
            BKDRHash.Calculate("").ToString("X8") + "\r\n" +
            BKDRHash.Calculate("").ToString("X8") + "\r\n" +
            BKDRHash.Calculate("PLAYER").ToString("X8") + "\r\n";

        Assert.Equal(expected, AssetIDGenerator.FormatAssetIds(lines));
    }

    [Fact]
    public void MainForm_ArchiveEditorMenuTracking_RegistersRenamesRemovesAndIgnoresUnknownEditors()
    {
        RunOnSta(() =>
        {
            var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            using var archiveMenu = new ToolStripMenuItem("Archive Editor");
            using var prefix1 = new ToolStripMenuItem("New");
            using var prefix2 = new ToolStripSeparator();
            archiveMenu.DropDownItems.Add(prefix1);
            archiveMenu.DropDownItems.Add(prefix2);
            SetPrivateField(mainForm, "archiveEditorToolStripMenuItem", archiveMenu);

            var editor1 = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
            var editor2 = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));
            var unknownEditor = (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));

            bool item1Disposed = false;
            bool item2Disposed = false;
            ToolStripMenuItem item1 = mainForm.RegisterArchiveEditorMenuItem(editor1, "hb01.hip");
            item1.Disposed += (_, _) => item1Disposed = true;
            ToolStripMenuItem item2 = mainForm.RegisterArchiveEditorMenuItem(editor2, "hb02.hip");
            item2.Disposed += (_, _) => item2Disposed = true;

            Assert.Equal(4, archiveMenu.DropDownItems.Count);
            Assert.Same(item1, archiveMenu.DropDownItems[2]);
            Assert.Same(item2, archiveMenu.DropDownItems[3]);

            Assert.True(mainForm.RenameArchiveEditorMenuItem(editor1, "hb01_renamed.hip"));
            Assert.Equal("hb01_renamed.hip", item1.Text);
            Assert.Equal("hb02.hip", item2.Text);
            Assert.Equal("New", prefix1.Text);

            Assert.False(mainForm.RenameArchiveEditorMenuItem(unknownEditor, "ignored.hip"));
            Assert.False(mainForm.RenameArchiveEditorMenuItem(null, "ignored.hip"));

            Assert.True(mainForm.RemoveArchiveEditorMenuItem(editor1));
            Assert.True(item1Disposed);
            Assert.False(archiveMenu.DropDownItems.Contains(item1));
            Assert.Equal(3, archiveMenu.DropDownItems.Count);
            Assert.Same(item2, archiveMenu.DropDownItems[2]);
            Assert.False(item2Disposed);

            Assert.False(mainForm.RemoveArchiveEditorMenuItem(editor1));
            Assert.False(mainForm.RemoveArchiveEditorMenuItem(unknownEditor));
            Assert.False(mainForm.RemoveArchiveEditorMenuItem(null));

            Assert.True(mainForm.RemoveArchiveEditorMenuItem(editor2));
            Assert.True(item2Disposed);
            Assert.Equal(2, archiveMenu.DropDownItems.Count);
            Assert.Same(prefix1, archiveMenu.DropDownItems[0]);
            Assert.Same(prefix2, archiveMenu.DropDownItems[1]);
        });
    }

    [Theory]
    [InlineData(-1, 5, false)]
    [InlineData(-10, 0, false)]
    [InlineData(0, 0, false)]
    [InlineData(5, 5, false)]
    [InlineData(6, 5, false)]
    [InlineData(0, 5, true)]
    [InlineData(4, 5, true)]
    public void ViewControls_IsValidCaptureRowIndex_EnforcesBounds(int capturingRow, int rowCount, bool expected)
    {
        Assert.Equal(expected, ViewControls.IsValidCaptureRowIndex(capturingRow, rowCount));
    }

    [Fact]
    public void ViewControls_TryGetCapturableAction_GuardsBoundsNullActionsPresetsAndFilterShrink()
    {
        var rows = new List<ViewControls.ShortcutInfo>
        {
            new("W / A / S / D", "Move camera", "Camera"),
            new("Copy selected assets", "Selection", KeyboardAction.Copy),
            new("Preset action", "Tools", KeyboardAction.SaveAllOpenHIPs) { IsPreset = true },
            null,
        };

        // Out-of-bounds and negative indexes must fail without invoking row lookup.
        bool lookupCalled = false;
        Assert.False(ViewControls.TryGetCapturableAction(-1, rows.Count, _ => { lookupCalled = true; return null; }, out _));
        Assert.False(ViewControls.TryGetCapturableAction(rows.Count, rows.Count, _ => { lookupCalled = true; return null; }, out _));
        Assert.False(ViewControls.TryGetCapturableAction(0, 0, _ => { lookupCalled = true; return null; }, out _));
        Assert.False(lookupCalled);

        // Null lookup delegate must fail safely.
        Assert.False(ViewControls.TryGetCapturableAction(1, rows.Count, null, out _));

        // Shortcut without EditorAction, preset shortcut, and null row item must all be rejected.
        Assert.False(ViewControls.TryGetCapturableAction(0, rows.Count, i => rows[i], out _));
        Assert.False(ViewControls.TryGetCapturableAction(2, rows.Count, i => rows[i], out _));
        Assert.False(ViewControls.TryGetCapturableAction(3, rows.Count, i => rows[i], out _));

        // Editable shortcut succeeds and returns the expected action.
        Assert.True(ViewControls.TryGetCapturableAction(1, rows.Count, i => rows[i], out KeyboardAction action));
        Assert.Equal(KeyboardAction.Copy, action);

        // Simulating a search filter shrink invalidates the previously valid capture row index.
        var filteredRows = new List<ViewControls.ShortcutInfo> { rows[0] };
        Assert.False(ViewControls.TryGetCapturableAction(1, filteredRows.Count, i => filteredRows[i], out _));
    }

    [Fact]
    public void ViewConfig_TryApplyFieldOfViewChange_ClampsWithoutReentrancyAndRestoresFlag()
    {
        bool isUpdating = false;
        decimal controlValue = 0m;
        int controlWrites = 0;
        int reentrantCallsBlocked = 0;
        float? appliedRadians = null;

        bool applied = ViewConfig.TryApplyFieldOfViewChange(
            controlValue,
            () => isUpdating,
            updating => isUpdating = updating,
            clamped =>
            {
                controlWrites++;
                Assert.True(isUpdating);
                controlValue = clamped;

                // Simulate WinForms re-firing NumericFOV_ValueChanged during NumericFOV.Value = 1.
                bool reentered = ViewConfig.TryApplyFieldOfViewChange(
                    controlValue,
                    () => isUpdating,
                    updating => isUpdating = updating,
                    _ => throw new InvalidOperationException("Re-entrant clamp write should not occur."),
                    _ => throw new InvalidOperationException("Re-entrant camera write should not occur."));
                if (!reentered)
                    reentrantCallsBlocked++;
            },
            radians => appliedRadians = radians);

        Assert.True(applied);
        Assert.False(isUpdating);
        Assert.Equal(1m, controlValue);
        Assert.Equal(1, controlWrites);
        Assert.Equal(1, reentrantCallsBlocked);
        Assert.NotNull(appliedRadians);
        Assert.Equal(SharpDX.MathUtil.DegreesToRadians(1f), appliedRadians.Value, precision: 5);

        // When ProgramIsUpdatingValues is already true, handler must no-op.
        isUpdating = true;
        appliedRadians = null;
        bool skipped = ViewConfig.TryApplyFieldOfViewChange(
            0m,
            () => isUpdating,
            updating => isUpdating = updating,
            _ => throw new InvalidOperationException("Should not clamp while updating."),
            radians => appliedRadians = radians);
        Assert.False(skipped);
        Assert.True(isUpdating);
        Assert.Null(appliedRadians);

        // Valid FOV >= 1 skips clamping and updates camera directly.
        isUpdating = false;
        controlWrites = 0;
        bool directApplied = ViewConfig.TryApplyFieldOfViewChange(
            60m,
            () => isUpdating,
            updating => isUpdating = updating,
            _ => controlWrites++,
            radians => appliedRadians = radians);
        Assert.True(directApplied);
        Assert.Equal(0, controlWrites);
        Assert.Equal(SharpDX.MathUtil.DegreesToRadians(60f), appliedRadians!.Value, precision: 5);

        // Even if setting the control value throws, the finally block must restore ProgramIsUpdatingValues.
        isUpdating = false;
        Assert.Throws<InvalidOperationException>(() =>
            ViewConfig.TryApplyFieldOfViewChange(
                -5m,
                () => isUpdating,
                updating => isUpdating = updating,
                _ => throw new InvalidOperationException("Simulated control error"),
                _ => { }));
        Assert.False(isUpdating);
    }

    [Fact]
    public void MainForm_TryRunOsAction_ContainsExpectedOsExceptionsAndPropagatesUnexpectedOnes()
    {
        Assert.False(MainForm.TryRunOsAction(null));

        int calls = 0;
        Exception reported = null;
        Assert.True(MainForm.TryRunOsAction(() => calls++, ex => reported = ex));
        Assert.Equal(1, calls);
        Assert.Null(reported);

        Exception[] handledExceptions =
        [
            new UnauthorizedAccessException("Registry write denied"),
            new SecurityException("Security policy blocked registry access"),
            new Win32Exception(5, "No shell handler"),
            new IOException("File association I/O error"),
        ];

        foreach (Exception expected in handledExceptions)
        {
            Assert.True(MainForm.IsOsInvocationException(expected));
            reported = null;
            bool succeeded = MainForm.TryRunOsAction(() => throw expected, ex => reported = ex);
            Assert.False(succeeded);
            Assert.Same(expected, reported);
        }

        Assert.False(MainForm.IsOsInvocationException(new InvalidOperationException("Bug")));
        Assert.Throws<InvalidOperationException>(() =>
            MainForm.TryRunOsAction(() => throw new InvalidOperationException("Bug")));
    }

    [Fact]
    public void MainForm_CloseTab_NoOpsSafelyWhenEditorOrTabControlIsNullOrDisposed()
    {
        RunOnSta(() =>
        {
            var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            using var editor = new TestDockedInternalEditor(new DynaEnemyIN2Rat("close_tab_guard_test", SharpDX.Vector3.Zero)) { TopLevel = false };

            // Null tabControlRight and null editor must no-op cleanly.
            mainForm.CloseTab(null);
            mainForm.CloseTab(editor);

            // Disposed tabControlRight must no-op cleanly without ObjectDisposedException.
            var tabControl = new TabControl();
            SetPrivateField(mainForm, "tabControlRight", tabControl);
            tabControl.Dispose();
            mainForm.CloseTab(editor);
        });
    }

    [Theory]
    [InlineData(CloseReason.UserClosing, true, true)]
    [InlineData(CloseReason.UserClosing, false, false)]
    [InlineData(CloseReason.ApplicationExitCall, true, false)]
    [InlineData(CloseReason.TaskManagerClosing, true, false)]
    [InlineData(CloseReason.WindowsShutDown, true, false)]
    [InlineData(CloseReason.FormOwnerClosing, true, false)]
    [InlineData(CloseReason.MdiFormClosing, true, false)]
    [InlineData(CloseReason.None, true, false)]
    public void OwnerFocusForm_ShouldHideOnClose_OnlyHidesOnUserClosingWhenEnabled(
        CloseReason closeReason,
        bool hideOnUserClose,
        bool expected)
    {
        Assert.Equal(expected, OwnerFocusForm.ShouldHideOnClose(closeReason, hideOnUserClose));
    }

    [Fact]
    public void ModelessDialogs_UseOwnerFocusFormCentralizedOnFormClosingPolicy()
    {
        Type[] migratedDialogs =
        [
            typeof(UserTemplateManager),
            typeof(AssetIDGenerator),
            typeof(ScrollableMessageBox),
            typeof(ViewConfig),
            typeof(AboutBox),
            typeof(ConnectMarkers),
            typeof(ViewControls),
        ];

        foreach (Type dialogType in migratedDialogs)
        {
            MethodInfo onFormClosing = dialogType.GetMethod("OnFormClosing", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(onFormClosing);
            Assert.Equal(typeof(OwnerFocusForm), onFormClosing.DeclaringType);
        }

        var defaultForm = (OwnerFocusForm)RuntimeHelpers.GetUninitializedObject(typeof(OwnerFocusForm));
        PropertyInfo hideProp = typeof(OwnerFocusForm).GetProperty("HideOnUserClose", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.False((bool)hideProp.GetValue(defaultForm)!);
    }

    [Fact]
    public void UserTemplateManager_TryCopyTemplateText_HandlesSuccessInvalidInputAndClipboardExceptions()
    {
        string copied = null;
        Assert.True(UserTemplateManager.TryCopyTemplateText("{\"template\":1}", text => copied = text, out string error));
        Assert.Equal("{\"template\":1}", copied);
        Assert.Null(error);

        Assert.False(UserTemplateManager.TryCopyTemplateText(null, _ => throw new InvalidOperationException("Should not run"), out error));
        Assert.Null(error);
        Assert.False(UserTemplateManager.TryCopyTemplateText(string.Empty, _ => throw new InvalidOperationException("Should not run"), out error));
        Assert.Null(error);
        Assert.False(UserTemplateManager.TryCopyTemplateText("text", null, out error));
        Assert.Null(error);

        Assert.False(UserTemplateManager.TryCopyTemplateText(
            "text",
            _ => throw new ExternalException("Clipboard locked"),
            out error));
        Assert.Equal("Clipboard locked", error);

        Assert.False(UserTemplateManager.TryCopyTemplateText(
            "text",
            _ => throw new ThreadStateException("STA required"),
            out error));
        Assert.Equal("STA required", error);
    }

    [Fact]
    public void MainForm_TryExtractDroppedFiles_HandlesNullInvalidPayloadExceptionsAndValidFiles()
    {
        Assert.False(MainForm.TryExtractDroppedFiles(null, out string[] files));
        Assert.Null(files);

        Assert.False(MainForm.TryExtractDroppedFiles(new StubDataObject(fileDropPresent: false, fileDropData: new[] { "a.hip" }), out files));
        Assert.Null(files);

        Assert.False(MainForm.TryExtractDroppedFiles(new StubDataObject(fileDropPresent: true, fileDropData: null), out files));
        Assert.Null(files);

        Assert.False(MainForm.TryExtractDroppedFiles(new StubDataObject(fileDropPresent: true, fileDropData: "not-an-array"), out files));
        Assert.Null(files);

        Assert.False(MainForm.TryExtractDroppedFiles(new StubDataObject(fileDropPresent: true, fileDropData: Array.Empty<string>()), out files));
        Assert.Null(files);

        Assert.False(MainForm.TryExtractDroppedFiles(new StubDataObject(throwOnPresent: new ExternalException("OLE error")), out files));
        Assert.Null(files);

        Assert.False(MainForm.TryExtractDroppedFiles(new StubDataObject(fileDropPresent: true, throwOnGetData: new ExternalException("Clipboard format error")), out files));
        Assert.Null(files);

        string[] expected = [@"C:\levels\hb01.hip", @"C:\levels\hb01.hop"];
        Assert.True(MainForm.TryExtractDroppedFiles(new StubDataObject(fileDropPresent: true, fileDropData: expected), out files));
        Assert.Same(expected, files);
    }

    [Fact]
    public void MainForm_CleanupMainFormSubscriptionsAndWindows_DisposesToolbarAssetTypeChooserIdempotently()
    {
        RunOnSta(() =>
        {
            var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            using var dropDownButton = new ToolStripDropDownButton("Types");
            SetPrivateField(mainForm, "toolStripDropDownButtonShowTypes", dropDownButton);

            MethodInfo setupChooser = typeof(MainForm).GetMethod("SetupToolbarAssetTypeChooser", BindingFlags.Instance | BindingFlags.NonPublic)!;
            setupChooser.Invoke(mainForm, null);

            var chooser = GetPrivateField<ToolbarAssetTypeChooserController>(mainForm, "toolbarAssetTypeChooser");
            Assert.NotNull(chooser);

            var dropDown = chooser.DropDown;
            var host = chooser.ListHost;
            var list = chooser.List;
            var countLabel = chooser.CountLabel;

            Assert.NotNull(dropDown);
            Assert.NotNull(host);
            Assert.NotNull(list);
            Assert.NotNull(countLabel);
            Assert.Same(dropDown, dropDownButton.DropDown);

            mainForm.CleanupMainFormSubscriptionsAndWindows();

            Assert.True(dropDown.IsDisposed);
            Assert.True(host.IsDisposed);
            Assert.True(list.IsDisposed);
            Assert.True(countLabel.IsDisposed);
            Assert.Null(dropDown.OwnerItem);
            Assert.Null(chooser.DropDown);
            Assert.Null(chooser.ListHost);
            Assert.Null(chooser.List);
            Assert.Null(chooser.CountLabel);
            Assert.Null(GetPrivateField<ToolbarAssetTypeChooserController>(mainForm, "toolbarAssetTypeChooser"));

            // Second cleanup call must be idempotent.
            mainForm.CleanupMainFormSubscriptionsAndWindows();
        });
    }

    [Fact]
    public void MainForm_GetShowAboutOnStartup_ReturnsFalseWhenAboutBoxIsNullOrDisposed()
    {
        Assert.False(MainForm.GetShowAboutOnStartup(null));

        var previousAboutBox = Program.AboutBox;
        try
        {
            var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            var target = mainForm.CreateSettingsWorkspaceTarget();

            Program.AboutBox = null;
            Assert.False(target.ShowAboutOnStartup);

            RunOnSta(() =>
            {
                using var aboutBox = new AboutBox();
                Program.AboutBox = aboutBox;
                var checkBox = GetPrivateField<CheckBox>(aboutBox, "checkShowOnStartup");
                checkBox.Checked = true;
                Assert.True(MainForm.GetShowAboutOnStartup(aboutBox));
                Assert.True(target.ShowAboutOnStartup);

                checkBox.Checked = false;
                Assert.False(MainForm.GetShowAboutOnStartup(aboutBox));
                Assert.False(target.ShowAboutOnStartup);

                checkBox.Checked = true;
                aboutBox.Dispose();
                Assert.False(MainForm.GetShowAboutOnStartup(aboutBox));
                Assert.False(target.ShowAboutOnStartup);
            });
        }
        finally
        {
            Program.AboutBox = previousAboutBox;
        }
    }

    [Fact]
    public void MainForm_UpdateUserTemplateComboBox_AndUpdateToolbarUndoButtons_NoOpWhenUnavailable()
    {
        var previousUndoBuffer = Program.UndoBuffer;
        try
        {
            var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            mainForm.UpdateUserTemplateComboBox();

            Program.UndoBuffer = null;
            MethodInfo updateUndoButtons = typeof(MainForm).GetMethod("UpdateToolbarUndoButtons", BindingFlags.Instance | BindingFlags.NonPublic)!;
            updateUndoButtons.Invoke(mainForm, null);
        }
        finally
        {
            Program.UndoBuffer = previousUndoBuffer;
        }
    }

#pragma warning disable WFO1001
    private sealed class StubDataObject : IDataObject
#pragma warning restore WFO1001
    {
        private readonly bool fileDropPresent;
        private readonly object fileDropData;
        private readonly Exception throwOnPresent;
        private readonly Exception throwOnGetData;

        public StubDataObject(
            bool fileDropPresent = false,
            object fileDropData = null,
            Exception throwOnPresent = null,
            Exception throwOnGetData = null)
        {
            this.fileDropPresent = fileDropPresent;
            this.fileDropData = fileDropData;
            this.throwOnPresent = throwOnPresent;
            this.throwOnGetData = throwOnGetData;
        }

        public object GetData(string format, bool autoConvert) => GetData(format);

        public object GetData(string format)
        {
            if (throwOnGetData != null)
                throw throwOnGetData;

            return string.Equals(format, DataFormats.FileDrop, StringComparison.Ordinal) ? fileDropData : null;
        }

        public object GetData(Type format) => null;

        public bool GetDataPresent(string format, bool autoConvert) => GetDataPresent(format);

        public bool GetDataPresent(string format)
        {
            if (throwOnPresent != null)
                throw throwOnPresent;

            return fileDropPresent && string.Equals(format, DataFormats.FileDrop, StringComparison.Ordinal);
        }

        public bool GetDataPresent(Type format) => false;

        public string[] GetFormats(bool autoConvert) => GetFormats();

        public string[] GetFormats() => fileDropPresent ? [DataFormats.FileDrop] : [];

        public void SetData(string format, bool autoConvert, object data) { }
        public void SetData(string format, object data) { }
        public void SetData(Type format, object data) { }
        public void SetData(object data) { }
    }

    private sealed class TestDockedInternalEditor : InternalEditor
    {
        public bool CancelClose;
        public int CloseAttempts;
        public bool ThrowOnShow;

        public TestDockedInternalEditor(Asset asset) : base(asset, archiveEditor: null)
        {
            FormClosing += (_, e) =>
            {
                CloseAttempts++;
                if (CancelClose)
                    e.Cancel = true;
            };
        }

        protected override void SetVisibleCore(bool value)
        {
            if (ThrowOnShow && value && TopLevel)
                throw new InvalidOperationException("Simulated Show failure");

            base.SetVisibleCore(value);
        }
    }

    private static T GetPrivateField<T>(object instance, string fieldName) =>
        (T)instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private static void SetPrivateField(object instance, string fieldName, object value) =>
        instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(instance, value);

    private static void RunOnSta(Action action)
    {
        Exception captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured != null)
            ExceptionDispatchInfo.Capture(captured).Throw();
    }
}
