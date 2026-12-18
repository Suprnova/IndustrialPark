using DiscordRPC;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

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
            DateTime deadline = DateTime.UtcNow.AddSeconds(3);
            while (!done.IsSet && DateTime.UtcNow < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            worker.Join(TimeSpan.FromSeconds(2));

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
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured != null)
            ExceptionDispatchInfo.Capture(captured).Throw();
    }
}
