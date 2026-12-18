using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using SharpDX;
using System;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class FlySessionCoordinationTests
{
    [Fact]
    public void RecordInEditorA_ThenPreviewInEditorB_HandsOffExclusivelyAndResetsEditorA()
    {
        RunOnSta(() =>
        {
            var previousRenderer = Program.Renderer;
            try
            {
                using var renderer = new SharpRenderer();
                Program.Renderer = renderer;

                var flyA = new AssetFLY("fly_a");
                var flyB = new AssetFLY("fly_b")
                {
                    Frames =
                    [
                        new FlyFrame
                        {
                            FrameNumber = 0,
                            CameraPosition = new WireVector(10f, 20f, 30f),
                            CameraNormalizedRight = new WireVector(1f, 0f, 0f),
                            CameraNormalizedUp = new WireVector(0f, 1f, 0f),
                            CameraNormalizedBackward = new WireVector(0f, 0f, 1f),
                            ApertureX = 0.98f,
                            ApertureY = 0.735f,
                            Focal = 26.69057f,
                        }
                    ]
                };

                using var editorA = new InternalFlyEditor(flyA, null);
                using var editorB = new InternalFlyEditor(flyB, null);
                editorA.Show();
                editorB.Show();

                var buttonRecordA = GetPrivateField<Button>(editorA, "buttonRecord");
                var buttonPlayA = GetPrivateField<Button>(editorA, "buttonPlay");
                var buttonAddA = GetPrivateField<Button>(editorA, "buttonAdd");
                var buttonRemoveA = GetPrivateField<Button>(editorA, "buttonRemove");
                var buttonGetPosA = GetPrivateField<Button>(editorA, "buttonGetPos");
                var buttonViewA = GetPrivateField<Button>(editorA, "buttonView");
                var labelFrameA = GetPrivateField<Label>(editorA, "labelFrame");

                var buttonPlayB = GetPrivateField<Button>(editorB, "buttonPlay");
                var labelFrameB = GetPrivateField<Label>(editorB, "labelFrame");

                // Start recording in editor A and step once to capture a frame.
                renderer.Camera.SetPosition(new Vector3(1f, 2f, 3f));
                buttonRecordA.PerformClick();
                Assert.Equal(SharpRenderer.FlySessionMode.Recording, renderer.ActiveFlySessionMode);
                Assert.Same(editorA, renderer.ActiveFlyEditor);
                Assert.True(GetPrivateField<bool>(editorA, "recording"));

                renderer.StepFlySession();
                Assert.Equal(1, editorA.EditorFrameCount);
                Assert.Equal("Frame: 0", labelFrameA.Text);

                // Start previewing in editor B: must displace editor A and switch mode exclusively to Playing.
                int frameCountBBefore = editorB.EditorFrameCount;
                buttonPlayB.PerformClick();

                Assert.Equal(SharpRenderer.FlySessionMode.Playing, renderer.ActiveFlySessionMode);
                Assert.Same(editorB, renderer.ActiveFlyEditor);

                // Displaced editor A must be stopped, committed, and have its UI restored.
                Assert.False(GetPrivateField<bool>(editorA, "recording"));
                Assert.False(GetPrivateField<bool>(editorA, "playing"));
                Assert.Equal("Start Recording", buttonRecordA.Text);
                Assert.Equal("", labelFrameA.Text);
                Assert.True(buttonAddA.Enabled);
                Assert.True(buttonRemoveA.Enabled);
                Assert.True(buttonGetPosA.Enabled);
                Assert.True(buttonPlayA.Enabled);
                Assert.True(buttonViewA.Enabled);
                Assert.Single(flyA.Frames);

                // Stepping the renderer must play editor B and never record into editor B or editor A.
                renderer.StepFlySession();
                Assert.Equal(frameCountBBefore, editorB.EditorFrameCount);
                Assert.Equal(1, editorA.EditorFrameCount);
                Assert.Equal(new Vector3(10f, 20f, 30f), renderer.Camera.Position);
                Assert.StartsWith("Frame: ", labelFrameB.Text);
            }
            finally
            {
                Program.Renderer = previousRenderer;
            }
        });
    }

    [Fact]
    public void PreviewInEditorA_ThenRecordInEditorB_HandsOffExclusivelyAndResetsEditorA()
    {
        RunOnSta(() =>
        {
            var previousRenderer = Program.Renderer;
            try
            {
                using var renderer = new SharpRenderer();
                Program.Renderer = renderer;

                var flyA = new AssetFLY("fly_preview_a")
                {
                    Frames =
                    [
                        new FlyFrame
                        {
                            FrameNumber = 0,
                            CameraPosition = new WireVector(5f, 6f, 7f),
                            CameraNormalizedRight = new WireVector(1f, 0f, 0f),
                            CameraNormalizedUp = new WireVector(0f, 1f, 0f),
                            CameraNormalizedBackward = new WireVector(0f, 0f, 1f),
                        }
                    ]
                };
                var flyB = new AssetFLY("fly_record_b");

                using var editorA = new InternalFlyEditor(flyA, null);
                using var editorB = new InternalFlyEditor(flyB, null);
                editorA.Show();
                editorB.Show();

                var buttonPlayA = GetPrivateField<Button>(editorA, "buttonPlay");
                var buttonRecordA = GetPrivateField<Button>(editorA, "buttonRecord");
                var buttonAddA = GetPrivateField<Button>(editorA, "buttonAdd");
                var buttonRemoveA = GetPrivateField<Button>(editorA, "buttonRemove");
                var buttonGetPosA = GetPrivateField<Button>(editorA, "buttonGetPos");
                var buttonViewA = GetPrivateField<Button>(editorA, "buttonView");
                var labelFrameA = GetPrivateField<Label>(editorA, "labelFrame");

                var buttonRecordB = GetPrivateField<Button>(editorB, "buttonRecord");

                // Start previewing in editor A.
                buttonPlayA.PerformClick();
                Assert.Equal(SharpRenderer.FlySessionMode.Playing, renderer.ActiveFlySessionMode);
                Assert.Same(editorA, renderer.ActiveFlyEditor);
                renderer.StepFlySession();
                Assert.StartsWith("Frame: ", labelFrameA.Text);

                // Start recording in editor B: must displace editor A and switch mode exclusively to Recording.
                buttonRecordB.PerformClick();

                Assert.Equal(SharpRenderer.FlySessionMode.Recording, renderer.ActiveFlySessionMode);
                Assert.Same(editorB, renderer.ActiveFlyEditor);
                Assert.False(GetPrivateField<bool>(editorA, "playing"));
                Assert.False(GetPrivateField<bool>(editorA, "recording"));
                Assert.Equal("Preview", buttonPlayA.Text);
                Assert.Equal("", labelFrameA.Text);
                Assert.True(buttonAddA.Enabled);
                Assert.True(buttonRemoveA.Enabled);
                Assert.True(buttonRecordA.Enabled);
                Assert.True(buttonGetPosA.Enabled);
                Assert.True(buttonViewA.Enabled);

                // Stepping records into editor B only.
                renderer.StepFlySession();
                Assert.Equal(1, editorB.EditorFrameCount);
                Assert.Equal(1, editorA.EditorFrameCount);
            }
            finally
            {
                Program.Renderer = previousRenderer;
            }
        });
    }

    [Fact]
    public void IdleEditorCloseAndNonOwnerStopFly_PreserveActiveSession_WhileOwnerAndUnconditionalStopClearIt()
    {
        RunOnSta(() =>
        {
            var previousRenderer = Program.Renderer;
            try
            {
                using var renderer = new SharpRenderer();
                Program.Renderer = renderer;

                var flyA = new AssetFLY("fly_owner");
                var flyB = new AssetFLY("fly_idle");

                using var editorA = new InternalFlyEditor(flyA, null);
                using var editorB = new InternalFlyEditor(flyB, null);
                editorA.Show();
                editorB.Show();

                var buttonPlayA = GetPrivateField<Button>(editorA, "buttonPlay");
                buttonPlayA.PerformClick();

                Assert.Equal(SharpRenderer.FlySessionMode.Playing, renderer.ActiveFlySessionMode);
                Assert.Same(editorA, renderer.ActiveFlyEditor);

                // Non-owner and null StopFly calls must preserve editor A's session.
                renderer.StopFly(editorB);
                renderer.StopFly(null);
                Assert.Equal(SharpRenderer.FlySessionMode.Playing, renderer.ActiveFlySessionMode);
                Assert.Same(editorA, renderer.ActiveFlyEditor);

                // Closing idle editor B must preserve editor A's session.
                editorB.Close();
                Application.DoEvents();
                Assert.True(editorB.IsDisposed);
                Assert.Equal(SharpRenderer.FlySessionMode.Playing, renderer.ActiveFlySessionMode);
                Assert.Same(editorA, renderer.ActiveFlyEditor);

                // Owner-scoped StopFly(editorA) clears the session.
                renderer.StopFly(editorA);
                Assert.Equal(SharpRenderer.FlySessionMode.None, renderer.ActiveFlySessionMode);
                Assert.Null(renderer.ActiveFlyEditor);

                // Parameterless StopFly() unconditionally clears the session.
                renderer.RecordFly(editorA);
                Assert.Equal(SharpRenderer.FlySessionMode.Recording, renderer.ActiveFlySessionMode);
                renderer.StopFly();
                Assert.Equal(SharpRenderer.FlySessionMode.None, renderer.ActiveFlySessionMode);
                Assert.Null(renderer.ActiveFlyEditor);
            }
            finally
            {
                Program.Renderer = previousRenderer;
            }
        });
    }

    [Fact]
    public void DirectDispose_ClearsRendererOwnership_AndDisposedSessionCallbacksSafelyNoOp()
    {
        RunOnSta(() =>
        {
            var previousRenderer = Program.Renderer;
            try
            {
                using var renderer = new SharpRenderer();
                using var unlinkedRenderer = new SharpRenderer();
                Program.Renderer = renderer;

                var fly = new AssetFLY("fly_dispose");
                var editor = new InternalFlyEditor(fly, null);
                editor.Show();

                var buttonPlay = GetPrivateField<Button>(editor, "buttonPlay");
                buttonPlay.PerformClick();

                // Also attach the editor to a second renderer that is not Program.Renderer
                // so we can exercise StepFlySession()'s own disposal guard.
                unlinkedRenderer.PlayFly(editor);

                Assert.Same(editor, renderer.ActiveFlyEditor);
                Assert.Equal(SharpRenderer.FlySessionMode.Playing, renderer.ActiveFlySessionMode);

                // Direct Dispose() must release Program.Renderer ownership via Lifecycle.OnConfirmedClose.
                editor.Dispose();
                Assert.True(editor.IsDisposed);
                Assert.Equal(SharpRenderer.FlySessionMode.None, renderer.ActiveFlySessionMode);
                Assert.Null(renderer.ActiveFlyEditor);

                // PlayFly / RecordFly must reject null and disposed editors.
                renderer.PlayFly(null);
                renderer.RecordFly(null);
                renderer.PlayFly(editor);
                renderer.RecordFly(editor);
                Assert.Equal(SharpRenderer.FlySessionMode.None, renderer.ActiveFlySessionMode);
                Assert.Null(renderer.ActiveFlyEditor);

                // StepFlySession on a renderer still referencing the disposed editor clears state without throwing.
                Assert.Null(Record.Exception((Action)(() => unlinkedRenderer.StepFlySession())));
                Assert.Equal(SharpRenderer.FlySessionMode.None, unlinkedRenderer.ActiveFlySessionMode);
                Assert.Null(unlinkedRenderer.ActiveFlyEditor);

                // Calling Play() and Record() directly on a disposed editor must safely no-op.
                Assert.Null(Record.Exception((Action)(() => editor.Play())));
                Assert.Null(Record.Exception((Action)(() => editor.Record())));
            }
            finally
            {
                Program.Renderer = previousRenderer;
            }
        });
    }

    [Fact]
    public void ReenteringPlayFlyOrRecordFlyForActiveOwner_DoesNotRecursivelyClearSession()
    {
        RunOnSta(() =>
        {
            var previousRenderer = Program.Renderer;
            try
            {
                using var renderer = new SharpRenderer();
                Program.Renderer = renderer;

                var fly = new AssetFLY("fly_reenter");
                using var editorA = new InternalFlyEditor(fly, null);
                editorA.Show();

                var buttonPlayA = GetPrivateField<Button>(editorA, "buttonPlay");
                buttonPlayA.PerformClick();

                // Re-entering PlayFly for the same owner preserves ownership and editor state.
                renderer.PlayFly(editorA);
                Assert.Same(editorA, renderer.ActiveFlyEditor);
                Assert.Equal(SharpRenderer.FlySessionMode.Playing, renderer.ActiveFlySessionMode);
                Assert.True(GetPrivateField<bool>(editorA, "playing"));

                // Switching mode on the same owner updates mode without clearing ownership.
                renderer.RecordFly(editorA);
                Assert.Same(editorA, renderer.ActiveFlyEditor);
                Assert.Equal(SharpRenderer.FlySessionMode.Recording, renderer.ActiveFlySessionMode);

                // Re-entering RecordFly for the same owner preserves ownership.
                renderer.RecordFly(editorA);
                Assert.Same(editorA, renderer.ActiveFlyEditor);
                Assert.Equal(SharpRenderer.FlySessionMode.Recording, renderer.ActiveFlySessionMode);

                // Switching back to PlayFly for the same owner preserves ownership.
                renderer.PlayFly(editorA);
                Assert.Same(editorA, renderer.ActiveFlyEditor);
                Assert.Equal(SharpRenderer.FlySessionMode.Playing, renderer.ActiveFlySessionMode);
            }
            finally
            {
                Program.Renderer = previousRenderer;
            }
        });
    }

    private static T GetPrivateField<T>(object instance, string fieldName)
    {
        var field = instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return (T)field.GetValue(instance);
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
        Assert.True(thread.Join(timeout ?? TimeSpan.FromSeconds(30)), "Fly session coordination test did not complete within timeout.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
