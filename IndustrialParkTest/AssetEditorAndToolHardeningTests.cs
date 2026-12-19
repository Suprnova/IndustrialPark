using DiscordRPC;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Scripting;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class AssetEditorAndToolHardeningTests
{
    #region InternalSoundEditor duration guards

    [Fact]
    public void TryCalculateDuration_RejectsZeroNegativeNonFiniteAndOverflow()
    {
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(1000, 0));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(1000, -44100));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(-1, 44100));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(double.NaN, 44100));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(1000, double.NaN));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(double.PositiveInfinity, 44100));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(1000, double.PositiveInfinity));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(double.MaxValue, 1));

        Assert.Equal("Length: Unknown", SoundEditorCoordinator.FormatSoundLength(null));
    }

    [Fact]
    public void CalculateSoundDuration_AllFourAudioEntryTypes_HandleZeroNegativeNullAndValidRates()
    {
        // Null entries
        Assert.Null(SoundEditorCoordinator.CalculateSoundDuration((EntrySoundInfo_XBOX)null));
        Assert.Null(SoundEditorCoordinator.CalculateSoundDuration((EntrySoundInfo_PS2)null));
        Assert.Null(SoundEditorCoordinator.CalculateSoundDuration((EntrySoundInfo_GCN_V1)null));
        Assert.Null(SoundEditorCoordinator.CalculateSoundDuration((FSB3_SampleHeader)null));

        // XBOX
        Assert.Null(SoundEditorCoordinator.CalculateSoundDuration(new EntrySoundInfo_XBOX { dataSize = 44100, nAvgBytesPerSec = 0 }));
        Assert.Null(SoundEditorCoordinator.CalculateSoundDuration(new EntrySoundInfo_XBOX { dataSize = 44100, nAvgBytesPerSec = -100 }));
        Assert.Null(SoundEditorCoordinator.CalculateSoundDuration(new EntrySoundInfo_XBOX { dataSize = -10, nAvgBytesPerSec = 44100 }));
        var xboxValid = SoundEditorCoordinator.CalculateSoundDuration(new EntrySoundInfo_XBOX { dataSize = 88200, nAvgBytesPerSec = 44100 });
        Assert.Equal(TimeSpan.FromSeconds(2), xboxValid);
        Assert.Equal("Length: 00:02.000", SoundEditorCoordinator.FormatSoundLength(xboxValid));

        // PS2
        Assert.Null(SoundEditorCoordinator.CalculateSoundDuration(new EntrySoundInfo_PS2 { DataSize = 0x100, SampleRate = 0 }));
        var ps2Valid = SoundEditorCoordinator.CalculateSoundDuration(new EntrySoundInfo_PS2 { DataSize = 0x10 * 1000, SampleRate = 28000 });
        Assert.Equal(TimeSpan.FromSeconds(1), ps2Valid);

        // GCN V1
        Assert.Null(SoundEditorCoordinator.CalculateSoundDuration(new EntrySoundInfo_GCN_V1 { num_samples = 32000, sample_rate = 0 }));
        var gcnValid = SoundEditorCoordinator.CalculateSoundDuration(new EntrySoundInfo_GCN_V1 { num_samples = 48000, sample_rate = 32000 });
        Assert.Equal(TimeSpan.FromSeconds(1.5), gcnValid);

        // FSB3
        Assert.Null(SoundEditorCoordinator.CalculateSoundDuration(new FSB3_SampleHeader { LengthSamples = 44100, Frequency = 0 }));
        Assert.Null(SoundEditorCoordinator.CalculateSoundDuration(new FSB3_SampleHeader { LengthSamples = 44100, Frequency = -44100 }));
        Assert.Null(SoundEditorCoordinator.CalculateSoundDuration(new FSB3_SampleHeader { LengthSamples = -1, Frequency = 44100 }));
        var fsbValid = SoundEditorCoordinator.CalculateSoundDuration(new FSB3_SampleHeader { LengthSamples = 22050, Frequency = 44100 });
        Assert.Equal(TimeSpan.FromSeconds(0.5), fsbValid);
    }

    #endregion

    #region TextureConverter & TextureIOHelper unified lock and temp file cleanup

    [Fact]
    public async Task TextureIOHelper_UnifiedConverterLock_MutuallyExcludesSyncAndAsyncConversions()
    {
        var previousSync = TextureIOHelper.ExternalConversionSyncOverride;
        var previousAsync = TextureIOHelper.ExternalConversionAsyncOverride;

        int activeCount = 0;
        int maxConcurrency = 0;
        var syncEntered = new ManualResetEventSlim(false);
        var releaseSync = new ManualResetEventSlim(false);

        try
        {
            TextureIOHelper.ExternalConversionSyncOverride = (_, _, _, _) =>
            {
                int current = Interlocked.Increment(ref activeCount);
                if (current > maxConcurrency)
                    maxConcurrency = current;
                syncEntered.Set();
                releaseSync.Wait(TimeSpan.FromSeconds(5));
                Interlocked.Decrement(ref activeCount);
            };

            TextureIOHelper.ExternalConversionAsyncOverride = async (_, _, _, _, ct) =>
            {
                int current = Interlocked.Increment(ref activeCount);
                if (current > maxConcurrency)
                    maxConcurrency = current;
                await Task.Delay(25, ct);
                Interlocked.Decrement(ref activeCount);
            };

            Task syncTask = Task.Run(() => TextureIOHelper.PerformTXDConversionExternal(), TestContext.Current.CancellationToken);
            Assert.True(syncEntered.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

            Task asyncTask = TextureIOHelper.PerformTXDConversionExternalAsync(cancellationToken: TestContext.Current.CancellationToken);

            // Give the async caller time to attempt acquiring the shared lock.
            await Task.Delay(50, TestContext.Current.CancellationToken);
            Assert.False(asyncTask.IsCompleted);
            Assert.Equal(1, Volatile.Read(ref activeCount));

            releaseSync.Set();
            await Task.WhenAll(syncTask, asyncTask);

            Assert.Equal(1, maxConcurrency);
            Assert.Equal(0, Volatile.Read(ref activeCount));
        }
        finally
        {
            releaseSync.Set();
            TextureIOHelper.ExternalConversionSyncOverride = previousSync;
            TextureIOHelper.ExternalConversionAsyncOverride = previousAsync;
            syncEntered.Dispose();
            releaseSync.Dispose();
        }
    }

    [Fact]
    public async Task TextureConverter_GetTextureAsBitmapAsync_DecodesNativeAndRespectsCancellation()
    {
        var native = CreatePcRgbaTexture("async_native", 2, 2, [0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 255, 255, 255, 255, 255]);

        using var bitmap = await TextureConverter.GetTextureAsBitmapAsync(native, TestContext.Current.CancellationToken);
        Assert.Equal(2, bitmap.Width);
        Assert.Equal(2, bitmap.Height);
        Assert.Equal(System.Drawing.Color.FromArgb(255, 255, 0, 0), bitmap.GetPixel(0, 0));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => TextureConverter.GetTextureAsBitmapAsync(native, cts.Token));
    }

    [Fact]
    public async Task TextureConverter_GetTextureAsBitmapAsync_FallbackCleansUpTempFilesOnSuccessAndFailure()
    {
        string tempResources = Path.Combine(Path.GetTempPath(), "ip_tex_hardening_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempResources);

        var previousHost = ArchiveHostDefaults.Current;
        var previousAsync = TextureIOHelper.ExternalConversionAsyncOverride;

        try
        {
            ArchiveHostDefaults.Current = new TestArchiveHost(previousHost, new TestResourcesProvider(tempResources));

            var fallbackTexture = CreateFallbackXboxTexture("fallback_tex");

            // 1. Failure path: external converter throws after temp input file is written.
            TextureIOHelper.ExternalConversionAsyncOverride = (_, _, _, _, _) =>
            {
                Assert.True(File.Exists(TextureIOHelper.pathToGcTXD));
                File.WriteAllBytes(TextureIOHelper.pathToPcTXD, [1, 2, 3, 4]);
                throw new IOException("Simulated txdgen failure");
            };

            await Assert.ThrowsAsync<IOException>(() => TextureConverter.GetTextureAsBitmapAsync(fallbackTexture, TestContext.Current.CancellationToken));
            Assert.False(File.Exists(TextureIOHelper.pathToGcTXD));
            Assert.False(File.Exists(TextureIOHelper.pathToPcTXD));

            // 2. Success path: external converter writes converted PC TXD with expected texture name.
            TextureIOHelper.ExternalConversionAsyncOverride = (_, _, _, _, _) =>
            {
                Assert.True(File.Exists(TextureIOHelper.pathToGcTXD));
                var convertedPc = CreatePcRgbaTexture(
                    "ip_00000000",
                    1,
                    1,
                    [0x10, 0x20, 0x30, 0xFF]);
                byte[] pcTxd = ReadFileMethods.ExportRenderWareFile(
                    new TextureDictionary_0016([convertedPc]),
                    new RWVersion(3, 5, 0, 0));
                File.WriteAllBytes(TextureIOHelper.pathToPcTXD, pcTxd);
                return Task.CompletedTask;
            };

            using var bitmap = await TextureConverter.GetTextureAsBitmapAsync(fallbackTexture, TestContext.Current.CancellationToken);
            Assert.Equal(1, bitmap.Width);
            Assert.Equal(1, bitmap.Height);
            Assert.False(File.Exists(TextureIOHelper.pathToGcTXD));
            Assert.False(File.Exists(TextureIOHelper.pathToPcTXD));
        }
        finally
        {
            TextureIOHelper.ExternalConversionAsyncOverride = previousAsync;
            ArchiveHostDefaults.Current = previousHost;
            try
            {
                if (Directory.Exists(tempResources))
                    Directory.Delete(tempResources, recursive: true);
            }
            catch
            {
            }
        }
    }

    [Fact]
    public void TextureEditorCoordinator_ComputeTexturePixelFingerprint_IgnoresMetadataAndDetectsPixelChanges()
    {
        var tex = CreatePcRgbaTexture("meta_a", 2, 2, new byte[16]);
        byte[] fp1 = TextureEditorCoordinator.ComputeTexturePixelFingerprint(tex);

        // Metadata-only edits should not change the pixel fingerprint.
        tex.textureNativeStruct.textureName = "meta_b";
        tex.textureNativeStruct.alphaName = "alpha_b";
        tex.textureNativeStruct.filterMode = TextureFilterMode.FILTERLINEAR;
        tex.textureNativeStruct.addressModeU = TextureAddressMode.TEXTUREADDRESSCLAMP;
        tex.textureNativeStruct.addressModeV = TextureAddressMode.TEXTUREADDRESSMIRROR;
        byte[] fp2 = TextureEditorCoordinator.ComputeTexturePixelFingerprint(tex);

        Assert.Equal(fp1, fp2);

        // Pixel data edit must change the fingerprint.
        tex.textureNativeStruct.mipMaps[0].data[0] = 0x7F;
        byte[] fp3 = TextureEditorCoordinator.ComputeTexturePixelFingerprint(tex);

        Assert.NotEqual(fp1, fp3);
    }

    #endregion

    #region RemoteControl bounded timeout, cancellation, and disposal

    [Fact]
    public void RemoteControl_CloseDolphin_EnforcesBoundedTimeoutAndDisposesAllProcesses()
    {
        var previousController = RemoteControl.ProcessController;
        try
        {
            var exitedProcess = new FakeManagedProcess { HasExitedValue = true };
            var hungProcess = new FakeManagedProcess { HasExitedValue = false, WaitForExitSyncResult = false };
            var controller = new FakeProcessController([exitedProcess, hungProcess]);
            RemoteControl.ProcessController = controller;

            bool closed = RemoteControl.CloseDolphin(TimeSpan.FromMilliseconds(50));

            Assert.False(closed);
            Assert.Equal(0, exitedProcess.CloseMainWindowCalls);
            Assert.Equal(1, hungProcess.CloseMainWindowCalls);
            Assert.True(exitedProcess.Disposed);
            Assert.True(hungProcess.Disposed);
        }
        finally
        {
            RemoteControl.ProcessController = previousController;
        }
    }

    [Fact]
    public async Task RemoteControl_CloseDolphinAsync_AndExecuteDolAsync_PropagateCancellationTimeoutAndDisposeProcesses()
    {
        var previousController = RemoteControl.ProcessController;
        try
        {
            // 1. Timeout returns false in CloseDolphinAsync and throws TimeoutException in ExecuteDolAsync.
            var hungForClose = new FakeManagedProcess { HasExitedValue = false, NeverExitsAsync = true };
            RemoteControl.ProcessController = new FakeProcessController([hungForClose]);

            bool closed = await RemoteControl.CloseDolphinAsync(TimeSpan.FromMilliseconds(40), TestContext.Current.CancellationToken);
            Assert.False(closed);
            Assert.True(hungForClose.Disposed);

            var hungForExecute = new FakeManagedProcess { HasExitedValue = false, NeverExitsAsync = true };
            var launchController = new FakeProcessController([hungForExecute]);
            RemoteControl.ProcessController = launchController;

            await Assert.ThrowsAsync<TimeoutException>(
                () => RemoteControl.ExecuteDolAsync("game.dol", TimeSpan.FromMilliseconds(40), TestContext.Current.CancellationToken));
            Assert.True(hungForExecute.Disposed);
            Assert.Empty(launchController.StartedProcesses);

            // 2. Caller cancellation propagates OperationCanceledException and disposes enumerated processes.
            var hungForCancel = new FakeManagedProcess { HasExitedValue = false, NeverExitsAsync = true };
            RemoteControl.ProcessController = new FakeProcessController([hungForCancel]);
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => RemoteControl.ExecuteDolAsync("game.dol", TimeSpan.FromSeconds(5), cts.Token));
            Assert.True(hungForCancel.Disposed);

            // 3. Successful ExecuteDolAsync closes Dolphin, starts .dol, and disposes both handles.
            var closingProcess = new FakeManagedProcess { HasExitedValue = false, NeverExitsAsync = false };
            var successController = new FakeProcessController([closingProcess]);
            RemoteControl.ProcessController = successController;

            await RemoteControl.ExecuteDolAsync("game.dol", TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            Assert.Equal(1, closingProcess.CloseMainWindowCalls);
            Assert.True(closingProcess.Disposed);
            Assert.Single(successController.StartedProcesses);
            Assert.True(successController.StartedProcesses[0].Disposed);
            Assert.Equal("game.dol", successController.LastStartInfo.FileName);
            Assert.True(successController.LastStartInfo.UseShellExecute);

            // 4. Non-positive timeout is rejected.
            Assert.Throws<ArgumentOutOfRangeException>(() => RemoteControl.CloseDolphin(TimeSpan.Zero));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => RemoteControl.CloseDolphinAsync(TimeSpan.Zero, TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => RemoteControl.ExecuteDolAsync("game.dol", TimeSpan.Zero, TestContext.Current.CancellationToken));
        }
        finally
        {
            RemoteControl.ProcessController = previousController;
        }
    }

    #endregion

    #region DiscordRPCController lifecycle cleanup and null guard

    [Fact]
    public void DiscordRPCController_ToggleAndReinitialize_DisposesPriorClientAndTimer_AndGuardsNullArchiveEditor()
    {
        RunOnSta(() =>
        {
            var previousFactory = DiscordRPCController.ClientFactory;
            var previousAutoInit = DiscordRPCController.AutoInitializeClient;
            var previousProvider = DiscordRPCController.ArchiveEditorsProvider;
            List<ArchiveEditor> previousArchiveEditors = null;

            var createdClients = new List<DiscordRpcClient>();
            try
            {
                DiscordRPCController.ArchiveEditorsProvider = () => null;
                previousArchiveEditors = DiscordRPCController.archiveEditors;
                DiscordRPCController.CleanupResources();
                DiscordRPCController.AutoInitializeClient = false;
                DiscordRPCController.ClientFactory = () =>
                {
                    var client = new DiscordRpcClient("000000000000000000");
                    createdClients.Add(client);
                    return client;
                };
                DiscordRPCController.archiveEditors = new List<ArchiveEditor>();

                // Enable #1
                DiscordRPCController.ToggleDiscordRichPresence(true);
                var firstClient = DiscordRPCController.client;
                var firstTimer = DiscordRPCController.timer1;
                Assert.NotNull(firstClient);
                Assert.NotNull(firstTimer);
                Assert.True(firstTimer.Enabled);

                // SetPresence with null archiveEditor and empty archiveEditors must not throw.
                var ex = Record.Exception(() => DiscordRPCController.SetPresence(idling: false, archiveEditor: null));
                Assert.Null(ex);

                // SetPresence and GetActiveWindow with null archiveEditors must not throw.
                DiscordRPCController.archiveEditors = null;
                Assert.Null(DiscordRPCController.archiveEditors);
                Assert.Null(Record.Exception(() => DiscordRPCController.SetPresence(idling: false, archiveEditor: null)));
                Assert.Null(Record.Exception(() => DiscordRPCController.GetActiveWindow()));
                DiscordRPCController.archiveEditors = new List<ArchiveEditor>();

                // Re-enable #2 without disabling first must dispose prior client & timer.
                DiscordRPCController.ToggleDiscordRichPresence(true);
                var secondClient = DiscordRPCController.client;
                var secondTimer = DiscordRPCController.timer1;
                Assert.NotSame(firstClient, secondClient);
                Assert.NotSame(firstTimer, secondTimer);
                Assert.True(firstClient.IsDisposed);
                Assert.False(firstTimer.Enabled);
                Assert.False(HasTickSubscribers(firstTimer));

                // Disable must dispose and null-clear both fields.
                DiscordRPCController.ToggleDiscordRichPresence(false);
                Assert.Null(DiscordRPCController.client);
                Assert.Null(DiscordRPCController.timer1);
                Assert.True(secondClient.IsDisposed);
                Assert.False(secondTimer.Enabled);
                Assert.False(HasTickSubscribers(secondTimer));
            }
            finally
            {
                DiscordRPCController.CleanupResources();
                DiscordRPCController.ClientFactory = previousFactory;
                DiscordRPCController.AutoInitializeClient = previousAutoInit;
                DiscordRPCController.archiveEditors = previousArchiveEditors;
                DiscordRPCController.ArchiveEditorsProvider = previousProvider;
            }
        });
    }

    [Fact]
    public void DiscordRPCController_ArchiveEditorsProvider_IsolatesFromProgramArchiveManager()
    {
        var previousArchiveManager = Program.ArchiveManager;
        var previousProvider = DiscordRPCController.ArchiveEditorsProvider;
        List<ArchiveEditor> previousArchiveEditors = null;
        try
        {
            DiscordRPCController.ArchiveEditorsProvider = () => null;
            previousArchiveEditors = DiscordRPCController.archiveEditors;

            Program.ArchiveManager = new ArchiveEditorManager();
            DiscordRPCController.archiveEditors = null;

            Assert.Null(DiscordRPCController.archiveEditors);

            var customList = new List<ArchiveEditor>();
            DiscordRPCController.archiveEditors = customList;
            Assert.Same(customList, DiscordRPCController.archiveEditors);

            DiscordRPCController.archiveEditors = null;
            DiscordRPCController.ArchiveEditorsProvider = null;
            Assert.Same(Program.ArchiveManager.ArchiveEditors, DiscordRPCController.archiveEditors);
        }
        finally
        {
            DiscordRPCController.archiveEditors = previousArchiveEditors;
            DiscordRPCController.ArchiveEditorsProvider = previousProvider;
            Program.ArchiveManager = previousArchiveManager;
        }
    }

    #endregion

    #region InternalAssetEditor tooltip guard

    [Fact]
    public void InternalAssetEditor_ResolveToolTipTarget_HandlesNullButton()
    {
        RunOnSta(() =>
        {
            using var fallbackForm = new Form();
            using var button = new System.Windows.Forms.Button();
            using var menuStrip = new MenuStrip();
            var menuItem = new ToolStripMenuItem("Bake Rotation");
            menuStrip.Items.Add(menuItem);

            // When button is present, prefer button.
            Assert.Same(button, InternalAssetEditor.ResolveToolTipTarget(button, menuItem, fallbackForm));

            // When button is null (EnableAssetToolButtons == false), resolve menu parent instead of null.
            Assert.Same(menuStrip, InternalAssetEditor.ResolveToolTipTarget(null, menuItem, fallbackForm));

            // When both button and menu parent are null, fall back to the form window.
            var detachedMenuItem = new ToolStripMenuItem("Detached");
            Assert.Same(fallbackForm, InternalAssetEditor.ResolveToolTipTarget(null, detachedMenuItem, fallbackForm));
        });
    }

    [Fact]
    public void AssetEditorActionCoordinator_TryPrepareJspInfoGeneration_FiltersMatchingJspsAndCapturesErrors()
    {
        var jspInfo = new AssetJSP_INFO("LEVEL_JSP_INFO", GameVersion.BFBB, Platform.GameCube);
        byte[] matchingData = [0x10, 0x20, 0x30];
        var matchingJsp = new AssetJSP("LEVEL_JSP_1", AssetType.JSP, matchingData);
        var otherJsp = new AssetJSP("LEVEL_JSP_2", AssetType.JSP, [0x99]);
        jspInfo.JSP_AssetIDs = [matchingJsp.assetID];

        bool ok = AssetEditorActionCoordinator.TryPrepareJspInfoGeneration(
            () => jspInfo,
            () => GameVersion.BFBB,
            () => Platform.GameCube,
            () => [matchingJsp, otherJsp],
            out JspInfoGenerationInput input,
            out Exception error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Same(jspInfo, input.TargetAsset);
        Assert.Equal(GameVersion.BFBB, input.Game);
        Assert.Equal(Platform.GameCube, input.Platform);
        Assert.Single(input.JspData);
        Assert.NotSame(matchingData, input.JspData[0]);
        Assert.Equal(new byte[] { 0x10, 0x20, 0x30 }, input.JspData[0]);

        // Mutating the live AssetJSP.Data after preparation does not affect the snapshot
        matchingData[0] = 0xFF;
        Assert.Equal(0x10, input.JspData[0][0]);

        // Null current asset is captured cleanly instead of throwing
        bool nullAssetOk = AssetEditorActionCoordinator.TryPrepareJspInfoGeneration(
            () => null,
            () => GameVersion.BFBB,
            () => Platform.GameCube,
            () => [],
            out _,
            out Exception nullAssetError);
        Assert.False(nullAssetOk);
        Assert.IsType<InvalidOperationException>(nullAssetError);

        // Exceptions during archive/asset lookup are captured cleanly
        bool lookupFailedOk = AssetEditorActionCoordinator.TryPrepareJspInfoGeneration(
            () => jspInfo,
            () => GameVersion.BFBB,
            () => Platform.GameCube,
            () => throw new InvalidOperationException("Archive not loaded"),
            out _,
            out Exception lookupError);
        Assert.False(lookupFailedOk);
        var lookupEx = Assert.IsType<InvalidOperationException>(lookupError);
        Assert.Equal("Archive not loaded", lookupEx.Message);
    }

    [Fact]
    public void AssetEditorActionCoordinator_FormatPasteTransformationError_FormatsMessageWithoutStrayDollarSign()
    {
        string formatted = AssetEditorActionCoordinator.FormatPasteTransformationError("no transformation found");
        Assert.Equal(
            "There was an error pasting the transformation from clipboard: no transformation found. Are you sure you have a transformation copied?",
            formatted);
        Assert.DoesNotContain("$no transformation found", formatted);
    }

    #endregion

    #region ScriptEditorForm font disposal and post-dispose AppendOutput guard

    [Fact]
    public void ScriptEditorForm_DisposesFontsAndGuardsAppendOutputAfterDispose()
    {
        RunOnSta(() =>
        {
            var form = new ScriptEditorForm();
            var scriptFontField = typeof(ScriptEditorForm).GetField("scriptEditorFont", BindingFlags.Instance | BindingFlags.NonPublic);
            var outputFontField = typeof(ScriptEditorForm).GetField("outputFont", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(scriptFontField);
            Assert.NotNull(outputFontField);

            var scriptFont = (Font)scriptFontField.GetValue(form);
            var outputFont = (Font)outputFontField.GetValue(form);
            Assert.NotNull(scriptFont);
            Assert.NotNull(outputFont);
            Assert.True(scriptFont.GetHeight() > 0);
            Assert.True(outputFont.GetHeight() > 0);

            form.Dispose();

            // Calling AppendOutput after disposal must be a safe no-op.
            var appendException = Record.Exception((Action)(() => form.AppendOutput("late log line")));
            Assert.Null(appendException);

            // Both fonts must be disposed (calling GetHeight() on a disposed Font throws).
            Assert.ThrowsAny<Exception>(() => scriptFont.GetHeight());
            Assert.ThrowsAny<Exception>(() => outputFont.GetHeight());
        });
    }

    #endregion

    #region Helpers

    private static TextureNative_0015 CreatePcRgbaTexture(string name, short width, short height, byte[] pixels)
    {
        return new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.PCD3D8,
                textureName = name,
                alphaName = "",
                width = width,
                height = height,
                bitDepth = 32,
                mipMapCount = 1,
                type = 4,
                rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                hasAlpha = true,
                mipMaps = [new MipMapEntry(pixels.Length, pixels)]
            },
            textureNativeExtension = new Extension_0003()
        };
    }

    private static TextureNative_0015 CreateFallbackXboxTexture(string name)
    {
        var raw = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.Xbox,
                textureName = name,
                alphaName = "",
                width = 4,
                height = 4,
                bitDepth = 4,
                mipMapCount = 1,
                type = 4,
                compression = 13,
                mipMaps = [new MipMapEntry(16, new byte[16])]
            },
            textureNativeExtension = new Extension_0003()
        };
        return new TextureNative_0015(raw.GetBytes(new RWVersion(3, 5, 0, 0)));
    }

    private static bool HasTickSubscribers(System.Windows.Forms.Timer timer)
    {
        var field = typeof(System.Windows.Forms.Timer).GetField("_onTimer", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? typeof(System.Windows.Forms.Timer).GetField("onTimer", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field == null)
            return false;
        return field.GetValue(timer) != null;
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

    private sealed class TestArchiveHost : IArchiveHost
    {
        private readonly IArchiveHost inner;

        public TestArchiveHost(IArchiveHost inner, IResourcePathProvider resources)
        {
            this.inner = inner;
            Resources = resources;
        }

        public IArchivePromptService Prompts => inner.Prompts;
        public IArchiveWorkspaceHost Workspace => inner.Workspace;
        public IArchiveDisplaySink Display => inner.Display;
        public IRaycastProvider Raycast => inner.Raycast;
        public IUndoTransactionHost Undo => inner.Undo;
        public IResourcePathProvider Resources { get; }
    }

    private sealed class TestResourcesProvider : IResourcePathProvider
    {
        public TestResourcesProvider(string resourcesFolder)
        {
            ResourcesFolder = resourcesFolder;
        }

        public string ResourcesFolder { get; }
    }

    private sealed class FakeManagedProcess : RemoteControl.IManagedProcess
    {
        public bool HasExitedValue { get; set; }
        public bool WaitForExitSyncResult { get; set; } = true;
        public bool NeverExitsAsync { get; set; }
        public int CloseMainWindowCalls { get; private set; }
        public bool Disposed { get; private set; }

        public bool HasExited => HasExitedValue;

        public bool CloseMainWindow()
        {
            CloseMainWindowCalls++;
            return true;
        }

        public bool WaitForExit(int milliseconds) => WaitForExitSyncResult;

        public Task WaitForExitAsync(CancellationToken cancellationToken)
        {
            if (NeverExitsAsync)
                return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            HasExitedValue = true;
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            Disposed = true;
        }
    }

    private sealed class FakeProcessController : RemoteControl.IProcessController
    {
        private readonly RemoteControl.IManagedProcess[] existingProcesses;

        public FakeProcessController(RemoteControl.IManagedProcess[] existingProcesses)
        {
            this.existingProcesses = existingProcesses;
        }

        public List<FakeManagedProcess> StartedProcesses { get; } = new();
        public ProcessStartInfo LastStartInfo { get; private set; }

        public RemoteControl.IManagedProcess[] GetProcessesByName(string processName) => existingProcesses;

        public RemoteControl.IManagedProcess Start(ProcessStartInfo startInfo)
        {
            LastStartInfo = startInfo;
            var started = new FakeManagedProcess();
            StartedProcesses.Add(started);
            return started;
        }
    }

    #endregion
}
