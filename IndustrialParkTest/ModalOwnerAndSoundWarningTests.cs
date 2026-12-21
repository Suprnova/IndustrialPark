using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

public class ModalOwnerAndSoundWarningTests
{
    private sealed class StubWindow(IntPtr handle) : IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

    private sealed class ThrowingWindow : IWin32Window
    {
        public IntPtr Handle => throw new ObjectDisposedException(nameof(ThrowingWindow));
    }

    #region ModalOwnerResolver

    [Fact]
    public void ModalOwnerResolver_PrefersLivePreferredOwner_ThenActiveForm_ThenMainForm_ThenNull()
    {
        var preferred = new StubWindow(new IntPtr(101));
        var active = new StubWindow(new IntPtr(202));
        var main = new StubWindow(new IntPtr(303));

        Assert.Same(preferred, ModalOwnerResolver.Resolve(preferred, () => active, () => main));
        Assert.Same(active, ModalOwnerResolver.Resolve(null, () => active, () => main));
        Assert.Same(main, ModalOwnerResolver.Resolve(null, () => null, () => main));
        Assert.Null(ModalOwnerResolver.Resolve(null, () => null, () => null));
    }

    [Fact]
    public void ModalOwnerResolver_SkipsDisposedForms_ZeroHandles_AndThrowingHandles()
    {
        RunOnSta(() =>
        {
            using var liveForm = new Form();
            var disposedForm = new Form();
            disposedForm.Dispose();

            var zeroHandle = new StubWindow(IntPtr.Zero);
            var throwingWindow = new ThrowingWindow();
            var liveFallback = new StubWindow(new IntPtr(404));

            Assert.True(ModalOwnerResolver.IsLiveOwner(liveForm));
            Assert.False(ModalOwnerResolver.IsLiveOwner(disposedForm));
            Assert.False(ModalOwnerResolver.IsLiveOwner(null));
            Assert.False(ModalOwnerResolver.IsLiveOwner(zeroHandle));
            Assert.False(ModalOwnerResolver.IsLiveOwner(throwingWindow));

            // Disposed preferred form falls back to live active form.
            Assert.Same(liveForm, ModalOwnerResolver.Resolve(disposedForm, () => liveForm, () => liveFallback));

            // Disposed preferred and zero-handle active fall back to live main window.
            Assert.Same(liveFallback, ModalOwnerResolver.Resolve(disposedForm, () => zeroHandle, () => liveFallback));

            // Throwing preferred and disposed active/main return null.
            Assert.Null(ModalOwnerResolver.Resolve(throwingWindow, () => disposedForm, () => disposedForm));
        });
    }

    #endregion

    #region Error Reporter Owner Routing

    [Fact]
    public void WinFormsByteArrayErrorReporter_RoutesResolvedOwnerAndErrorDetails()
    {
        var expectedOwner = new StubWindow(new IntPtr(505));
        IWin32Window capturedOwner = null;
        string capturedText = null;
        string capturedCaption = null;
        MessageBoxButtons capturedButtons = default;
        MessageBoxIcon capturedIcon = default;

        var reporter = new WinFormsByteArrayErrorReporter(
            resolveOwner: () => expectedOwner,
            showMessage: (owner, text, caption, buttons, icon) =>
            {
                capturedOwner = owner;
                capturedText = text;
                capturedCaption = caption;
                capturedButtons = buttons;
                capturedIcon = icon;
            });

        reporter.ReportError("Import Error", "Failed to read file", new InvalidOperationException("boom"));

        Assert.Same(expectedOwner, capturedOwner);
        Assert.Equal("Failed to read file", capturedText);
        Assert.Equal("Import Error", capturedCaption);
        Assert.Equal(MessageBoxButtons.OK, capturedButtons);
        Assert.Equal(MessageBoxIcon.Error, capturedIcon);
    }

    [Fact]
    public void WinFormsCollectionEditorErrorReporter_RoutesResolvedOwnerAndMessage()
    {
        var expectedOwner = new StubWindow(new IntPtr(606));
        IWin32Window capturedOwner = null;
        string capturedMessage = null;

        var reporter = new WinFormsCollectionEditorErrorReporter(
            resolveOwner: () => expectedOwner,
            showMessage: (owner, message) =>
            {
                capturedOwner = owner;
                capturedMessage = message;
            });

        reporter.ReportError("Unable to update collection: invalid entry");

        Assert.Same(expectedOwner, capturedOwner);
        Assert.Equal("Unable to update collection: invalid entry", capturedMessage);
    }

    #endregion

    #region SoundInfoPs2Wrapper Warning Decoupling

    [Fact]
    public void SoundInfoPs2Wrapper_StreamEdits_InvokeCallbackOnlyWhenStreamAndValidationPasses()
    {
        var entry = new EntrySoundInfo_PS2 { Version = 3, DataSize = 64 };
        var warnings = new List<string>();
        var wrapper = new SoundInfoPs2Wrapper(entry, new byte[80], isStream: true, warnings.Add);

        // Valid StartLoopBlock, EndLoopBlock, and IsLooped mutations each report the warning once.
        wrapper.EndLoopBlock = 3;
        wrapper.StartLoopBlock = 1;
        wrapper.IsLooped = false;
        wrapper.IsLooped = true;

        Assert.Equal(4, warnings.Count);
        Assert.All(warnings, msg => Assert.Equal(SoundInfoPs2Wrapper.StreamLoopWarningMessage, msg));
        Assert.True(wrapper.IsLooped);
        Assert.Equal(0, wrapper.StartLoopBlock);
        Assert.Equal(3, wrapper.EndLoopBlock);
    }

    [Fact]
    public void SoundInfoPs2Wrapper_NonStreamEdits_NeverInvokeWarningCallback()
    {
        var entry = new EntrySoundInfo_PS2 { Version = 3, DataSize = 64 };
        var warnings = new List<string>();
        var wrapper = new SoundInfoPs2Wrapper(entry, new byte[80], isStream: false, warnings.Add);

        wrapper.EndLoopBlock = 2;
        wrapper.StartLoopBlock = 1;
        wrapper.IsLooped = false;
        wrapper.IsLooped = true;

        Assert.Empty(warnings);
        Assert.True(wrapper.IsLooped);
    }

    [Fact]
    public void SoundInfoPs2Wrapper_StreamEdits_WithNullCallback_DoNotThrowOrBlock()
    {
        var entry = new EntrySoundInfo_PS2 { Version = 3, DataSize = 64 };
        var wrapper = new SoundInfoPs2Wrapper(entry, new byte[80], isStream: true);

        wrapper.EndLoopBlock = 3;
        wrapper.StartLoopBlock = 1;
        Assert.Equal(1, wrapper.StartLoopBlock);
        Assert.Equal(3, wrapper.EndLoopBlock);

        wrapper.IsLooped = false;
        Assert.False(wrapper.IsLooped);
        wrapper.IsLooped = true;
        Assert.True(wrapper.IsLooped);
    }

    [Fact]
    public void SoundInfoPs2Wrapper_StreamEdits_DoNotInvokeCallback_OnOutOfRangeOrShortDataGuards()
    {
        var entry = new EntrySoundInfo_PS2 { Version = 3, DataSize = 64 };
        var warnings = new List<string>();
        var wrapper = new SoundInfoPs2Wrapper(entry, new byte[80], isStream: true, warnings.Add);

        // Set a valid initial range so Start > End and End < Start guards can be exercised.
        wrapper.EndLoopBlock = 2;
        wrapper.StartLoopBlock = 1;
        warnings.Clear();

        Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.StartLoopBlock = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.StartLoopBlock = wrapper.NumBlocks);
        Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.StartLoopBlock = 3);
        Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.EndLoopBlock = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.EndLoopBlock = wrapper.NumBlocks);
        Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.EndLoopBlock = 0);
        Assert.Empty(warnings);

        // Short/null SoundData guards must return early without invoking callback.
        foreach (byte[] shortData in new byte[][] { null, [], new byte[15], new byte[16], new byte[31] })
        {
            var shortWrapper = new SoundInfoPs2Wrapper(entry, shortData, isStream: true, warnings.Add);
            shortWrapper.IsLooped = true;
            shortWrapper.IsLooped = false;
            Assert.Throws<ArgumentOutOfRangeException>(() => shortWrapper.StartLoopBlock = 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => shortWrapper.EndLoopBlock = 1);
        }

        // 32 bytes -> NumBlocks == 1 (< 2): IsLooped = true guard must return early without invoking callback.
        var oneBlockWrapper = new SoundInfoPs2Wrapper(entry, new byte[32], isStream: true, warnings.Add);
        Assert.Equal(1, oneBlockWrapper.NumBlocks);
        oneBlockWrapper.IsLooped = true;
        Assert.False(oneBlockWrapper.IsLooped);
        Assert.Empty(warnings);
    }

    #endregion

    #region SoundEditorCoordinator.BuildDisplaySnapshot Callback Threading

    [Theory]
    [InlineData(true, AssetType.StreamingSound, true)]
    [InlineData(true, AssetType.Sound, false)]
    [InlineData(false, AssetType.StreamingSound, true)]
    [InlineData(false, AssetType.Sound, false)]
    public void SoundEditorCoordinator_BuildDisplaySnapshot_ThreadsStreamLoopWarningCallback(
        bool useEvilHop,
        AssetType assetType,
        bool expectWarning)
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            false,
            false,
            false,
            HeadlessArchiveHost.Instance);

        if (!useEvilHop)
        {
            int sndiLayer = archive.GetOrCreateLayerOfType(LayerType.SoundTable);
            var legacySndi = new AssetSNDI_PS2("sound_info");
            legacySndi.SetGame(GameVersion.BFBB);
            archive.AddNewAssetHost(AssetHost.FromLegacy(legacySndi, Platform.PlayStation2), sndiLayer);
        }

        int soundLayer = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        byte[] rawVag = BuildSyntheticPs2Vag(payloadLength: 80);
        var sound = new AssetSound("ps2_warning_test", assetType, GameVersion.BFBB, Platform.PlayStation2, rawVag);
        archive.AddNewAsset(sound, soundLayer);
        archive.SoundManager.AddToSoundInfo(sound);

        AssetHost sndiHost = archive.TableManager.GetSNDIHost(create: false);
        Assert.NotNull(sndiHost);
        Assert.Equal(useEvilHop, sndiHost.IsEvilHopBacked);

        var warnings = new List<string>();
        var snapshot = SoundEditorCoordinator.BuildDisplaySnapshot(sndiHost, sound, warnings.Add);
        var wrapper = Assert.IsType<SoundInfoPs2Wrapper>(snapshot.SelectedObject);

        wrapper.IsLooped = true;
        wrapper.StartLoopBlock = 1;
        wrapper.EndLoopBlock = 3;

        if (expectWarning)
        {
            Assert.Equal(3, warnings.Count);
            Assert.All(warnings, msg => Assert.Equal(SoundInfoPs2Wrapper.StreamLoopWarningMessage, msg));
        }
        else
        {
            Assert.Empty(warnings);
        }

        // Also verify direct legacy Asset overload threads the callback.
        if (!useEvilHop)
        {
            var legacyWarnings = new List<string>();
            var legacySnapshot = SoundEditorCoordinator.BuildDisplaySnapshot(sndiHost.LegacyAsset, sound, legacyWarnings.Add);
            var legacyWrapper = Assert.IsType<SoundInfoPs2Wrapper>(legacySnapshot.SelectedObject);
            legacyWrapper.IsLooped = false;

            if (expectWarning)
            {
                Assert.Single(legacyWarnings);
                Assert.Equal(SoundInfoPs2Wrapper.StreamLoopWarningMessage, legacyWarnings[0]);
            }
            else
            {
                Assert.Empty(legacyWarnings);
            }
        }
    }

    private static byte[] BuildSyntheticPs2Vag(uint sampleRate = 22050, string trackName = "TEST_VAG", int payloadLength = 80)
    {
        byte[] body = new byte[payloadLength];
        for (int i = 16; i < body.Length; i++)
            body[i] = (byte)(i & 0xFF);

        byte[] header = new byte[0x30];
        header[0] = (byte)'V';
        header[1] = (byte)'A';
        header[2] = (byte)'G';
        header[3] = (byte)'p';
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), 3u);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(12, 4), (uint)body.Length);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16, 4), sampleRate);
        byte[] nameBytes = Encoding.ASCII.GetBytes(trackName.PadRight(16, '\0'));
        Buffer.BlockCopy(nameBytes, 0, header, 32, 16);

        return [.. header, .. body];
    }

    private static void RunOnSta(Action action, TimeSpan? timeout = null)
    {
        ExceptionDispatchInfo captured = null;
        var thread = new Thread(() =>
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(timeout ?? TimeSpan.FromSeconds(30)), "STA test did not complete within timeout.");
        captured?.Throw();
    }

    #endregion
}
