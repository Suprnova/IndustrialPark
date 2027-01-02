using EvilHop.Assets;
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
using IndustrialPark.AssetEditors;
using IndustrialPark.Rendering;
using NumVector2 = System.Numerics.Vector2;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.Assets;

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

                var flyAHost = LogicAssetHostTestFixtures.CreateFlyHost("fly_a");
                var flyA = Assert.IsType<EvilHop.Assets.FlyAsset>(flyAHost.EvilHopAsset);
                var flyBHost = LogicAssetHostTestFixtures.CreateFlyHost("fly_b", FlyFrameHostCodec.ToFlyKeys(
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
                ]));

                using var editorA = new InternalFlyEditor(flyAHost, null);
                using var editorB = new InternalFlyEditor(flyBHost, null);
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
                Assert.True(editorA.IsRecording);

                renderer.StepFlySession();
                Assert.Equal(1, editorA.EditorFrameCount);
                Assert.Equal("Frame: 0", labelFrameA.Text);

                // Start previewing in editor B: must displace editor A and switch mode exclusively to Playing.
                int frameCountBBefore = editorB.EditorFrameCount;
                buttonPlayB.PerformClick();

                Assert.Equal(SharpRenderer.FlySessionMode.Playing, renderer.ActiveFlySessionMode);
                Assert.Same(editorB, renderer.ActiveFlyEditor);

                // Displaced editor A must be stopped, committed, and have its UI restored.
                Assert.False(editorA.IsRecording);
                Assert.False(editorA.IsPlaying);
                Assert.Equal("Start Recording", buttonRecordA.Text);
                Assert.Equal("", labelFrameA.Text);
                Assert.True(buttonAddA.Enabled);
                Assert.True(buttonRemoveA.Enabled);
                Assert.True(buttonGetPosA.Enabled);
                Assert.True(buttonPlayA.Enabled);
                Assert.True(buttonViewA.Enabled);
                Assert.Single(flyA.Keys);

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

                var flyA = LogicAssetHostTestFixtures.CreateFlyHost("fly_preview_a", FlyFrameHostCodec.ToFlyKeys(
                [
                    new FlyFrame
                    {
                        FrameNumber = 0,
                        CameraPosition = new WireVector(5f, 6f, 7f),
                        CameraNormalizedRight = new WireVector(1f, 0f, 0f),
                        CameraNormalizedUp = new WireVector(0f, 1f, 0f),
                        CameraNormalizedBackward = new WireVector(0f, 0f, 1f),
                    }
                ]));
                var flyB = LogicAssetHostTestFixtures.CreateFlyHost("fly_record_b");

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
                Assert.False(editorA.IsPlaying);
                Assert.False(editorA.IsRecording);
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

                var flyA = LogicAssetHostTestFixtures.CreateFlyHost("fly_owner");
                var flyB = LogicAssetHostTestFixtures.CreateFlyHost("fly_idle");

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

                var fly = LogicAssetHostTestFixtures.CreateFlyHost("fly_dispose");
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

                var fly = LogicAssetHostTestFixtures.CreateFlyHost("fly_reenter");
                using var editorA = new InternalFlyEditor(fly, null);
                editorA.Show();

                var buttonPlayA = GetPrivateField<Button>(editorA, "buttonPlay");
                buttonPlayA.PerformClick();

                // Re-entering PlayFly for the same owner preserves ownership and editor state.
                renderer.PlayFly(editorA);
                Assert.Same(editorA, renderer.ActiveFlyEditor);
                Assert.Equal(SharpRenderer.FlySessionMode.Playing, renderer.ActiveFlySessionMode);
                Assert.True(editorA.IsPlaying);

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

    [Fact]
    public void RefreshPropertyGrid_EvilHopFlyAssetHost_ReloadsExternalEditsPreservesAndClampsSelection()
    {
        RunOnSta(() =>
        {
            var fly = new FlyAsset { Id = new AssetId(0x74000001u), Name = "EVIL_FLY_REFRESH" };
            fly.Keys.Add(new FlyAsset.Key { Frame = 0, Position = new NumVector3(1f, 2f, 3f), Aperture = new NumVector2(0.98f, 0.735f), FocalLength = 26f });
            fly.Keys.Add(new FlyAsset.Key { Frame = 1, Position = new NumVector3(4f, 5f, 6f), Aperture = new NumVector2(0.98f, 0.735f), FocalLength = 26f });
            fly.Keys.Add(new FlyAsset.Key { Frame = 2, Position = new NumVector3(7f, 8f, 9f), Aperture = new NumVector2(0.98f, 0.735f), FocalLength = 26f });
            var host = AssetHost.FromEvilHop(fly, GameVersion.BFBB, Platform.GameCube);

            using var editor = new InternalFlyEditor(host, null);
            editor.Show();

            var listBox = GetPrivateField<ListBox>(editor, "listBoxFlyEntries");
            var propertyGrid = GetPrivateField<PropertyGrid>(editor, "propertyGridSpecific");
            var playbackController = GetPrivateField<FlyPlaybackController>(editor, "playbackController");

            listBox.SelectedIndex = 1;
            var originalSelected = Assert.IsType<FlyFrame>(propertyGrid.SelectedObject);
            Assert.Equal(4f, (float)originalSelected.CameraPosition.X);

            // Simulate external mutation (e.g. ArchiveModelTransformer.ApplyScale) + NotifyAssetChanged(false).
            fly.Keys[1] = new FlyAsset.Key
            {
                Frame = 1,
                Position = new NumVector3(40f, 50f, 60f),
                Aperture = new NumVector2(0.98f, 0.735f),
                FocalLength = 26f,
            };
            host.NotifyAssetChanged(false);

            Assert.Equal(3, editor.EditorFrameCount);
            Assert.Equal(1, listBox.SelectedIndex);
            var reloadedSelected = Assert.IsType<FlyFrame>(propertyGrid.SelectedObject);
            Assert.Same(listBox.SelectedItem, reloadedSelected);
            Assert.NotSame(originalSelected, reloadedSelected);
            Assert.Equal(40f, (float)reloadedSelected.CameraPosition.X);
            Assert.Equal(50f, (float)reloadedSelected.CameraPosition.Y);
            Assert.Equal(60f, (float)reloadedSelected.CameraPosition.Z);
            Assert.True(playbackController.TryGetFrame(1, out FlyFrame playbackFrame));
            Assert.Equal(40f, (float)playbackFrame.CameraPosition.X);

            // Self-initiated write must preserve the selected FlyFrame instance and retain external edits.
            reloadedSelected.Focal = 33f;
            var syncMethod = typeof(InternalFlyEditor).GetMethod("SyncListBoxFramesToHost", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(syncMethod);
            syncMethod.Invoke(editor, null);
            Assert.Same(reloadedSelected, propertyGrid.SelectedObject);
            Assert.Equal(new NumVector3(40f, 50f, 60f), fly.Keys[1].Position);
            Assert.Equal(33f, fly.Keys[1].FocalLength);

            // External shrink clamps selected index to the last available frame.
            fly.Keys.RemoveAt(2);
            fly.Keys.RemoveAt(1);
            host.NotifyAssetChanged(false);

            Assert.Equal(1, editor.EditorFrameCount);
            Assert.Equal(0, listBox.SelectedIndex);
            var clampedSelected = Assert.IsType<FlyFrame>(propertyGrid.SelectedObject);
            Assert.Same(listBox.Items[0], clampedSelected);
            Assert.Equal(1f, (float)clampedSelected.CameraPosition.X);

            // Clearing all keys clears selection and SelectedObject.
            fly.Keys.Clear();
            host.NotifyAssetChanged(false);

            Assert.Equal(0, editor.EditorFrameCount);
            Assert.Equal(-1, listBox.SelectedIndex);
            Assert.Null(propertyGrid.SelectedObject);

            // Calling RefreshPropertyGrid on a disposed editor safely no-ops.
            editor.Dispose();
            Assert.Null(Record.Exception((Action)(() => editor.RefreshPropertyGrid())));
        });
    }

    [Fact]
    public void RefreshPropertyGrid_EvilHopFlyHost_ReloadsExternalEditsAndPreservesSelection()
    {
        RunOnSta(() =>
        {
            var flyHost = LogicAssetHostTestFixtures.CreateFlyHost("evil_fly_refresh", FlyFrameHostCodec.ToFlyKeys(
            [
                new FlyFrame { FrameNumber = 0, CameraPosition = new WireVector(1f, 2f, 3f) },
                new FlyFrame { FrameNumber = 1, CameraPosition = new WireVector(4f, 5f, 6f) },
            ]));
            var fly = Assert.IsType<EvilHop.Assets.FlyAsset>(flyHost.EvilHopAsset);

            using var editor = new InternalFlyEditor(flyHost, null);
            editor.Show();

            var listBox = GetPrivateField<ListBox>(editor, "listBoxFlyEntries");
            var propertyGrid = GetPrivateField<PropertyGrid>(editor, "propertyGridSpecific");
            var playbackController = GetPrivateField<FlyPlaybackController>(editor, "playbackController");

            listBox.SelectedIndex = 1;
            Assert.Equal(4f, (float)Assert.IsType<FlyFrame>(propertyGrid.SelectedObject).CameraPosition.X);

            // Replace Keys externally and notify via NotifyAssetChanged(false).
            var updatedFrame0 = new FlyFrame { FrameNumber = 0, CameraPosition = new WireVector(10f, 20f, 30f) };
            var updatedFrame1 = new FlyFrame { FrameNumber = 1, CameraPosition = new WireVector(40f, 50f, 60f) };
            fly.Keys.Clear();
            foreach (var key in FlyFrameHostCodec.ToFlyKeys([updatedFrame0, updatedFrame1]))
                fly.Keys.Add(key);
            flyHost.NotifyAssetChanged(false);

            Assert.Equal(2, editor.EditorFrameCount);
            Assert.Equal(1, listBox.SelectedIndex);
            Assert.Equal(40f, (float)Assert.IsType<FlyFrame>(listBox.SelectedItem).CameraPosition.X);
            Assert.Equal(40f, (float)Assert.IsType<FlyFrame>(propertyGrid.SelectedObject).CameraPosition.X);
            Assert.True(playbackController.TryGetFrame(1, out FlyFrame playbackFrame));
            Assert.Equal(40f, (float)playbackFrame.CameraPosition.X);
        });
    }

    [Fact]
    public void RefreshPropertyGrid_WhileRecording_PreservesUncommittedRecordedFrames()
    {
        RunOnSta(() =>
        {
            var previousRenderer = Program.Renderer;
            try
            {
                using var renderer = new SharpRenderer();
                Program.Renderer = renderer;

                var flyHost = LogicAssetHostTestFixtures.CreateFlyHost("evil_fly_recording_refresh");
                var fly = Assert.IsType<EvilHop.Assets.FlyAsset>(flyHost.EvilHopAsset);
                using var editor = new InternalFlyEditor(flyHost, null);
                editor.Show();

                var buttonRecord = GetPrivateField<Button>(editor, "buttonRecord");
                renderer.Camera.SetPosition(new Vector3(11f, 22f, 33f));
                buttonRecord.PerformClick();
                renderer.StepFlySession();

                Assert.True(editor.IsRecording);
                Assert.Equal(1, editor.EditorFrameCount);
                Assert.Empty(fly.Keys);

                // External refresh while recording must not discard uncommitted recorded frames.
                flyHost.NotifyAssetChanged(false);
                editor.RefreshPropertyGrid();

                Assert.True(editor.IsRecording);
                Assert.Equal(1, editor.EditorFrameCount);
            }
            finally
            {
                Program.Renderer = previousRenderer;
            }
        });
    }

    [Fact]
    public void SetAsset_DuringActivePlayback_StopsSessionClearsRendererResetsControlsAndKeepsReboundHostIntact()
    {
        RunOnSta(() =>
        {
            var previousRenderer = Program.Renderer;
            try
            {
                using var renderer = new SharpRenderer();
                Program.Renderer = renderer;

                var fly1 = new FlyAsset { Id = new AssetId(0x74000002u), Name = "FLY_PLAY_REBIND" };
                fly1.Keys.Add(new FlyAsset.Key { Frame = 0, Position = new NumVector3(1f, 2f, 3f), Right = new NumVector3(1f, 0f, 0f), Up = new NumVector3(0f, 1f, 0f), At = new NumVector3(0f, 0f, 1f) });
                fly1.Keys.Add(new FlyAsset.Key { Frame = 1, Position = new NumVector3(4f, 5f, 6f), Right = new NumVector3(1f, 0f, 0f), Up = new NumVector3(0f, 1f, 0f), At = new NumVector3(0f, 0f, 1f) });
                var host1 = AssetHost.FromEvilHop(fly1, GameVersion.BFBB, Platform.GameCube);

                var fly2 = new FlyAsset { Id = new AssetId(0x74000002u), Name = "FLY_PLAY_REBIND" };
                fly2.Keys.Add(new FlyAsset.Key { Frame = 0, Position = new NumVector3(100f, 200f, 300f), Right = new NumVector3(1f, 0f, 0f), Up = new NumVector3(0f, 1f, 0f), At = new NumVector3(0f, 0f, 1f) });
                fly2.Keys.Add(new FlyAsset.Key { Frame = 1, Position = new NumVector3(110f, 210f, 310f), Right = new NumVector3(1f, 0f, 0f), Up = new NumVector3(0f, 1f, 0f), At = new NumVector3(0f, 0f, 1f) });
                fly2.Keys.Add(new FlyAsset.Key { Frame = 2, Position = new NumVector3(120f, 220f, 320f), Right = new NumVector3(1f, 0f, 0f), Up = new NumVector3(0f, 1f, 0f), At = new NumVector3(0f, 0f, 1f) });
                var host2 = AssetHost.FromEvilHop(fly2, GameVersion.BFBB, Platform.GameCube);

                using var editor = new InternalFlyEditor(host1, null);
                editor.Show();

                var listBox = GetPrivateField<ListBox>(editor, "listBoxFlyEntries");
                var propertyGrid = GetPrivateField<PropertyGrid>(editor, "propertyGridSpecific");
                var playbackController = GetPrivateField<FlyPlaybackController>(editor, "playbackController");
                var buttonPlay = GetPrivateField<Button>(editor, "buttonPlay");
                var buttonRecord = GetPrivateField<Button>(editor, "buttonRecord");
                var buttonAdd = GetPrivateField<Button>(editor, "buttonAdd");
                var buttonRemove = GetPrivateField<Button>(editor, "buttonRemove");
                var buttonGetPos = GetPrivateField<Button>(editor, "buttonGetPos");
                var buttonView = GetPrivateField<Button>(editor, "buttonView");
                var labelFrame = GetPrivateField<Label>(editor, "labelFrame");

                listBox.SelectedIndex = 0;
                Assert.NotNull(propertyGrid.SelectedObject);

                buttonPlay.PerformClick();
                Assert.Equal(SharpRenderer.FlySessionMode.Playing, renderer.ActiveFlySessionMode);
                Assert.Same(editor, renderer.ActiveFlyEditor);

                renderer.StepFlySession();
                Assert.Equal(1, playbackController.CurrentFrame);
                Assert.Equal("Frame: 1", labelFrame.Text);

                // Rebinding the editor must stop playback, clear renderer ownership, reset UI and controller, and reload host2.
                editor.SetAsset(host2);

                Assert.False(editor.IsPlaying);
                Assert.False(editor.IsRecording);
                Assert.Equal(SharpRenderer.FlySessionMode.None, renderer.ActiveFlySessionMode);
                Assert.Null(renderer.ActiveFlyEditor);
                Assert.Equal("Preview", buttonPlay.Text);
                Assert.Equal("", labelFrame.Text);
                Assert.True(buttonAdd.Enabled);
                Assert.True(buttonRemove.Enabled);
                Assert.True(buttonGetPos.Enabled);
                Assert.True(buttonPlay.Enabled);
                Assert.True(buttonRecord.Enabled);
                Assert.True(buttonView.Enabled);
                Assert.Equal(0, playbackController.CurrentFrame);
                Assert.Equal(3, editor.EditorFrameCount);
                Assert.Null(propertyGrid.SelectedObject);
                Assert.Equal(3, fly2.Keys.Count);
                Assert.Equal(new NumVector3(100f, 200f, 300f), fly2.Keys[0].Position);

                // Stepping the renderer afterwards must not resume playback on the rebound host.
                renderer.StepFlySession();
                Assert.Equal(0, playbackController.CurrentFrame);
                Assert.Equal("", labelFrame.Text);
                Assert.Equal(3, fly2.Keys.Count);
            }
            finally
            {
                Program.Renderer = previousRenderer;
            }
        });
    }

    [Fact]
    public void SetAsset_DuringActiveRecording_StopsSessionDiscardsUncommittedFramesAndKeepsReboundHostIntact()
    {
        RunOnSta(() =>
        {
            var previousRenderer = Program.Renderer;
            try
            {
                using var renderer = new SharpRenderer();
                Program.Renderer = renderer;

                var fly1 = new FlyAsset { Id = new AssetId(0x74000003u), Name = "FLY_REC_REBIND" };
                var host1 = AssetHost.FromEvilHop(fly1, GameVersion.BFBB, Platform.GameCube);

                var fly2 = new FlyAsset { Id = new AssetId(0x74000003u), Name = "FLY_REC_REBIND" };
                fly2.Keys.Add(new FlyAsset.Key { Frame = 0, Position = new NumVector3(70f, 80f, 90f) });
                fly2.Keys.Add(new FlyAsset.Key { Frame = 1, Position = new NumVector3(71f, 81f, 91f) });
                var host2 = AssetHost.FromEvilHop(fly2, GameVersion.BFBB, Platform.GameCube);

                using var editor = new InternalFlyEditor(host1, null);
                editor.Show();

                var propertyGrid = GetPrivateField<PropertyGrid>(editor, "propertyGridSpecific");
                var playbackController = GetPrivateField<FlyPlaybackController>(editor, "playbackController");
                var buttonPlay = GetPrivateField<Button>(editor, "buttonPlay");
                var buttonRecord = GetPrivateField<Button>(editor, "buttonRecord");
                var buttonAdd = GetPrivateField<Button>(editor, "buttonAdd");
                var buttonRemove = GetPrivateField<Button>(editor, "buttonRemove");
                var buttonGetPos = GetPrivateField<Button>(editor, "buttonGetPos");
                var buttonView = GetPrivateField<Button>(editor, "buttonView");
                var labelFrame = GetPrivateField<Label>(editor, "labelFrame");

                renderer.Camera.SetPosition(new Vector3(9f, 8f, 7f));
                buttonRecord.PerformClick();
                Assert.Equal(SharpRenderer.FlySessionMode.Recording, renderer.ActiveFlySessionMode);
                Assert.Same(editor, renderer.ActiveFlyEditor);

                renderer.StepFlySession();
                Assert.Equal(1, editor.EditorFrameCount);
                Assert.Equal("Frame: 0", labelFrame.Text);

                // Rebinding during recording must stop recording, discard uncommitted frames, and leave host2 intact.
                editor.SetAsset(host2);

                Assert.False(editor.IsRecording);
                Assert.False(editor.IsPlaying);
                Assert.Equal(SharpRenderer.FlySessionMode.None, renderer.ActiveFlySessionMode);
                Assert.Null(renderer.ActiveFlyEditor);
                Assert.Equal("Start Recording", buttonRecord.Text);
                Assert.Equal("", labelFrame.Text);
                Assert.True(buttonAdd.Enabled);
                Assert.True(buttonRemove.Enabled);
                Assert.True(buttonGetPos.Enabled);
                Assert.True(buttonPlay.Enabled);
                Assert.True(buttonRecord.Enabled);
                Assert.True(buttonView.Enabled);
                Assert.Equal(0, playbackController.CurrentFrame);
                Assert.Equal(2, editor.EditorFrameCount);
                Assert.Null(propertyGrid.SelectedObject);

                // Neither host1 nor host2 should contain the discarded recorded frame.
                Assert.Empty(fly1.Keys);
                Assert.Equal(2, fly2.Keys.Count);
                Assert.Equal(new NumVector3(70f, 80f, 90f), fly2.Keys[0].Position);
                Assert.Equal(new NumVector3(71f, 81f, 91f), fly2.Keys[1].Position);

                // Stepping the renderer afterwards must not record into the rebound editor or host2.
                renderer.Camera.SetPosition(new Vector3(99f, 98f, 97f));
                renderer.StepFlySession();
                Assert.Equal(2, editor.EditorFrameCount);
                Assert.Equal(2, fly2.Keys.Count);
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
