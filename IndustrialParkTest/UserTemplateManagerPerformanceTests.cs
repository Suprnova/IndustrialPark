using IndustrialPark;
using IndustrialPark.Archives;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace IndustrialParkTest;

public class UserTemplateManagerPerformanceTests
{
    private static List<AssetClipboard> BuildSampleMultiAssetClipboard(int assetCount, int payloadBytesPerAsset)
    {
        var items = new List<AssetClipboard>(assetCount);
        AssetType[] types =
        [
            AssetType.SimpleObject,
            AssetType.Trigger,
            AssetType.Platform,
            AssetType.Marker,
            AssetType.Dynamic
        ];

        for (int i = 0; i < assetCount; i++)
        {
            byte[] payload = new byte[payloadBytesPerAsset];
            for (int b = 0; b < payloadBytesPerAsset; b++)
                payload[b] = (byte)((i * 31 + b) & 0xFF);

            var record = new AssetRecord(
                $"ASSET_{i:D2}_dir/sub:name*",
                types[i % types.Length],
                AssetFlags.SourceFile,
                payload,
                GameVersion.BFBB,
                Platform.GameCube);

            items.Add(new AssetClipboard(record, null, rwVersion: 0x1003FFFF, game: GameVersion.BFBB));
        }

        return items;
    }

    [Fact]
    public void TryExtractTemplateFileNameFromJson_MatchesBuildTemplateFileName_OnMultiAssetTemplates()
    {
        List<AssetClipboard> clipboard = BuildSampleMultiAssetClipboard(assetCount: 4, payloadBytesPerAsset: 256);
        string json = JsonConvert.SerializeObject(clipboard, Formatting.None);

        string expected = UserTemplateManager.BuildTemplateFileName(clipboard);
        bool ok = UserTemplateManager.TryExtractTemplateFileNameFromJson(json, out string actual, out string error);

        Assert.True(ok, error);
        Assert.Null(error);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TryExtractTemplateFileNameFromJson_Handles200CharTruncationIdenticallyToBuildTemplateFileName()
    {
        List<AssetClipboard> clipboard = BuildSampleMultiAssetClipboard(assetCount: 15, payloadBytesPerAsset: 64);
        string json = JsonConvert.SerializeObject(clipboard, Formatting.None);

        string expected = UserTemplateManager.BuildTemplateFileName(clipboard);
        bool ok = UserTemplateManager.TryExtractTemplateFileNameFromJson(json, out string actual, out string error);

        Assert.True(ok, error);
        Assert.Null(error);
        Assert.Equal(200, expected.Length);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TryExtractTemplateFileNameFromJson_HandlesLegacyIntegerAssetTypeAndNullAhdrEntries()
    {
        // Legacy integer ordinal (SimpleObject) + valid string code + null AHDR entry mixed in.
        const string json = "[{\"AHDR\":null},{\"AHDR\":{\"assetType\":\"SIMP\",\"assetName\":\"BOX_01\",\"data\":\"AQID\"}},{\"AHDR\":{\"assetType\":1112687439,\"assetName\":\"TRIG_02\"}}]";

        List<AssetClipboard> parsed = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);
        string expected = UserTemplateManager.BuildTemplateFileName(parsed);

        bool ok = UserTemplateManager.TryExtractTemplateFileNameFromJson(json, out string actual, out string error);

        Assert.True(ok, error);
        Assert.Null(error);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TryExtractTemplateFileNameFromJson_HandlesCommentsTrailingCommasAndCaseInsensitiveAhdr()
    {
        const string json = "/* header */ [{\"ahdr\":{\"assetType\":\"SIMP\",\"assetName\":\"BOX_01\",\"data\":\"AQID\",}},{\"\\u0041HDR\":{\"assetType\":\"TRIG\",\"assetName\":\"TRIG_02\"}}] // footer";

        bool ok = UserTemplateManager.TryExtractTemplateFileNameFromJson(json, out string actual, out string error);

        Assert.True(ok, error);
        Assert.Null(error);
        Assert.Equal("[SimpleObject][BOX_01][Trigger][TRIG_02]", actual);
    }

    [Theory]
    [InlineData(null, "clipboard does not contain any valid assets")]
    [InlineData("", "clipboard does not contain any valid assets")]
    [InlineData("   ", "clipboard does not contain any valid assets")]
    [InlineData("null", "clipboard does not contain any valid assets")]
    [InlineData("[]", "clipboard does not contain any valid assets")]
    [InlineData("[{\"AHDR\":null}]", "clipboard does not contain any valid assets")]
    [InlineData("[{\"jspExtraInfo\":null}]", "clipboard does not contain any valid assets")]
    [InlineData("not valid json", "Are you sure you have assets copied?")]
    [InlineData("{}", "Are you sure you have assets copied?")]
    [InlineData("[123]", "Are you sure you have assets copied?")]
    [InlineData("[{\"AHDR\":123}]", "Are you sure you have assets copied?")]
    [InlineData("[{\"AHDR\":{\"assetType\":\"SIMP\",\"assetName\":\"A\"}}] trailing", "Are you sure you have assets copied?")]
    [InlineData("[{\"AHDR\":{\"assetType\":\"SIMP\",\"assetName\":\"A\"}", "Are you sure you have assets copied?")]
    public void TryExtractTemplateFileNameFromJson_RejectsInvalidEmptyOrMissingAhdrPayloads(string payload, string expectedMessageFragment)
    {
        bool ok = UserTemplateManager.TryExtractTemplateFileNameFromJson(payload, out string templateName, out string error);

        Assert.False(ok);
        Assert.Equal(string.Empty, templateName);
        Assert.NotNull(error);
        Assert.Contains(expectedMessageFragment, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TemplateRefreshCoordinator_PerformsOneScanPerRefreshAndPropagatesToListAndComboBox()
    {
        var coordinator = new UserTemplateManager.TemplateRefreshCoordinator();
        int scanCount = 0;
        var listBoxItems = new List<string>();
        var comboBoxItems = new List<string>();

        bool applied = await coordinator.RefreshAsync(
            listTemplatesAsync: () =>
            {
                scanCount++;
                return Task.FromResult(UserTemplateManager.TemplateIoResult<string[]>.Ok(["Alpha", "Beta"]));
            },
            isDisposed: () => false,
            applyResult: result =>
            {
                Assert.True(result.Success);
                listBoxItems.Clear();
                listBoxItems.AddRange(result.Value);
                comboBoxItems.Clear();
                comboBoxItems.AddRange(result.Value);
            });

        Assert.True(applied);
        Assert.Equal(1, scanCount);
        Assert.Equal(["Alpha", "Beta"], listBoxItems);
        Assert.Equal(["Alpha", "Beta"], comboBoxItems);
    }

    [Fact]
    public async Task TemplateRefreshCoordinator_DiscardsStaleGenerationSnapshots()
    {
        var coordinator = new UserTemplateManager.TemplateRefreshCoordinator();
        var staleScan = new TaskCompletionSource<UserTemplateManager.TemplateIoResult<string[]>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var newerScan = new TaskCompletionSource<UserTemplateManager.TemplateIoResult<string[]>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var appliedSnapshots = new List<string[]>();

        Task<bool> staleRefresh = coordinator.RefreshAsync(
            listTemplatesAsync: () => staleScan.Task,
            isDisposed: () => false,
            applyResult: result => appliedSnapshots.Add(result.Value));

        Task<bool> newerRefresh = coordinator.RefreshAsync(
            listTemplatesAsync: () => newerScan.Task,
            isDisposed: () => false,
            applyResult: result => appliedSnapshots.Add(result.Value));

        newerScan.SetResult(UserTemplateManager.TemplateIoResult<string[]>.Ok(["NewerTemplate"]));
        Assert.True(await newerRefresh);

        staleScan.SetResult(UserTemplateManager.TemplateIoResult<string[]>.Ok(["StaleTemplate"]));
        Assert.False(await staleRefresh);

        string[] applied = Assert.Single(appliedSnapshots);
        Assert.Equal(["NewerTemplate"], applied);
    }

    [Fact]
    public async Task TemplateRefreshCoordinator_DiscardsInFlightResultWhenDisposed()
    {
        var coordinator = new UserTemplateManager.TemplateRefreshCoordinator();
        var pendingScan = new TaskCompletionSource<UserTemplateManager.TemplateIoResult<string[]>>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool disposed = false;
        int applyCount = 0;

        Task<bool> refresh = coordinator.RefreshAsync(
            listTemplatesAsync: () => pendingScan.Task,
            isDisposed: () => disposed,
            applyResult: _ => applyCount++);

        disposed = true;
        pendingScan.SetResult(UserTemplateManager.TemplateIoResult<string[]>.Ok(["TemplateAfterDispose"]));

        Assert.False(await refresh);
        Assert.Equal(0, applyCount);
    }

    [Fact]
    public void ApplyUserTemplateNames_ComputesWidthOnceAndResizesAtMostOnce()
    {
        var names = new List<string>(100);
        for (int i = 1; i <= 100; i++)
            names.Add(new string('A', i));

        var added = new List<string>();
        int clearCalls = 0;
        int currentWidth = 160;
        int setWidthCalls = 0;

        MainForm.ApplyUserTemplateNames(
            names,
            clearItems: () =>
            {
                clearCalls++;
                added.Clear();
            },
            addItem: added.Add,
            getWidth: () => currentWidth,
            setWidth: width =>
            {
                setWidthCalls++;
                currentWidth = width;
            });

        Assert.Equal(1, clearCalls);
        Assert.Equal(100, added.Count);
        Assert.Equal(1, setWidthCalls);
        Assert.Equal(800, currentWidth);

        // When all items already fit within currentWidth, setWidth must not be called.
        setWidthCalls = 0;
        MainForm.ApplyUserTemplateNames(
            ["Short", "MediumName"],
            clearItems: added.Clear,
            addItem: added.Add,
            getWidth: () => currentWidth,
            setWidth: width =>
            {
                setWidthCalls++;
                currentWidth = width;
            });

        Assert.Equal(0, setWidthCalls);
        Assert.Equal(800, currentWidth);
        Assert.Equal(["Short", "MediumName"], added);
    }

    [Fact]
    public void EnsureAndListTemplateNames_CreatesMissingDirectoryAndEnumeratesFiles()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_ensure_list_{Guid.NewGuid():N}");
        string targetDir = Path.Combine(tempRoot, "UserTemplates");

        try
        {
            Assert.False(Directory.Exists(targetDir));

            var initial = UserTemplateManager.EnsureAndListTemplateNames(targetDir);
            Assert.True(initial.Success, initial.ErrorMessage);
            Assert.True(Directory.Exists(targetDir));
            Assert.Empty(initial.Value);

            File.WriteAllText(Path.Combine(targetDir, "TemplateOne"), "[]");
            File.WriteAllText(Path.Combine(targetDir, "TemplateTwo"), "[]");

            var listed = UserTemplateManager.EnsureAndListTemplateNames(targetDir);
            Assert.True(listed.Success, listed.ErrorMessage);
            Assert.Equal(2, listed.Value.Length);
            Assert.Contains("TemplateOne", listed.Value);
            Assert.Contains("TemplateTwo", listed.Value);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void TryExtractTemplateFileNameFromJson_AllocatesSignificantlyLessThanFullDeserialization()
    {
        // 20 assets * 64 KB binary payloads (~1.7 MB base64 JSON)
        List<AssetClipboard> clipboard = BuildSampleMultiAssetClipboard(assetCount: 20, payloadBytesPerAsset: 64 * 1024);
        string json = JsonConvert.SerializeObject(clipboard, Formatting.None);

        // Warm up JIT and static caches for both paths.
        Assert.True(UserTemplateManager.TryExtractTemplateFileNameFromJson(json, out string warmupStreamName, out _));
        var warmupFull = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);
        Assert.Equal(UserTemplateManager.BuildTemplateFileName(warmupFull), warmupStreamName);

        long beforeFull = GC.GetAllocatedBytesForCurrentThread();
        List<AssetClipboard> fullResult = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);
        string fullName = UserTemplateManager.BuildTemplateFileName(fullResult);
        long fullBytes = GC.GetAllocatedBytesForCurrentThread() - beforeFull;

        long beforeStream = GC.GetAllocatedBytesForCurrentThread();
        bool ok = UserTemplateManager.TryExtractTemplateFileNameFromJson(json, out string streamName, out string error);
        long streamBytes = GC.GetAllocatedBytesForCurrentThread() - beforeStream;

        Assert.True(ok, error);
        Assert.Equal(fullName, streamName);
        Assert.True(
            streamBytes < fullBytes / 2,
            $"Expected streaming extraction ({streamBytes:N0} B) to allocate less than half of full deserialization ({fullBytes:N0} B).");
    }
}
