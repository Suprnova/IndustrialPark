using EvilHop.Assets;
using IndustrialPark;
using Asset = IndustrialPark.Assets.Asset;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Undo;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class InternalEditorsAndWrappersTests
{
    #region Wrappers round-trip tests (all 6 classes)

    [Fact]
    public void CollWrapper_RoundTripsAllProperties()
    {
        var entry = new EntryCOLL();
        var wrapper = new CollWrapper(entry)
        {
            CollisionModel = 0x11223344u,
            CameraCollisionModel = 0x55667788u,
        };

        Assert.Same(entry, wrapper.Entry);
        Assert.Equal(0x11223344u, (uint)entry.CollisionModel);
        Assert.Equal(0x55667788u, (uint)entry.CameraCollisionModel);
        Assert.Equal(0x11223344u, (uint)wrapper.CollisionModel);
        Assert.Equal(0x55667788u, (uint)wrapper.CameraCollisionModel);
    }

    [Fact]
    public void LodtWrapper_RoundTripsAllProperties()
    {
        var entry = new EntryLODT(GameVersion.BFBB);
        var flags = new FlagBitmask(32) { FlagValueInt = 0x5Au };
        var wrapper = new LodtWrapper(entry)
        {
            MaxDistance = 123.5f,
            LOD1_Model = 0x1001u,
            LOD1_MinDistance = 10.25f,
            LOD2_Model = 0x1002u,
            LOD2_MinDistance = 25.5f,
            LOD3_Model = 0x1003u,
            LOD3_MinDistance = 50.75f,
            Flags = flags,
        };

        Assert.Same(entry, wrapper.Entry);
        Assert.Equal(123.5f, (float)wrapper.MaxDistance);
        Assert.Equal(0x1001u, (uint)wrapper.LOD1_Model);
        Assert.Equal(10.25f, (float)wrapper.LOD1_MinDistance);
        Assert.Equal(0x1002u, (uint)wrapper.LOD2_Model);
        Assert.Equal(25.5f, (float)wrapper.LOD2_MinDistance);
        Assert.Equal(0x1003u, (uint)wrapper.LOD3_Model);
        Assert.Equal(50.75f, (float)wrapper.LOD3_MinDistance);
        Assert.Equal(0x5Au, wrapper.Flags.FlagValueInt);

        Assert.Equal(123.5f, (float)entry.MaxDistance);
        Assert.Equal(0x1001u, (uint)entry.LOD1_Model);
        Assert.Equal(0x1002u, (uint)entry.LOD2_Model);
        Assert.Equal(0x1003u, (uint)entry.LOD3_Model);
        Assert.Equal(0x5Au, entry.Flags.FlagValueInt);
    }

    [Fact]
    public void ShdwWrapper_RoundTripsAllProperties()
    {
        var entry = new EntrySHDW();
        var wrapper = new ShdwWrapper(entry)
        {
            ShadowModel = 0xAABBCCDDu,
            Unknown = 42,
        };

        Assert.Same(entry, wrapper.Entry);
        Assert.Equal(0xAABBCCDDu, (uint)wrapper.ShadowModel);
        Assert.Equal(42, wrapper.Unknown);
        Assert.Equal(0xAABBCCDDu, (uint)entry.ShadowModel);
        Assert.Equal(42, entry.Unknown);
    }

    [Fact]
    public void SoundInfoXboxWrapper_RoundTripsAllProperties()
    {
        var entry = new EntrySoundInfo_XBOX();
        var flags = new FlagBitmask(32) { FlagValueInt = 0x0Fu };
        var wrapper = new SoundInfoXboxWrapper(entry)
        {
            wFormatTag = XboxFormat.PCM,
            nChannels = 2,
            nSamplesPerSec = 44100,
            nAvgBytesPerSec = 176400,
            nBlockAlign = 4,
            wBitsPerSample = 16,
            cbSize = 2,
            NibblesPerBlock = 64,
            dataSize = 88200,
            Flags = flags,
            UnknownIncrediblesPC = 7,
        };

        Assert.Same(entry, wrapper.Entry);
        Assert.Equal(XboxFormat.PCM, wrapper.wFormatTag);
        Assert.Equal(2, wrapper.nChannels);
        Assert.Equal(44100, wrapper.nSamplesPerSec);
        Assert.Equal(176400, wrapper.nAvgBytesPerSec);
        Assert.Equal(4, wrapper.nBlockAlign);
        Assert.Equal(16, wrapper.wBitsPerSample);
        Assert.Equal(2, wrapper.cbSize);
        Assert.Equal(64, wrapper.NibblesPerBlock);
        Assert.Equal(88200, wrapper.dataSize);
        Assert.Equal(0x0Fu, wrapper.Flags.FlagValueInt);
        Assert.Equal(7, wrapper.UnknownIncrediblesPC);
    }

    [Fact]
    public void SoundInfoGcn1Wrapper_RoundTripsAllProperties_AndLoopYn1WritesLoopYn1()
    {
        var entry = new EntrySoundInfo_GCN_V1();
        short[] coefs = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        byte[] pad = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22];

        var wrapper = new SoundInfoGcn1Wrapper(entry)
        {
            num_samples = 32000,
            num_adpcm_nibble = 64000,
            sample_rate = 48000,
            Loop = true,
            format = 1,
            loop_start_offset = 100,
            loop_end_offset = 30000,
            initial_offset_value = 2,
            coefs = coefs,
            gain_factor = 3,
            pred_scale = 4,
            yn1 = 5,
            yn2 = 6,
            loop_pred_scale = 7,
            loop_yn2 = 999,
            loop_yn1 = 123,
            pad = pad,
        };

        Assert.Same(entry, wrapper.Entry);
        Assert.Equal(32000u, wrapper.num_samples);
        Assert.Equal(64000u, wrapper.num_adpcm_nibble);
        Assert.Equal(48000u, wrapper.sample_rate);
        Assert.True(wrapper.Loop);
        Assert.Equal((ushort)1, wrapper.format);
        Assert.Equal(100u, wrapper.loop_start_offset);
        Assert.Equal(30000u, wrapper.loop_end_offset);
        Assert.Equal(2u, wrapper.initial_offset_value);
        Assert.Same(coefs, wrapper.coefs);
        Assert.Equal((ushort)3, wrapper.gain_factor);
        Assert.Equal((ushort)4, wrapper.pred_scale);
        Assert.Equal((ushort)5, wrapper.yn1);
        Assert.Equal((ushort)6, wrapper.yn2);
        Assert.Equal((ushort)7, wrapper.loop_pred_scale);
        Assert.Equal((ushort)123, wrapper.loop_yn1);
        Assert.Equal((ushort)999, wrapper.loop_yn2);
        Assert.Equal((ushort)123, entry.loop_yn1);
        Assert.Equal((ushort)999, entry.loop_yn2);
        Assert.Same(pad, wrapper.pad);
    }

    [Fact]
    public void SoundInfoPs2Wrapper_RoundTripsMetadataAndLoopRange_EnforcesBoundsAndHandlesShortOrNullData()
    {
        var entry = new EntrySoundInfo_PS2
        {
            Version = 3,
            DataSize = 64,
        };
        // 5 physical blocks (80 bytes): physical block 0 is null header, logical blocks 0..3 -> NumBlocks == 4.
        byte[] soundData = new byte[80];
        var wrapper = new SoundInfoPs2Wrapper(entry, soundData, isStream: false)
        {
            SampleRate = 22050,
            StreamInterleaveCount = 2,
            StreamInterleaveSize = 0x800,
            Reserved2 = 9,
            Trackname = "test_track",
        };

        Assert.Equal(3u, wrapper.Version);
        Assert.Equal(64u, wrapper.DataSize);
        Assert.Equal(22050u, wrapper.SampleRate);
        Assert.Equal(2u, wrapper.StreamInterleaveCount);
        Assert.Equal(0x800u, wrapper.StreamInterleaveSize);
        Assert.Equal(9u, wrapper.Reserved2);
        Assert.Equal("test_track", wrapper.Trackname);
        Assert.Equal(4, wrapper.NumBlocks);
        Assert.False(wrapper.IsLooped);
        Assert.Equal(-1, wrapper.StartLoopBlock);
        Assert.Equal(-1, wrapper.EndLoopBlock);

        // Setting EndLoopBlock = 1 (previously rejected by <= 1) while unlooped must NOT write to physical block 0.
        wrapper.EndLoopBlock = 1;
        Assert.Equal(0, wrapper.SoundData[1]);
        Assert.Equal(0, wrapper.StartLoopBlock);
        Assert.Equal(1, wrapper.EndLoopBlock);
        Assert.True(wrapper.IsLooped);

        // Invalid bounds must throw ArgumentOutOfRangeException with ParamName == "value".
        var exEndLow = Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.EndLoopBlock = 0);
        Assert.Equal("value", exEndLow.ParamName);
        var exEndHigh = Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.EndLoopBlock = wrapper.NumBlocks);
        Assert.Equal("value", exEndHigh.ParamName);
        var exStartLow = Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.StartLoopBlock = -1);
        Assert.Equal("value", exStartLow.ParamName);
        var exStartHigh = Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.StartLoopBlock = wrapper.NumBlocks);
        Assert.Equal("value", exStartHigh.ParamName);

        // StartLoopBlock > EndLoopBlock and EndLoopBlock < StartLoopBlock must throw with ParamName == "value".
        var exStartAfterEnd = Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.StartLoopBlock = 2);
        Assert.Equal("value", exStartAfterEnd.ParamName);

        wrapper.EndLoopBlock = 3;
        wrapper.StartLoopBlock = 2;
        Assert.Equal(2, wrapper.StartLoopBlock);
        Assert.Equal(3, wrapper.EndLoopBlock);

        var exEndBeforeStart = Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.EndLoopBlock = 1);
        Assert.Equal("value", exEndBeforeStart.ParamName);

        // Toggling IsLooped must sync StartLoopBlock / EndLoopBlock.
        wrapper.IsLooped = false;
        Assert.False(wrapper.IsLooped);
        Assert.Equal(-1, wrapper.StartLoopBlock);
        Assert.Equal(-1, wrapper.EndLoopBlock);

        wrapper.IsLooped = true;
        Assert.True(wrapper.IsLooped);
        Assert.Equal(0, wrapper.StartLoopBlock);
        Assert.Equal(3, wrapper.EndLoopBlock);

        // Null and short SoundData must not throw on construction, NumBlocks, or IsLooped.
        foreach (byte[] shortData in new byte[][] { null, [], new byte[15], new byte[16], new byte[31] })
        {
            var shortWrapper = new SoundInfoPs2Wrapper(entry, shortData, isStream: false);
            Assert.Equal(0, shortWrapper.NumBlocks);
            Assert.False(shortWrapper.IsLooped);
            Assert.Equal(-1, shortWrapper.StartLoopBlock);
            Assert.Equal(-1, shortWrapper.EndLoopBlock);

            shortWrapper.IsLooped = true;
            Assert.False(shortWrapper.IsLooped);
            shortWrapper.IsLooped = false;
            Assert.False(shortWrapper.IsLooped);

            Assert.Equal("value", Assert.Throws<ArgumentOutOfRangeException>(() => shortWrapper.StartLoopBlock = 0).ParamName);
            Assert.Equal("value", Assert.Throws<ArgumentOutOfRangeException>(() => shortWrapper.EndLoopBlock = 1).ParamName);
        }
    }

    #endregion

    #region InternalEditor, InternalAssetEditor, InternalMultiAssetEditor

    [Fact]
    public void InternalEditor_SelectFirstProperty_NullGridItem_DoesNotThrow()
    {
        Assert.Null(Record.Exception(() => PropertyGridNavigationHelper.SelectFirstProperty(null)));
        Assert.Null(PropertyGridNavigationHelper.FindFirstPropertyRecursive(null));
    }

    [Fact]
    public void InternalEditor_OnFormClosing_CancelledClose_KeepsPropertyChangedSubscription()
    {
        RunOnSta(() =>
        {
            var asset = new AssetSIMP("cancel_close_fog", Vector3.Zero, AssetTemplate.Simple_Object);
            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new CancelableTestEditor(asset, archiveEditor);

            editor.Show();
            editor.CancelClose = true;
            editor.Close();

            Assert.False(editor.IsDisposed);

            int before = editor.RefreshCount;
            asset.InvokePropertyChanged(true);
            Assert.Equal(before + 1, editor.RefreshCount);

            editor.CancelClose = false;
            editor.Close();
            Assert.True(editor.IsDisposed);

            int afterClose = editor.RefreshCount;
            asset.InvokePropertyChanged(true);
            Assert.Equal(afterClose, editor.RefreshCount);
        });
    }

    [Fact]
    public void InternalAssetEditor_RefreshPropertyGrid_GuardsDisposedAndUncreatedHandle()
    {
        RunOnSta(() =>
        {
            var asset = new AssetSIMP("trig_guard", Vector3.Zero, AssetTemplate.Simple_Object);
            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            var editor = new InternalAssetEditor(asset, archiveEditor);

            // Before handle creation
            Assert.False(editor.IsHandleCreated);
            Assert.Null(Record.Exception(() => editor.RefreshPropertyGrid()));

            // After handle creation
            editor.Show();
            Assert.Null(Record.Exception(() => editor.RefreshPropertyGrid()));

            // After dispose
            editor.Dispose();
            Assert.Null(Record.Exception(() => editor.RefreshPropertyGrid()));
        });
    }

    [Fact]
    public void InternalMultiAssetEditor_RefreshPropertyGrid_AndBatchTransactionScope()
    {
        RunOnSta(() =>
        {
            var asset1 = new AssetSIMP("multi_trig_1", Vector3.Zero, AssetTemplate.Simple_Object);
            var asset2 = new AssetSIMP("multi_trig_2", new Vector3(1, 0, 0), AssetTemplate.Simple_Object);

            var editor = new InternalMultiAssetEditor([asset1, asset2]);
            Assert.False(editor.IsHandleCreated);
            Assert.Null(Record.Exception(() => editor.RefreshPropertyGrid()));

            editor.Show();
            Assert.Null(Record.Exception(() => editor.RefreshPropertyGrid()));
            editor.Dispose();
            Assert.Null(Record.Exception(() => editor.RefreshPropertyGrid()));

            // Verify batch transaction grouping via NotifyAssetsChanged.
            var events = new List<string>();
            int begins = 0;
            int ends = 0;
            bool inTransaction = false;

            asset1.PropertyChanged += hard => events.Add($"a1:{hard}:{inTransaction}");
            asset2.PropertyChanged += hard => events.Add($"a2:{hard}:{inTransaction}");

            var fakeArchive = new object();
            InternalMultiAssetEditor.NotifyAssetsChanged(
                editor.AssetHosts,
                _ => fakeArchive,
                _ => new TransactionScope(
                    () => { begins++; inTransaction = true; events.Add("begin"); },
                    () => { ends++; inTransaction = false; events.Add("end"); }));

            Assert.Equal(1, begins);
            Assert.Equal(1, ends);
            Assert.False(inTransaction);
            Assert.Equal(["begin", "a1:False:True", "a2:False:True", "end"], events);
        });
    }

    [Fact]
    public void InternalEditor_HeaderEditGuard_BlocksBusyClosedAndStaleContext()
    {
        RunOnSta(() =>
        {
            var initialAsset = new AssetSIMP("header_guard_fog", Vector3.Zero, AssetTemplate.Simple_Object);
            var reboundAsset = new AssetSIMP("header_guard_fog", Vector3.Zero, AssetTemplate.Simple_Object);
            var editedHost = AssetHost.FromLegacy(new AssetSIMP("header_guard_fog_edited", Vector3.Zero, AssetTemplate.Simple_Object), Platform.GameCube);

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new BusyGuardTestEditor(initialAsset, archiveEditor);

            // Busy editor must not invoke editHeader.
            editor.SimulatedBusy = true;
            int editCalls = 0;
            int openCalls = 0;
            Assert.False(editor.TryEditHeaderWithModalGuard(
                _ => { editCalls++; return editedHost; },
                _ => openCalls++));
            Assert.Equal(0, editCalls);
            Assert.Equal(0, openCalls);

            // Archive swap during EditHeader must prevent opening the new editor.
            editor.SimulatedBusy = false;
            var originalArchive = archiveEditor.archive;
            var replacementArchive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "replacement_archive", false, false, false);
            Assert.False(editor.TryEditHeaderWithModalGuard(
                _ =>
                {
                    editCalls++;
                    archiveEditor.archive = replacementArchive;
                    return editedHost;
                },
                _ => openCalls++));
            Assert.Equal(1, editCalls);
            Assert.Equal(0, openCalls);

            // Restore archive and verify host rebind during EditHeader prevents opening the new editor.
            archiveEditor.archive = originalArchive;
            Assert.False(editor.TryEditHeaderWithModalGuard(
                _ =>
                {
                    editCalls++;
                    editor.SetAsset(reboundAsset);
                    return editedHost;
                },
                _ => openCalls++));
            Assert.Equal(2, editCalls);
            Assert.Equal(0, openCalls);

            // Old editor becoming busy during EditHeader must prevent opening the new editor.
            Assert.False(editor.TryEditHeaderWithModalGuard(
                _ =>
                {
                    editCalls++;
                    editor.SimulatedBusy = true;
                    return editedHost;
                },
                _ => openCalls++));
            editor.SimulatedBusy = false;
            Assert.Equal(3, editCalls);
            Assert.Equal(0, openCalls);

            // Valid, unchanged context opens the new editor.
            AssetHost openedHost = null;
            Assert.True(editor.TryEditHeaderWithModalGuard(
                _ => { editCalls++; return editedHost; },
                h => { openCalls++; openedHost = h; }));
            Assert.Equal(4, editCalls);
            Assert.Equal(1, openCalls);
            Assert.Same(editedHost, openedHost);

            // Closing the old editor during EditHeader (matching HostRemoved -> CloseAssetEditor) still opens the new editor.
            using (var closingEditor = new BusyGuardTestEditor(initialAsset, archiveEditor))
            {
                AssetHost reopenedAfterClose = null;
                int closeOpenCalls = 0;
                closingEditor.Show();
                Assert.True(closingEditor.TryEditHeaderWithModalGuard(
                    _ =>
                    {
                        editCalls++;
                        closingEditor.Close();
                        return editedHost;
                    },
                    h => { closeOpenCalls++; reopenedAfterClose = h; }));
                Assert.Equal(5, editCalls);
                Assert.Equal(1, closeOpenCalls);
                Assert.Same(editedHost, reopenedAfterClose);
            }

            // Disposing the old editor during EditHeader still opens the new editor.
            using (var disposingEditor = new BusyGuardTestEditor(initialAsset, archiveEditor))
            {
                AssetHost reopenedAfterDispose = null;
                int disposeOpenCalls = 0;
                Assert.True(disposingEditor.TryEditHeaderWithModalGuard(
                    _ =>
                    {
                        editCalls++;
                        disposingEditor.Dispose();
                        return editedHost;
                    },
                    h => { disposeOpenCalls++; reopenedAfterDispose = h; }));
                Assert.Equal(6, editCalls);
                Assert.Equal(1, disposeOpenCalls);
                Assert.Same(editedHost, reopenedAfterDispose);
            }

            // Archive editor becoming busy during EditHeader must prevent opening the new editor.
            var runner = GetPrivateField<AsyncOperationRunner>(archiveEditor, "operationRunner");
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task activeOp = null;
            try
            {
                Assert.False(editor.TryEditHeaderWithModalGuard(
                    _ =>
                    {
                        editCalls++;
                        activeOp = runner.RunAsync(async (_, ct) =>
                        {
                            started.TrySetResult();
                            await release.Task.WaitAsync(ct).ConfigureAwait(false);
                        });
                        Assert.True(started.Task.Wait(TimeSpan.FromSeconds(5)));
                        return editedHost;
                    },
                    _ => openCalls++));
            }
            finally
            {
                release.TrySetResult();
                if (activeOp != null)
                    WaitWithDoEvents(activeOp, TimeSpan.FromSeconds(5));
            }
            Assert.Equal(7, editCalls);
            Assert.Equal(1, openCalls);

            // Archive editor closing during EditHeader must prevent opening the new editor.
            using (var closingArchiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB))
            using (var closingArchiveAssetEditor = new BusyGuardTestEditor(initialAsset, closingArchiveEditor))
            {
                var teardown = GetPrivateField<ArchiveEditorTeardownCoordinator>(closingArchiveEditor, "teardownCoordinator");
                Assert.False(closingArchiveAssetEditor.TryEditHeaderWithModalGuard(
                    _ =>
                    {
                        editCalls++;
                        teardown.BeginClosing();
                        return editedHost;
                    },
                    _ => openCalls++));
                Assert.Equal(8, editCalls);
                Assert.Equal(1, openCalls);
            }

            // Archive editor disposal during EditHeader must prevent opening the new editor.
            using (var disposedArchiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB))
            using (var disposedArchiveAssetEditor = new BusyGuardTestEditor(initialAsset, disposedArchiveEditor))
            {
                Assert.False(disposedArchiveAssetEditor.TryEditHeaderWithModalGuard(
                    _ =>
                    {
                        editCalls++;
                        disposedArchiveEditor.Dispose();
                        return editedHost;
                    },
                    _ => openCalls++));
                Assert.Equal(9, editCalls);
                Assert.Equal(1, openCalls);
            }

            // Disposed editor must not invoke editHeader.
            editor.Dispose();
            Assert.False(editor.TryEditHeaderWithModalGuard(
                _ => { editCalls++; return editedHost; },
                _ => openCalls++));
            Assert.Equal(9, editCalls);
            Assert.Equal(1, openCalls);
        });
    }

    [Fact]
    public void InternalEditor_ClipboardCopyGuards_SkipWhenClosedOrDisposed_AndSuppressErrors()
    {
        RunOnSta(() =>
        {
            var asset = new AssetSIMP("clipboard_guard_fog", Vector3.Zero, AssetTemplate.Simple_Object);
            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new BusyGuardTestEditor(asset, archiveEditor);

            // Open editor invokes error callback when serialization throws.
            int errorCount = 0;
            Assert.False(editor.TryCopyToClipboardWithGuard(
                (_, _) => throw new InvalidOperationException("simulated serialize failure"),
                _ => Assert.Fail("Clipboard should not be written on error"),
                _ => errorCount++));
            Assert.Equal(1, errorCount);

            // If editor is disposed before the catch block runs, error dialog callback is suppressed.
            Assert.False(editor.TryCopyToClipboardWithGuard(
                (_, _) =>
                {
                    editor.Dispose();
                    throw new InvalidOperationException("failure during disposal");
                },
                _ => Assert.Fail("Clipboard should not be written on error"),
                _ => errorCount++));
            Assert.Equal(1, errorCount);

            // Disposed editor exits immediately on entry without invoking serialize, clipboard, or error callback.
            int serializeCalls = 0;
            Assert.False(editor.TryCopyToClipboardWithGuard(
                (_, _) => { serializeCalls++; return "{}"; },
                _ => Assert.Fail("Clipboard should not be written when disposed"),
                _ => errorCount++));
            Assert.Equal(0, serializeCalls);
            Assert.Equal(1, errorCount);

            // Invoking copy click handlers directly on disposed editor does not throw or show MessageBox.
            var copyMethod = typeof(InternalEditor).GetMethod("copyToolStripMenuItem_Click", BindingFlags.Instance | BindingFlags.NonPublic);
            var copyHierarchyMethod = typeof(InternalEditor).GetMethod("copyHierarchyToolStripMenuItem_Click", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(copyMethod);
            Assert.NotNull(copyHierarchyMethod);
            Assert.Null(Record.Exception(() => copyMethod.Invoke(editor, [editor, EventArgs.Empty])));
            Assert.Null(Record.Exception(() => copyHierarchyMethod.Invoke(editor, [editor, EventArgs.Empty])));
        });
    }

    [Fact]
    public void InternalAssetEditor_CanRunToolAction_BlocksWhileModalActionBusy()
    {
        RunOnSta(() =>
        {
            var asset = new AssetSIMP("busy_tool_trig", Vector3.Zero, AssetTemplate.Simple_Object);
            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new InternalAssetEditor(asset, archiveEditor, HeadlessNoOpProgressDialogFactory.Instance);

            Assert.True(editor.CanRunToolAction());
            Assert.True(editor.CanRunToolAction(requireArchive: true));

            var coordinator = GetPrivateField<AsyncProgressCoordinator>(editor, "progressCoordinator");
            var activeGateField = typeof(AsyncProgressCoordinator).GetField("activeGate", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(activeGateField);

            activeGateField.SetValue(coordinator, 1);
            try
            {
                Assert.True(editor.IsModalActionBusy);
                Assert.False(editor.CanRunToolAction());
                Assert.False(editor.CanRunToolAction(requireArchive: true));
            }
            finally
            {
                activeGateField.SetValue(coordinator, 0);
            }

            Assert.True(editor.CanRunToolAction());
            Assert.True(editor.CanRunToolAction(requireArchive: true));
        });
    }

    [Fact]
    public void InternalAssetEditor_BakeToolGuard_RejectsApplyWhenArchiveReplacedOrBusy()
    {
        RunOnSta(() =>
        {
            var asset = new AssetSIMP("bake_guard_trig", Vector3.Zero, AssetTemplate.Simple_Object);
            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new InternalAssetEditor(asset, archiveEditor, HeadlessNoOpProgressDialogFactory.Instance);

            var originalArchive = archiveEditor.archive;
            var replacementArchive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "bake_replacement", false, false, false);

            // Archive replaced during confirm dialog must block apply.
            int applyCount = 0;
            Assert.False(editor.TryRunBakeToolWithModalGuard(
                confirm: () =>
                {
                    archiveEditor.archive = replacementArchive;
                    return true;
                },
                applyBake: _ => applyCount++));
            Assert.Equal(0, applyCount);

            // Archive cleared during confirm dialog must block apply.
            archiveEditor.archive = originalArchive;
            Assert.False(editor.TryRunBakeToolWithModalGuard(
                confirm: () =>
                {
                    archiveEditor.archive = null;
                    return true;
                },
                applyBake: _ => applyCount++));
            Assert.Equal(0, applyCount);

            // Busy editor must not even prompt confirm.
            archiveEditor.archive = originalArchive;
            var coordinator = GetPrivateField<AsyncProgressCoordinator>(editor, "progressCoordinator");
            var activeGateField = typeof(AsyncProgressCoordinator).GetField("activeGate", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(activeGateField);
            int confirmCount = 0;
            activeGateField.SetValue(coordinator, 1);
            try
            {
                Assert.False(editor.TryRunBakeToolWithModalGuard(
                    confirm: () => { confirmCount++; return true; },
                    applyBake: _ => applyCount++));
            }
            finally
            {
                activeGateField.SetValue(coordinator, 0);
            }
            Assert.Equal(0, confirmCount);
            Assert.Equal(0, applyCount);

            // Unchanged archive applies bake cleanly.
            AssetHost appliedHost = null;
            Assert.True(editor.TryRunBakeToolWithModalGuard(
                confirm: () => true,
                applyBake: h => { applyCount++; appliedHost = h; }));
            Assert.Equal(1, applyCount);
            Assert.Same(editor.GetAssetHost(), appliedHost);
        });
    }

    [Fact]
    public void InternalAssetEditor_RunGenerateJspInfoAsync_RejectsApplyWhenArchiveReplaced()
    {
        RunOnSta(() =>
        {
            var ct = TestContext.Current.CancellationToken;
            var jspInfo = new AssetJSP_INFO("archive_guard_jsp_info", GameVersion.BFBB, Platform.GameCube) { renderWareVersion = 7 };
            int changedCount = 0;
            jspInfo.PropertyChanged += _ => changedCount++;

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new InternalAssetEditor(jspInfo, archiveEditor, HeadlessNoOpProgressDialogFactory.Instance);

            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Exception reportedError = null;

            try
            {
                var context = editor.CaptureModalContext();
                var task = editor.RunGenerateJspInfoAsync(
                    jspInfo,
                    async (_, _) =>
                    {
                        started.TrySetResult();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                        return new JspInfoBuildResult(0x0014FFFF, null, null, null, null);
                    },
                    ex => reportedError = ex,
                    expectedArchive: context.ExpectedArchive,
                    modalContext: context);

                WaitWithDoEvents(started.Task, TimeSpan.FromSeconds(10));
                archiveEditor.archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "swapped_jsp_archive", false, false, false);
                release.TrySetResult();

                var result = WaitWithDoEvents(task, TimeSpan.FromSeconds(10));
                Assert.True(result.Succeeded);
                Assert.Null(reportedError);
                Assert.Equal(7, jspInfo.renderWareVersion);
                Assert.Equal(0, changedCount);
            }
            finally
            {
                release.TrySetResult();
            }
        });
    }

    #endregion

    #region InternalTextEditor

    [Fact]
    public void InternalTextEditor_UserEditRaisesPropertyChanged_RefreshSyncs_AndOnAssetReplacedSuppressesTextChanged()
    {
        RunOnSta(() =>
        {
            var host = WaveBTestFixtures.CreateTextHost("text_editor_test", "hello");
            var asset = Assert.IsType<EvilHop.Assets.TextAsset>(host.EvilHopAsset);
            int changedCount = 0;
            bool lastHard = false;
            host.AssetPropertyChanged += hard =>
            {
                changedCount++;
                lastHard = hard;
            };

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new InternalTextEditor(host, archiveEditor);
            editor.Show();
            var textBox = GetPrivateField<RichTextBox>(editor, "richTextBoxAssetText");

            // Constructor and Show should not raise PropertyChanged.
            Assert.Equal("hello", textBox.Text);
            Assert.Equal(0, changedCount);

            // User edit should update asset.Text and raise PropertyChanged(true) exactly once.
            textBox.Text = "edited by user";
            Assert.Equal("edited by user", asset.Text);
            Assert.Equal(1, changedCount);
            Assert.True(lastHard);

            // External change + RefreshPropertyGrid should sync the textbox without re-raising PropertyChanged.
            asset.Text = "updated externally";
            editor.RefreshPropertyGrid();
            Assert.Equal("updated externally", textBox.Text);
            Assert.Equal(1, changedCount);

            // Replacing the asset via SetAsset should suppress TextChanged and not raise PropertyChanged on either asset.
            var replacement = WaveBTestFixtures.CreateTextHost("text_editor_test", "replaced text");
            int replacementChangedCount = 0;
            replacement.AssetPropertyChanged += _ => replacementChangedCount++;

            editor.SetAsset(replacement);
            Assert.Equal("replaced text", textBox.Text);
            Assert.Equal(1, changedCount);
            Assert.Equal(0, replacementChangedCount);
        });
    }

    #endregion

    #region InternalModelEditor

    [Fact]
    public void InternalModelEditor_AtomicsUseDropDownList_AndRebuildOnAssetReplaced()
    {
        RunOnSta(() =>
        {
            byte[] twoAtomicBytes = SerializeClumpBytes(AtomicFlags.CollisionTest, AtomicFlags.Render);
            byte[] oneAtomicBytes = SerializeClumpBytes(AtomicFlags.Render);

            var model = new AssetMODL("test_atomics_modl", twoAtomicBytes);
            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            archiveEditor.archive.AddNewAsset(model, archiveEditor.archive.GetOrCreateLayerOfType(LayerType.Model));

            using var editor = new InternalModelEditor(model, archiveEditor);
            editor.Show();
            var editButton = GetPrivateField<Button>(editor, "buttonEditAtomics");
            var atomicsPanel = GetPrivateField<TableLayoutPanel>(editor, "tableLayoutPanelAtomics");

            editButton.PerformClick();

            var combosBefore = atomicsPanel.Controls.OfType<ComboBox>().ToArray();
            Assert.Equal(2, combosBefore.Length);
            Assert.All(combosBefore, cb => Assert.Equal(ComboBoxStyle.DropDownList, cb.DropDownStyle));

            // Replace asset with a 1-atomic model and verify tableLayoutPanelAtomics is rebuilt cleanly.
            var replacement = new AssetMODL("test_atomics_modl", oneAtomicBytes);
            editor.SetAsset(replacement);

            var combosAfter = atomicsPanel.Controls.OfType<ComboBox>().ToArray();
            Assert.Single(combosAfter);
            Assert.Equal(ComboBoxStyle.DropDownList, combosAfter[0].DropDownStyle);
            Assert.Equal(AtomicFlags.Render, combosAfter[0].SelectedItem);
            Assert.All(combosBefore, cb => Assert.True(cb.IsDisposed));
        });
    }

    [Fact]
    public void InternalModelEditor_ApplyImportedCollisionBytes_OnlyAddsCollWhenEntryExists()
    {
        RunOnSta(() =>
        {
            byte[] modelBytes = SerializeClumpBytes(AtomicFlags.Render);
            var model = new AssetMODL("coll_import_modl", modelBytes);
            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            archiveEditor.archive.AddNewAsset(model, archiveEditor.archive.GetOrCreateLayerOfType(LayerType.Model));

            using var editor = new InternalModelEditor(model, archiveEditor);
            string collName = model.assetName + "_COLL";
            uint expectedCollId = new AssetMODL(collName, modelBytes).assetID;

            // Without a COLL table / entry, ApplyImportedCollisionBytes must fail and must NOT orphan *_COLL.
            Assert.False(editor.ApplyImportedCollisionBytes(modelBytes));
            Assert.False(archiveEditor.archive.ContainsAsset(expectedCollId));

            // Create a COLL entry for the model, then import collision bytes -> must succeed and add *_COLL.
            var collHost = archiveEditor.archive.TableManager.GetCOLLHost(true);
            var evilColl = Assert.IsType<EvilHop.Assets.CollisionTableAsset>(collHost.EvilHopAsset);
            evilColl.Entries.Add(new EvilHop.Assets.CollisionTableAsset.Entry { ModelId = new AssetId(model.assetID) });

            Assert.True(editor.ApplyImportedCollisionBytes(modelBytes));
            Assert.True(archiveEditor.archive.ContainsAsset(expectedCollId));
            Assert.Equal(expectedCollId, evilColl.Entries.Single(e => e.ModelId.Value == model.assetID).CollisionModelId.Value);
        });
    }

    [Fact]
    public void InternalModelEditor_HeaderEditGuard_BlocksBusyAndArchiveSwap()
    {
        RunOnSta(() =>
        {
            byte[] modelBytes = SerializeClumpBytes(AtomicFlags.Render);
            var model = new AssetMODL("header_guard_modl", modelBytes);
            var editedHost = AssetHost.FromLegacy(new AssetMODL("header_guard_modl_edited", modelBytes), Platform.GameCube);

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            archiveEditor.archive.AddNewAsset(model, archiveEditor.archive.GetOrCreateLayerOfType(LayerType.Model));

            using var editor = new InternalModelEditor(model, archiveEditor);
            var coordinator = GetPrivateField<AsyncProgressCoordinator>(editor, "progressCoordinator");
            var activeGateField = typeof(AsyncProgressCoordinator).GetField("activeGate", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(activeGateField);

            int editCalls = 0;
            int openCalls = 0;
            activeGateField.SetValue(coordinator, 1);
            try
            {
                Assert.False(editor.TryEditHeaderWithModalGuard(
                    _ => { editCalls++; return editedHost; },
                    _ => openCalls++));
            }
            finally
            {
                activeGateField.SetValue(coordinator, 0);
            }
            Assert.Equal(0, editCalls);
            Assert.Equal(0, openCalls);

            // Archive swap during EditHeader blocks opening the replacement editor.
            var originalArchive = archiveEditor.archive;
            Assert.False(editor.TryEditHeaderWithModalGuard(
                _ =>
                {
                    editCalls++;
                    archiveEditor.archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "modl_swapped_archive", false, false, false);
                    return editedHost;
                },
                _ => openCalls++));
            Assert.Equal(1, editCalls);
            Assert.Equal(0, openCalls);

            // Unchanged archive opens the replacement editor.
            archiveEditor.archive = originalArchive;
            AssetHost openedHost = null;
            Assert.True(editor.TryEditHeaderWithModalGuard(
                _ => { editCalls++; return editedHost; },
                h => { openCalls++; openedHost = h; }));
            Assert.Equal(2, editCalls);
            Assert.Equal(1, openCalls);
            Assert.Same(editedHost, openedHost);
        });
    }

    #endregion

    #region InternalSoundEditor

    [Fact]
    public void InternalSoundEditor_SampleRateHelper_NonModalRefreshError_AndTransactionBeforeMutation()
    {
        Assert.Equal(0, SoundEditorCoordinator.ResolveImportSampleRate(false, 44100));
        Assert.Equal(32000, SoundEditorCoordinator.ResolveImportSampleRate(true, 32000));

        RunOnSta(() =>
        {
            using var archiveEditor = CreateArchiveEditor(Platform.PlayStation2, GameVersion.BFBB);
            var sndi = new SoundInfoAsset
            {
                Id = new AssetId(BKDRHash.Calculate("sound_info")),
                Name = "sound_info"
            };
            archiveEditor.archive.AddNewAssetHost(
                AssetHost.FromEvilHop(sndi, GameVersion.BFBB, Platform.PlayStation2),
                archiveEditor.archive.GetOrCreateLayerOfType(LayerType.Default));

            var sound = new AssetSound("missing_entry_sound", AssetType.Sound, GameVersion.BFBB, Platform.PlayStation2, new byte[64]);
            archiveEditor.archive.AddNewAsset(sound, archiveEditor.archive.GetOrCreateLayerOfType(LayerType.Default));

            // Construction calls RefreshPropertyGrid(); missing SNDI entry must NOT block on MessageBox and must set status label.
            using var editor = new InternalSoundEditor(sound, archiveEditor);
            var statusLabel = GetPrivateField<ToolStripStatusLabel>(editor, "importSoundStatusLabel");
            var soundGrid = GetPrivateField<PropertyGrid>(editor, "propertyGridSoundData");

            Assert.Null(soundGrid.SelectedObject);
            Assert.False(string.IsNullOrWhiteSpace(statusLabel.Text));

            // Verify ApplyRawImport starts a transaction BEFORE mutating asset.Data.
            byte[] originalData = sound.Data;
            byte[] newData = [1, 2, 3, 4, 5, 6, 7, 8];
            bool sawOriginalDataAtTransactionBegin = false;
            int beginCount = 0;
            int endCount = 0;

            archiveEditor.TransactionBegin += () =>
            {
                beginCount++;
                sawOriginalDataAtTransactionBegin = ReferenceEquals(sound.Data, originalData);
            };
            archiveEditor.TransactionEnd += () => endCount++;

            editor.ApplyRawImport(newData, sendToSndi: false, ps2Looping: false);

            Assert.Equal(1, beginCount);
            Assert.Equal(1, endCount);
            Assert.True(sawOriginalDataAtTransactionBegin);
            Assert.Same(newData, sound.Data);
        });
    }

    #endregion

    #region InternalFlyEditor

    [Fact]
    public void InternalFlyEditor_RecordTogglesButtonAdd_GetViewSkipsNoOp_AndNullRendererIsSafe()
    {
        RunOnSta(() =>
        {
            var previousRenderer = Program.Renderer;
            try
            {
                Program.Renderer = null;

                var fly = WaveBTestFixtures.CreateFlyHost("fly_test");
                int changedCount = 0;
                fly.AssetPropertyChanged += _ => changedCount++;

                using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
                using var editor = new InternalFlyEditor(fly, archiveEditor);
                editor.Show();

                var buttonAdd = GetPrivateField<Button>(editor, "buttonAdd");
                var buttonPlay = GetPrivateField<Button>(editor, "buttonPlay");
                var buttonRecord = GetPrivateField<Button>(editor, "buttonRecord");
                var buttonGetPos = GetPrivateField<Button>(editor, "buttonGetPos");
                var listBox = GetPrivateField<ListBox>(editor, "listBoxFlyEntries");

                // Clicking Get View with SelectedIndex == -1 must NOT raise PropertyChanged.
                Assert.Equal(-1, listBox.SelectedIndex);
                buttonGetPos.PerformClick();
                Assert.Equal(0, changedCount);

                // Clicking Record or Preview with null Program.Renderer must leave state and buttons unchanged.
                Assert.True(buttonAdd.Enabled);
                buttonRecord.PerformClick();
                Assert.True(buttonAdd.Enabled);
                Assert.False(editor.IsRecording);
                Assert.Equal("Start Recording", buttonRecord.Text);

                buttonPlay.PerformClick();
                Assert.True(buttonAdd.Enabled);
                Assert.False(editor.IsPlaying);
                Assert.Equal("Play", buttonPlay.Text);

                // Closing editor with null Program.Renderer must not throw.
                Assert.Null(Record.Exception(() => editor.Close()));
            }
            finally
            {
                Program.Renderer = previousRenderer;
            }
        });
    }

    #endregion

    #region InternalTextureEditor

    [Fact]
    public void InternalTextureEditor_FormClosing_DisposesImportCoordinator()
    {
        RunOnSta(() =>
        {
            var texNative = new TextureNative_0015
            {
                textureNativeStruct = new TextureNativeStruct_0001
                {
                    platformType = TexturePlatformID.PCD3D8,
                    textureName = "tex_close_test",
                    alphaName = "",
                    width = 1,
                    height = 1,
                    bitDepth = 32,
                    mipMapCount = 1,
                    type = 4,
                    rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                    hasAlpha = true,
                    mipMaps = [new MipMapEntry(4, [0xFF, 0x00, 0x00, 0xFF])]
                },
                textureNativeExtension = new Extension_0003()
            };
            byte[] txdData = ReadFileMethods.ExportRenderWareFile(
                new TextureDictionary_0016([texNative]),
                new RWVersion(3, 5, 0, 0));

            var rwtx = new AssetRWTX("tex_close_test", txdData);
            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new InternalTextureEditor(rwtx, archiveEditor);

            var coordinator = GetPrivateField<AsyncProgressCoordinator>(editor, "importCoordinator");
            var disposedField = typeof(AsyncProgressCoordinator).GetField("disposed", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(coordinator);
            Assert.NotNull(disposedField);
            Assert.False((bool)disposedField.GetValue(coordinator));

            editor.Show();
            editor.Close();
            Application.DoEvents();

            Assert.True((bool)disposedField.GetValue(coordinator));
        });
    }

    #endregion

    #region Helpers

    private sealed class HeadlessNoOpProgressDialogFactory : IProgressDialogFactory
    {
        public static readonly HeadlessNoOpProgressDialogFactory Instance = new();
        public IProgressDialog Create(string title, bool cancellable) => null;
    }

    private sealed class BusyGuardTestEditor(Asset asset, ArchiveEditor archiveEditor) : InternalEditor(asset, archiveEditor)
    {
        public bool SimulatedBusy;
        protected internal override bool IsModalActionBusy => SimulatedBusy;
    }

    private sealed class CancelableTestEditor : InternalEditor
    {
        public bool CancelClose;
        public int RefreshCount { get; private set; }

        public CancelableTestEditor(Asset asset, ArchiveEditor archiveEditor) : base(asset, archiveEditor)
        {
            FormClosing += (_, e) =>
            {
                if (CancelClose)
                    e.Cancel = true;
            };
        }

        public override void RefreshPropertyGrid()
        {
            RefreshCount++;
        }
    }

    private static ArchiveEditor CreateArchiveEditor(Platform platform, GameVersion game) =>
        new(null, null)
        {
            archive = new Archive(platform, game, DateTime.Now, "internal_editor_test", false, false, false),
        };

    private static byte[] SerializeClumpBytes(params AtomicFlags[] flags)
    {
        var atomics = flags
            .Select(f => new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, 0, f),
                atomicExtension = new Extension_0003(Array.Empty<RWSection>())
            })
            .ToArray();

        var clump = new Clump_0010(
            new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>()),
            new GeometryList_001A(Array.Empty<Geometry_000F>()),
            atomics,
            new Extension_0003(Array.Empty<RWSection>()));

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return (T)field.GetValue(target);
    }

    private static void WaitWithDoEvents(Task task, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (!task.IsCompleted && sw.Elapsed < timeout)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, "Async WinForms task did not complete within timeout.");
        task.GetAwaiter().GetResult();
    }

    private static T WaitWithDoEvents<T>(Task<T> task, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (!task.IsCompleted && sw.Elapsed < timeout)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, "Async WinForms task did not complete within timeout.");
        return task.GetAwaiter().GetResult();
    }

    private static void RunOnSta(Action action, TimeSpan? timeout = null)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);

            var previousSyncContext = SynchronizationContext.Current;
            using var winFormsSyncContext = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(winFormsSyncContext);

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
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                Program.ArchiveManager = previousArchiveManager;
                Program.NameRepository = previousNameRepository;
                Program.UndoBuffer = previousUndoBuffer;
                SynchronizationContext.SetSynchronizationContext(previousSyncContext);
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(timeout ?? TimeSpan.FromSeconds(30)), "STA test did not complete within timeout.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    #endregion
}
