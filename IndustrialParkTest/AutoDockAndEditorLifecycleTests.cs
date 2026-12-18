using EvilHop.Assets;
using EvilHop.Common;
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
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class AutoDockAndEditorLifecycleTests
{
    private sealed class TestPayloadAsset(EvilHop.Common.AssetType type) : PayloadAsset(type)
    {
    }

    private sealed class ThrowingCloseInternalEditor : InternalEditor
    {
        public bool ThrowOnClose;
        public int CloseCallCount { get; private set; }

        public ThrowingCloseInternalEditor(AssetHost host) : base(host, null)
        {
        }

        public void RaiseDeactivateForTest() => OnDeactivate(EventArgs.Empty);

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            CloseCallCount++;
            if (ThrowOnClose)
                throw new InvalidOperationException("Simulated editor close failure.");

            base.OnFormClosing(e);
        }
    }

    private sealed class CountingReversibleAction(Action onUndo = null, Action onRedo = null) : IReversibleAction
    {
        public int UndoCount { get; private set; }
        public int RedoCount { get; private set; }

        public void Undo()
        {
            UndoCount++;
            onUndo?.Invoke();
        }

        public void Redo()
        {
            RedoCount++;
            onRedo?.Invoke();
        }
    }

    #region Pure auto-dock selection planner tests

    [Fact]
    public void PlanAutoDockedHosts_CapsAtMaxDockedEditors_RetainingTrailingHosts()
    {
        var hosts = Enumerable.Range(1, 50)
            .Select(i => CreateDockableTextHost((uint)(0x81000000 + i), $"TEXT_{i:D2}"))
            .ToList();

        var planned = AssetEditorManager.PlanAutoDockedHosts(hosts);

        Assert.Equal(MainForm.MaxDockedEditors, planned.Count);
        for (int i = 0; i < MainForm.MaxDockedEditors; i++)
            Assert.Same(hosts[50 - MainForm.MaxDockedEditors + i], planned[i]);
    }

    [Fact]
    public void PlanAutoDockedHosts_ExcludesNonDockableAssetsWithoutConsumingSlots()
    {
        var dockable = Enumerable.Range(1, 19)
            .Select(i => CreateDockableTextHost((uint)(0x82000000 + i), $"TEXT_{i:D2}"))
            .ToList();

        var jspInfo = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.JSP) { Id = new AssetId(0x82000099u), Name = "JSP_INFO" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: AssetKind.JspInfo);
        dockable.Add(jspInfo);

        var nonDockable = new List<AssetHost>
        {
            CreateNonDockableHost(0x82100001u, EvilHop.Common.AssetType.Sound, AssetType.Sound, "SND_1"),
            CreateNonDockableHost(0x82100002u, EvilHop.Common.AssetType.StreamingSound, AssetType.StreamingSound, "SNDS_1"),
            CreateNonDockableHost(0x82100003u, EvilHop.Common.AssetType.Model, AssetType.Model, "MODL_1"),
            CreateNonDockableHost(0x82100004u, EvilHop.Common.AssetType.BSP, AssetType.BSP, "BSP_1"),
            CreateNonDockableHost(0x82100005u, EvilHop.Common.AssetType.JSP, AssetType.JSP, "JSP_1"),
            CreateNonDockableHost(0x82100006u, EvilHop.Common.AssetType.Sound, AssetType.Sound, "SND_2"),
            CreateNonDockableHost(0x82100007u, EvilHop.Common.AssetType.StreamingSound, AssetType.StreamingSound, "SNDS_2"),
            CreateNonDockableHost(0x82100008u, EvilHop.Common.AssetType.Model, AssetType.Model, "MODL_2"),
            CreateNonDockableHost(0x82100009u, EvilHop.Common.AssetType.BSP, AssetType.BSP, "BSP_2"),
            CreateNonDockableHost(0x8210000Au, EvilHop.Common.AssetType.JSP, AssetType.JSP, "JSP_2"),
        };

        // Interleave 20 dockable and 10 non-dockable hosts, plus nulls, with non-dockable hosts at the end.
        var mixed = new List<AssetHost>();
        for (int i = 0; i < dockable.Count; i++)
        {
            mixed.Add(dockable[i]);
            if (i < nonDockable.Count)
                mixed.Add(nonDockable[i]);
            if (i == 10)
                mixed.Add(null);
        }
        mixed.Add(nonDockable[0]);
        mixed.Add(nonDockable[4]);

        var planned = AssetEditorManager.PlanAutoDockedHosts(mixed);

        Assert.Equal(MainForm.MaxDockedEditors, planned.Count);
        Assert.All(planned, h => Assert.True(InternalEditor.CanDockAssetEditor(h)));
        Assert.Same(jspInfo, planned[^1]);
        for (int i = 0; i < MainForm.MaxDockedEditors; i++)
            Assert.Same(dockable[dockable.Count - MainForm.MaxDockedEditors + i], planned[i]);
    }

    [Fact]
    public void PlanAutoDockedHosts_DeduplicatesHostsAndUnderlyingAssets_PreservingTrailingOrder()
    {
        var textAsset = new TextAsset { Id = new AssetId(0x83000001u), Name = "SHARED_EVILHOP" };
        var evilHost1 = AssetHost.FromEvilHop(textAsset, GameVersion.BFBB, Platform.GameCube);
        var evilHost2 = AssetHost.FromEvilHop(textAsset, GameVersion.BFBB, Platform.GameCube);

        var legacyAsset = new AssetTRIG("SHARED_LEGACY", Vector3.Zero, AssetTemplate.Box_Trigger);
        var legacyHost1 = AssetHost.FromLegacy(legacyAsset, Platform.GameCube, 0);
        var legacyHost2 = AssetHost.FromLegacy(legacyAsset, Platform.GameCube, 0);

        var distinctHost = CreateDockableTextHost(0x83000003u, "DISTINCT");

        var input = new[] { evilHost1, legacyHost1, distinctHost, evilHost2, distinctHost, legacyHost2 };

        var planned = AssetEditorManager.PlanAutoDockedHosts(input, maxDockedEditors: 15);

        Assert.Equal(3, planned.Count);
        Assert.Same(evilHost2, planned[0]);
        Assert.Same(distinctHost, planned[1]);
        Assert.Same(legacyHost2, planned[2]);

        var capped = AssetEditorManager.PlanAutoDockedHosts(input, maxDockedEditors: 2);
        Assert.Equal(2, capped.Count);
        Assert.Same(distinctHost, capped[0]);
        Assert.Same(legacyHost2, capped[1]);
    }

    [Fact]
    public void PlanAutoDockedHosts_HandlesNullEmptyAndNonPositiveCap()
    {
        var host = CreateDockableTextHost(0x84000001u, "TEXT_1");

        Assert.Empty(AssetEditorManager.PlanAutoDockedHosts(null));
        Assert.Empty(AssetEditorManager.PlanAutoDockedHosts(Array.Empty<AssetHost>()));
        Assert.Empty(AssetEditorManager.PlanAutoDockedHosts([host], maxDockedEditors: 0));
        Assert.Empty(AssetEditorManager.PlanAutoDockedHosts([host], maxDockedEditors: -5));
    }

    [Fact]
    public void EvictOverflowDockedEditors_HandlesNullAndNegativeCap()
    {
        var ex1 = Record.Exception(() => MainForm.EvictOverflowDockedEditors(null, MainForm.MaxDockedEditors));
        Assert.Null(ex1);

        var ex2 = Record.Exception(() => MainForm.EvictOverflowDockedEditors(null, -1));
        Assert.Null(ex2);
    }

    [Fact]
    public void HandleEditorDeactivate_NullOrDisposedMainFormOrEditor_DoesNotThrow()
    {
        Assert.Null(Record.Exception(() => AssetEditorManager.HandleEditorDeactivate(null, null)));

        var uninitializedMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
        Assert.Null(Record.Exception(() => AssetEditorManager.HandleEditorDeactivate(null, uninitializedMainForm)));

        // Verify the Control.SetState(States.Disposed, bool) reflection target used by STA disposal tests.
        var setState = FindControlSetStateMethod();
        Assert.NotNull(setState);
        var flagType = setState.GetParameters()[0].ParameterType;
        if (flagType.IsEnum)
            Assert.NotNull(Enum.Parse(flagType, "Disposed"));
    }

    [Fact]
    public void HandleEditorKeyDown_SkipsNullEventHandledEventAndNullUndoBuffer()
    {
        var action = new CountingReversibleAction();
        var undoBuffer = new UndoBuffer();
        undoBuffer.AddAction(new MultiAction(null, [action]));

        // Null KeyEventArgs
        Assert.Null(Record.Exception(() => AssetEditorManager.HandleEditorKeyDown(null, null, undoBuffer)));
        Assert.Equal(0, action.UndoCount);
        Assert.Equal(0, action.RedoCount);

        // Already handled KeyEventArgs
        var handledArgs = new KeyEventArgs(Keys.Control | Keys.Z) { Handled = true };
        AssetEditorManager.HandleEditorKeyDown(null, handledArgs, undoBuffer);
        Assert.Equal(0, action.UndoCount);
        Assert.False(handledArgs.SuppressKeyPress);

        // Null UndoBuffer
        var nullBufferArgs = new KeyEventArgs(Keys.Control | Keys.Z);
        Assert.Null(Record.Exception(() => AssetEditorManager.HandleEditorKeyDown(null, nullBufferArgs, null)));
        Assert.False(nullBufferArgs.Handled);
        Assert.False(nullBufferArgs.SuppressKeyPress);
    }

    [Fact]
    public void OpenWithRollback_CleansUpAndDisposesOnFailure()
    {
        var registered = new List<object>();
        var fakeEditor = new object();
        bool disposed = false;
        int cleanupCalls = 0;

        Assert.Throws<InvalidOperationException>(() =>
            AssetEditorLifecycleHelper.OpenWithRollback(
                fakeEditor,
                dockAndShow: _ => throw new InvalidOperationException("Simulated show failure."),
                register: ed => registered.Add(ed),
                cleanupOnFailure: ed =>
                {
                    cleanupCalls++;
                    registered.Remove(ed);
                },
                isDisposed: _ => disposed,
                disposeEditor: _ => disposed = true));

        Assert.Empty(registered);
        Assert.Equal(1, cleanupCalls);
        Assert.True(disposed);
    }

    #endregion

    #region STA WinForms lifecycle & docking hardening tests

    [Fact]
    public void EvictOverflowDockedEditors_EvictsOldestTabsDownToCap()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var tabControl = new TabControl();
            hostForm.Controls.Add(tabControl);

            var editors = new List<Form>();
            try
            {
                hostForm.Show();

                for (int i = 0; i < MainForm.MaxDockedEditors + 5; i++)
                {
                    var editor = new Form { TopLevel = false, Text = $"Editor_{i}" };
                    var page = new TabPage(editor.Text);
                    page.Controls.Add(editor);
                    tabControl.TabPages.Add(page);
                    editor.FormClosed += (_, _) =>
                    {
                        if (tabControl.TabPages.Contains(page))
                        {
                            page.Controls.Remove(editor);
                            tabControl.TabPages.Remove(page);
                            page.Dispose();
                        }
                    };
                    editor.Show();
                    editors.Add(editor);
                }

                Assert.Equal(MainForm.MaxDockedEditors + 5, tabControl.TabPages.Count);

                MainForm.EvictOverflowDockedEditors(tabControl, MainForm.MaxDockedEditors);

                Assert.Equal(MainForm.MaxDockedEditors, tabControl.TabPages.Count);
                for (int i = 0; i < 5; i++)
                    Assert.True(editors[i].IsDisposed);
                for (int i = 0; i < MainForm.MaxDockedEditors; i++)
                    Assert.Equal($"Editor_{i + 5}", tabControl.TabPages[i].Text);
            }
            finally
            {
                foreach (var editor in editors)
                {
                    if (!editor.IsDisposed)
                        editor.Dispose();
                }
            }
        });
    }

    [Fact]
    public void ClearDockedAssetEditors_AssetHostOverload_RestoresCollapseFlagOnExceptionAndAllowsCollapse()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var host1 = CreateDockableTextHost(0x85000001u, "THROW_EDITOR");
            var host2 = CreateDockableTextHost(0x85000002u, "NORMAL_EDITOR");
            var throwingEditor = new ThrowingCloseInternalEditor(host1) { ThrowOnClose = true };
            var normalEditor = new ThrowingCloseInternalEditor(host2);

            try
            {
                hostForm.Show();
                DockTestEditor(mainForm, tabControlRight, throwingEditor);
                DockTestEditor(mainForm, tabControlRight, normalEditor);
                splitContainer2.Panel2Collapsed = false;

                Assert.Throws<InvalidOperationException>((Action)(() =>
                    mainForm.ClearDockedAssetEditors(Array.Empty<AssetHost>())));

                Assert.True(GetCollapseFlag(mainForm));

                // Subsequent closures must still collapse the right dock panel once empty.
                throwingEditor.ThrowOnClose = false;
                mainForm.CloseTab(throwingEditor);
                Assert.False(splitContainer2.Panel2Collapsed);

                mainForm.CloseTab(normalEditor);
                Assert.True(splitContainer2.Panel2Collapsed);
            }
            finally
            {
                if (!throwingEditor.IsDisposed)
                    throwingEditor.Dispose();
                if (!normalEditor.IsDisposed)
                    normalEditor.Dispose();
            }
        });
    }

    [Fact]
    public void ClearDockedAssetEditors_LegacyAssetOverload_RestoresCollapseFlagOnExceptionAndAllowsCollapse()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var legacy1 = new AssetTRIG("THROW_LEGACY", Vector3.Zero, AssetTemplate.Box_Trigger);
            var legacy2 = new AssetTRIG("NORMAL_LEGACY", Vector3.Zero, AssetTemplate.Box_Trigger);
            var throwingEditor = new ThrowingCloseInternalEditor(AssetHost.FromLegacy(legacy1, Platform.GameCube, 0))
            {
                ThrowOnClose = true
            };
            var normalEditor = new ThrowingCloseInternalEditor(AssetHost.FromLegacy(legacy2, Platform.GameCube, 0));

            try
            {
                hostForm.Show();
                DockTestEditor(mainForm, tabControlRight, throwingEditor);
                DockTestEditor(mainForm, tabControlRight, normalEditor);
                splitContainer2.Panel2Collapsed = false;

                Assert.Throws<InvalidOperationException>((Action)(() =>
                    mainForm.ClearDockedAssetEditors(Array.Empty<IndustrialPark.Assets.Asset>())));

                Assert.True(GetCollapseFlag(mainForm));

                throwingEditor.ThrowOnClose = false;
                mainForm.CloseTab(throwingEditor);
                mainForm.CloseTab(normalEditor);
                Assert.True(splitContainer2.Panel2Collapsed);
            }
            finally
            {
                if (!throwingEditor.IsDisposed)
                    throwingEditor.Dispose();
                if (!normalEditor.IsDisposed)
                    normalEditor.Dispose();
            }
        });
    }

    [Fact]
    public void RunDockedBatchUpdate_DefersSelectedTabAndRecoversOnException()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var editor1 = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x86000001u, "TAB_1"));
            var editor2 = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x86000002u, "TAB_2"));
            var editor3 = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x86000003u, "TAB_3"));

            try
            {
                hostForm.Show();

                TabPage selectedInsideBatch = null;
                mainForm.RunDockedBatchUpdate(() =>
                {
                    Assert.True(mainForm.IsDockedBatchUpdating);
                    mainForm.DockAssetEditor(editor1);
                    mainForm.DockAssetEditor(editor2);
                    mainForm.DockAssetEditor(editor3);
                    mainForm.SelectDockedTab(editor3);
                    selectedInsideBatch = tabControlRight.SelectedTab;
                });

                Assert.False(mainForm.IsDockedBatchUpdating);
                Assert.Equal(3, tabControlRight.TabPages.Count);
                Assert.NotSame(tabControlRight.TabPages[2], selectedInsideBatch);
                Assert.Same(tabControlRight.TabPages[2], tabControlRight.SelectedTab);

                Assert.Throws<InvalidOperationException>((Action)(() =>
                    mainForm.RunDockedBatchUpdate(() => throw new InvalidOperationException("batch failure"))));

                Assert.False(mainForm.IsDockedBatchUpdating);
            }
            finally
            {
                if (!editor1.IsDisposed)
                    editor1.Dispose();
                if (!editor2.IsDisposed)
                    editor2.Dispose();
                if (!editor3.IsDisposed)
                    editor3.Dispose();
            }
        });
    }

    [Fact]
    public void CloseEditor_AndFormClosing_UnsubscribeFormDroppedHandler()
    {
        RunOnSta(() =>
        {
            var previousMainForm = Program.MainForm;
            var previousEditorManager = Program.EditorManager;
            using var hostForm = new Form();
            using var splitContainer2 = new SplitContainer();
            using var tabControlRight = new TabControl();
            splitContainer2.Panel2.Controls.Add(tabControlRight);
            hostForm.Controls.Add(splitContainer2);

            var mainForm = CreateLightweightMainForm(tabControlRight, splitContainer2);
            var manager = new AssetEditorManager();
            var editor1 = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x87000001u, "UNSUB_1"));
            var editor2 = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x87000002u, "UNSUB_2"));

            try
            {
                Program.MainForm = mainForm;
                Program.EditorManager = manager;
                hostForm.Show();

                // 1. Direct CloseEditor(InternalEditor) unsubscribes FormDropped.
                editor1.FormDropped += mainForm.editor_FormDropped;
                Assert.True(HasFormDroppedSubscriber(editor1, mainForm));

                manager.CloseEditor(editor1);
                Assert.False(HasFormDroppedSubscriber(editor1, mainForm));

                // 2. Closing via FormClosing unsubscribes FormDropped even when docked.
                editor2.FormDropped += mainForm.editor_FormDropped;
                editor2.FormClosing += (_, e) =>
                {
                    if (!e.Cancel)
                        manager.CloseEditor(editor2);
                };
                DockTestEditor(mainForm, tabControlRight, editor2);
                Assert.True(HasFormDroppedSubscriber(editor2, mainForm));

                editor2.Close();
                Assert.False(HasFormDroppedSubscriber(editor2, mainForm));
                Assert.Empty(tabControlRight.TabPages);
            }
            finally
            {
                Program.MainForm = previousMainForm;
                Program.EditorManager = previousEditorManager;
                if (!editor1.IsDisposed)
                    editor1.Dispose();
                if (!editor2.IsDisposed)
                    editor2.Dispose();
            }
        });
    }

    [Fact]
    public void Deactivate_AfterMainFormNullOrDisposed_DoesNotThrow()
    {
        RunOnSta(() =>
        {
            var previousMainForm = Program.MainForm;
            using var editor = new ThrowingCloseInternalEditor(CreateDockableTextHost(0x88000001u, "DEACTIVATE_TEST"));
            try
            {
                editor.Deactivate += (_, _) => AssetEditorManager.HandleEditorDeactivate(editor, Program.MainForm);
                editor.Show();

                // Null MainForm
                Program.MainForm = null;
                Assert.Null(Record.Exception(() => editor.RaiseDeactivateForTest()));
                Assert.Equal(1.0, editor.Opacity);

                // Disposed MainForm
                var disposedMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
                MarkControlDisposed(disposedMainForm);
                Assert.True(disposedMainForm.IsDisposed);

                Program.MainForm = disposedMainForm;
                Assert.Null(Record.Exception(() => editor.RaiseDeactivateForTest()));
                Assert.Equal(1.0, editor.Opacity);
            }
            finally
            {
                Program.MainForm = previousMainForm;
            }
        });
    }

    [Fact]
    public void HandleEditorKeyDown_SkipsTextInputsIncludingNestedContainers()
    {
        RunOnSta(() =>
        {
            var action = new CountingReversibleAction();
            var undoBuffer = new UndoBuffer();
            undoBuffer.AddAction(new MultiAction(null, [action]));

            using var form = new Form();
            using var topTextBox = new TextBox();
            using var numericUpDown = new NumericUpDown();
            using var editableCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
            using var simpleCombo = new ComboBox { DropDownStyle = ComboBoxStyle.Simple };
            using var nestedContainer = new UserControl();
            using var nestedTextBox = new TextBox();
            nestedContainer.Controls.Add(nestedTextBox);

            form.Controls.Add(topTextBox);
            form.Controls.Add(numericUpDown);
            form.Controls.Add(editableCombo);
            form.Controls.Add(simpleCombo);
            form.Controls.Add(nestedContainer);
            form.Show();

            void AssertSkipped(Control target, Control expectedActive = null)
            {
                form.ActiveControl = target;
                if (expectedActive != null && target is IContainerControl container)
                    container.ActiveControl = expectedActive;

                foreach (var keys in new[] { Keys.Control | Keys.Z, Keys.Control | Keys.Y, Keys.Control | Keys.Shift | Keys.Z })
                {
                    var args = new KeyEventArgs(keys);
                    AssetEditorManager.HandleEditorKeyDown(form, args, undoBuffer);
                    Assert.False(args.Handled);
                    Assert.False(args.SuppressKeyPress);
                }
            }

            AssertSkipped(topTextBox);
            AssertSkipped(numericUpDown);
            AssertSkipped(editableCombo);
            AssertSkipped(simpleCombo);
            AssertSkipped(nestedContainer, nestedTextBox);

            // Also verify direct UpDownBase control without focusing its inner edit child.
            using var standaloneUpDown = new NumericUpDown();
            var directUpDownArgs = new KeyEventArgs(Keys.Control | Keys.Z);
            AssetEditorManager.HandleEditorKeyDown(standaloneUpDown, directUpDownArgs, undoBuffer);
            Assert.False(directUpDownArgs.Handled);
            Assert.False(directUpDownArgs.SuppressKeyPress);

            Assert.Equal(0, action.UndoCount);
            Assert.Equal(0, action.RedoCount);
        });
    }

    [Fact]
    public void HandleEditorKeyDown_HandlesUndoAndRedoShortcutsOnNonTextControls()
    {
        RunOnSta(() =>
        {
            KeyEventArgs currentArgs = null;
            bool handledBeforeUndo = false;
            bool suppressBeforeUndo = false;
            bool handledBeforeRedo = false;
            bool suppressBeforeRedo = false;

            var action = new CountingReversibleAction(
                onUndo: () =>
                {
                    handledBeforeUndo = currentArgs.Handled;
                    suppressBeforeUndo = currentArgs.SuppressKeyPress;
                },
                onRedo: () =>
                {
                    handledBeforeRedo = currentArgs.Handled;
                    suppressBeforeRedo = currentArgs.SuppressKeyPress;
                });

            var undoBuffer = new UndoBuffer();
            undoBuffer.AddAction(new MultiAction(null, [action]));

            using var form = new Form();
            using var button = new Button();
            using var dropDownListCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            form.Controls.Add(button);
            form.Controls.Add(dropDownListCombo);
            form.Show();

            form.ActiveControl = button;

            // Ctrl+Z -> Undo
            currentArgs = new KeyEventArgs(Keys.Control | Keys.Z);
            AssetEditorManager.HandleEditorKeyDown(form, currentArgs, undoBuffer);
            Assert.True(currentArgs.Handled);
            Assert.True(currentArgs.SuppressKeyPress);
            Assert.True(handledBeforeUndo);
            Assert.True(suppressBeforeUndo);
            Assert.Equal(1, action.UndoCount);
            Assert.Equal(0, action.RedoCount);

            // Ctrl+Y -> Redo
            currentArgs = new KeyEventArgs(Keys.Control | Keys.Y);
            AssetEditorManager.HandleEditorKeyDown(form, currentArgs, undoBuffer);
            Assert.True(currentArgs.Handled);
            Assert.True(currentArgs.SuppressKeyPress);
            Assert.True(handledBeforeRedo);
            Assert.True(suppressBeforeRedo);
            Assert.Equal(1, action.UndoCount);
            Assert.Equal(1, action.RedoCount);

            // Undo again, then test Ctrl+Shift+Z -> Redo on non-editable DropDownList ComboBox
            form.ActiveControl = dropDownListCombo;
            currentArgs = new KeyEventArgs(Keys.Control | Keys.Z);
            AssetEditorManager.HandleEditorKeyDown(form, currentArgs, undoBuffer);
            Assert.Equal(2, action.UndoCount);

            handledBeforeRedo = false;
            suppressBeforeRedo = false;
            currentArgs = new KeyEventArgs(Keys.Control | Keys.Shift | Keys.Z);
            AssetEditorManager.HandleEditorKeyDown(form, currentArgs, undoBuffer);
            Assert.True(currentArgs.Handled);
            Assert.True(currentArgs.SuppressKeyPress);
            Assert.True(handledBeforeRedo);
            Assert.True(suppressBeforeRedo);
            Assert.Equal(2, action.RedoCount);

            // Unrelated shortcut must not be handled
            var unrelatedArgs = new KeyEventArgs(Keys.Control | Keys.A);
            AssetEditorManager.HandleEditorKeyDown(form, unrelatedArgs, undoBuffer);
            Assert.False(unrelatedArgs.Handled);
            Assert.False(unrelatedArgs.SuppressKeyPress);
        });
    }

    [Fact]
    public void OpenMultiAssetEditor_HandlesNullAndDisposedMainForm_AndUnregistersOnDirectDispose()
    {
        RunOnSta(() =>
        {
            var previousMainForm = Program.MainForm;
            try
            {
                var manager = new AssetEditorManager();
                var multiEditorsField = typeof(AssetEditorManager).GetField("multiInternalEditors", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(multiEditorsField);
                var multiEditors = (List<InternalMultiAssetEditor>)multiEditorsField.GetValue(manager);
                Assert.NotNull(multiEditors);

                var host1 = CreateDockableTextHost(0x89000001u, "MULTI_TEXT_1");
                var host2 = CreateDockableTextHost(0x89000002u, "MULTI_TEXT_2");

                // 1. Null MainForm opens cleanly and direct Dispose() unregisters.
                Program.MainForm = null;
                manager.OpenMultiAssetEditor([host1, host2], null);
                Assert.Single(multiEditors);
                var editor1 = multiEditors[0];
                Assert.Null(editor1.Owner);

                editor1.Dispose();
                Assert.Empty(multiEditors);
                Assert.True(editor1.IsDisposed);

                // 2. Disposed MainForm falls back to Show() without throwing, and direct Dispose() unregisters.
                var disposedMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
                MarkControlDisposed(disposedMainForm);
                Assert.True(disposedMainForm.IsDisposed);

                Program.MainForm = disposedMainForm;
                manager.OpenMultiAssetEditor([host1, host2], null);
                Assert.Single(multiEditors);
                var editor2 = multiEditors[0];
                Assert.Null(editor2.Owner);

                editor2.Dispose();
                Assert.Empty(multiEditors);
                Assert.True(editor2.IsDisposed);
            }
            finally
            {
                Program.MainForm = previousMainForm;
            }
        });
    }

    [Fact]
    public void OpenMultiAssetEditor_RollsBackRegistrationWhenShowFails()
    {
        RunOnSta(() =>
        {
            var previousMainForm = Program.MainForm;
            try
            {
                var manager = new AssetEditorManager();
                var multiEditorsField = typeof(AssetEditorManager).GetField("multiInternalEditors", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(multiEditorsField);
                var multiEditors = (List<InternalMultiAssetEditor>)multiEditorsField.GetValue(manager);
                Assert.NotNull(multiEditors);

                // Uninitialized (non-disposed) MainForm causes Show(mainForm) to throw inside WinForms.
                var brokenMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
                Assert.False(brokenMainForm.IsDisposed);
                Assert.False(brokenMainForm.Disposing);
                Program.MainForm = brokenMainForm;

                var host1 = CreateDockableTextHost(0x89000003u, "MULTI_FAIL_1");
                var host2 = CreateDockableTextHost(0x89000004u, "MULTI_FAIL_2");

                Assert.ThrowsAny<Exception>(() => manager.OpenMultiAssetEditor([host1, host2], null));
                Assert.Empty(multiEditors);
            }
            finally
            {
                Program.MainForm = previousMainForm;
            }
        });
    }

    #endregion

    #region Helpers

    private static AssetHost CreateDockableTextHost(uint id, string name) =>
        AssetHost.FromEvilHop(
            new TextAsset { Id = new AssetId(id), Name = name },
            GameVersion.BFBB,
            Platform.GameCube);

    private static AssetHost CreateNonDockableHost(uint id, EvilHop.Common.AssetType evilType, AssetType ipType, string name) =>
        AssetHost.FromEvilHop(
            new TestPayloadAsset(evilType) { Id = new AssetId(id), Name = name },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: new AssetKind(ipType));

    private static MainForm CreateLightweightMainForm(TabControl tabControlRight, SplitContainer splitContainer2)
    {
        var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
        typeof(MainForm).GetField("tabControlRight", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mainForm, tabControlRight);
        typeof(MainForm).GetField("splitContainer2", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mainForm, splitContainer2);
        typeof(MainForm).GetField("collapse", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mainForm, true);
        return mainForm;
    }

    private static void DockTestEditor(MainForm mainForm, TabControl tabControlRight, InternalEditor editor)
    {
        var page = new TabPage(editor.Text);
        editor.TopLevel = false;
        editor.FormBorderStyle = FormBorderStyle.None;
        editor.Dock = DockStyle.Fill;
        editor.IsDocked = true;
        page.Controls.Add(editor);
        tabControlRight.TabPages.Add(page);
        editor.Show();
        editor.FormClosed += (_, _) => mainForm.CloseTab(editor);
    }

    private static bool GetCollapseFlag(MainForm mainForm) =>
        (bool)typeof(MainForm).GetField("collapse", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(mainForm)!;

    private static bool HasFormDroppedSubscriber(InternalEditor editor, MainForm mainForm)
    {
        var field = typeof(InternalEditor).GetField("FormDropped", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var multicast = (Delegate)field.GetValue(editor);
        if (multicast == null)
            return false;

        return multicast.GetInvocationList().Any(d =>
            ReferenceEquals(d.Target, mainForm) && d.Method.Name == nameof(MainForm.editor_FormDropped));
    }

    private static MethodInfo FindControlSetStateMethod() =>
        typeof(Control).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .FirstOrDefault(m =>
                m.Name == "SetState" &&
                m.GetParameters().Length == 2 &&
                m.GetParameters()[1].ParameterType == typeof(bool));

    private static void MarkControlDisposed(Control control)
    {
        var setState = FindControlSetStateMethod();
        Assert.NotNull(setState);
        var flagType = setState.GetParameters()[0].ParameterType;
        object disposedFlag = flagType.IsEnum
            ? Enum.Parse(flagType, "Disposed")
            : 0x00000800;
        setState.Invoke(control, [disposedFlag, true]);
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
            catch (Exception ex)
            {
                failure = ex;
            }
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
        Assert.True(thread.Join(timeout ?? TimeSpan.FromSeconds(30)), "WinForms STA test did not complete within timeout.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    #endregion
}
