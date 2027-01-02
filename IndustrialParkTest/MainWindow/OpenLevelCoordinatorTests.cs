using IndustrialPark;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class OpenLevelCoordinatorTests
{
    [Fact]
    public async Task DiscoverCorrespondingFilesAsync_RunsFilesystemProbesOffCallingThreadAndFindsAllMatches()
    {
        string gameRoot = Path.Combine(Path.GetTempPath(), "OpenLevelTestGame");
        string levelDir = Path.Combine(gameRoot, "hb");
        string selectedHip = Path.Combine(levelDir, "hb01.hip");
        string expectedHop = Path.Combine(levelDir, "hb01.HOP");
        string expectedBoot = Path.Combine(gameRoot, "BOOT.HIP");
        string locEn = Path.Combine(levelDir, "hb01_us.hip");
        string locDe = Path.Combine(levelDir, "HB01_de.HOP");
        string unrelated = Path.Combine(levelDir, "hb02_us.hip");

        int callingThreadId = Environment.CurrentManagedThreadId;
        int synchronousProbes = 0;
        var probeEntered = new ManualResetEventSlim(false);
        var allowProbesToFinish = new ManualResetEventSlim(false);

        using var coordinator = new OpenLevelCoordinator(
            fileExists: path =>
            {
                if (Environment.CurrentManagedThreadId == callingThreadId)
                    Interlocked.Increment(ref synchronousProbes);

                probeEntered.Set();
                if (!allowProbesToFinish.Wait(TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("Timed out waiting to verify async execution.");

                return string.Equals(path, expectedHop, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(path, expectedBoot, StringComparison.OrdinalIgnoreCase);
            },
            directoryExists: path =>
            {
                if (Environment.CurrentManagedThreadId == callingThreadId)
                    Interlocked.Increment(ref synchronousProbes);

                return string.Equals(path, levelDir, StringComparison.OrdinalIgnoreCase);
            },
            getFiles: _ =>
            {
                if (Environment.CurrentManagedThreadId == callingThreadId)
                    Interlocked.Increment(ref synchronousProbes);

                return new[] { locEn, locDe, locEn.ToUpperInvariant(), unrelated };
            });

        Task<OpenLevelDiscoveryResult> discoveryTask = coordinator.DiscoverCorrespondingFilesAsync(
            selectedHip,
            findHip: false,
            findHop: true,
            cancellationToken: TestContext.Current.CancellationToken);

        // If the coordinator ran File.Exists synchronously on the caller thread, we would have
        // deadlocked before reaching here. Reaching this line proves discovery is off-thread.
        Assert.True(probeEntered.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.False(discoveryTask.IsCompleted);
        Assert.Equal(callingThreadId, Environment.CurrentManagedThreadId);
        Assert.Equal(0, Volatile.Read(ref synchronousProbes));

        allowProbesToFinish.Set();
        OpenLevelDiscoveryResult result = await discoveryTask;

        Assert.Equal(0, Volatile.Read(ref synchronousProbes));

        Assert.Equal(OpenLevelDiscoveryStatus.Completed, result.Status);
        Assert.True(result.IsApplicable);
        Assert.False(result.HasWarning);
        Assert.True(coordinator.IsCurrentGeneration(result.Generation));
        Assert.Null(result.HipPath);
        Assert.Equal(expectedHop, result.HopPath);
        Assert.Equal(expectedBoot, result.BootHipPath);
        Assert.Equal(2, result.LocalizationEntries.Count);
        Assert.Equal(locEn, result.LocalizationEntries[0].FilePath);
        Assert.Equal("us.png", result.LocalizationEntries[0].ImageKey);
        Assert.Equal(locDe, result.LocalizationEntries[1].FilePath);
        Assert.Equal("de.png", result.LocalizationEntries[1].ImageKey);
    }

    [Fact]
    public async Task DiscoverCorrespondingFilesAsync_WhenSupersededByNewerScan_MarksPriorResultStale()
    {
        string gameRoot = Path.Combine(Path.GetTempPath(), "OpenLevelStaleTest");
        string levelDir = Path.Combine(gameRoot, "jf");
        string firstFile = Path.Combine(levelDir, "jf01.hip");
        string secondFile = Path.Combine(levelDir, "jf02.hip");
        string secondHop = Path.Combine(levelDir, "jf02.HOP");

        using var firstScanStarted = new ManualResetEventSlim(false);
        using var releaseFirstScan = new ManualResetEventSlim(false);

        using var coordinator = new OpenLevelCoordinator(
            fileExists: path =>
            {
                if (path.Contains("jf01", StringComparison.OrdinalIgnoreCase))
                {
                    firstScanStarted.Set();
                    releaseFirstScan.Wait(TimeSpan.FromSeconds(5));
                    return true;
                }

                return string.Equals(path, secondHop, StringComparison.OrdinalIgnoreCase);
            },
            directoryExists: _ => true,
            getFiles: _ => new[] { Path.Combine(levelDir, "jf02_fr.hip") });

        Task<OpenLevelDiscoveryResult> firstTask = coordinator.DiscoverCorrespondingFilesAsync(
            firstFile,
            findHip: false,
            findHop: true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(firstScanStarted.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        Task<OpenLevelDiscoveryResult> secondTask = coordinator.DiscoverCorrespondingFilesAsync(
            secondFile,
            findHip: false,
            findHop: true,
            cancellationToken: TestContext.Current.CancellationToken);

        releaseFirstScan.Set();

        OpenLevelDiscoveryResult firstResult = await firstTask;
        OpenLevelDiscoveryResult secondResult = await secondTask;

        Assert.Equal(OpenLevelDiscoveryStatus.Stale, firstResult.Status);
        Assert.False(firstResult.IsApplicable);
        Assert.False(coordinator.IsCurrentGeneration(firstResult.Generation));

        Assert.Equal(OpenLevelDiscoveryStatus.Completed, secondResult.Status);
        Assert.True(secondResult.IsApplicable);
        Assert.True(coordinator.IsCurrentGeneration(secondResult.Generation));
        Assert.Equal(secondHop, secondResult.HopPath);
        Assert.Single(secondResult.LocalizationEntries);
        Assert.Equal("fr.png", secondResult.LocalizationEntries[0].ImageKey);
    }

    [Fact]
    public async Task DiscoverCorrespondingFilesAsync_WhenCanceledByTokenOrReset_ReturnsCanceled()
    {
        string levelDir = Path.Combine(Path.GetTempPath(), "OpenLevelCancelTest", "bb");
        string selectedHip = Path.Combine(levelDir, "bb01.hip");

        using var scanStarted = new ManualResetEventSlim(false);
        using var releaseScan = new ManualResetEventSlim(false);

        using var coordinator = new OpenLevelCoordinator(
            fileExists: _ =>
            {
                scanStarted.Set();
                releaseScan.Wait(TimeSpan.FromSeconds(5));
                return true;
            },
            directoryExists: _ => true,
            getFiles: _ => Array.Empty<string>());

        using var externalCts = new CancellationTokenSource();
        Task<OpenLevelDiscoveryResult> task1 = coordinator.DiscoverCorrespondingFilesAsync(
            selectedHip,
            findHip: false,
            findHop: true,
            cancellationToken: externalCts.Token);

        Assert.True(scanStarted.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        externalCts.Cancel();
        releaseScan.Set();

        OpenLevelDiscoveryResult result1 = await task1;
        Assert.Equal(OpenLevelDiscoveryStatus.Canceled, result1.Status);
        Assert.False(result1.IsApplicable);

        scanStarted.Reset();
        releaseScan.Reset();

        Task<OpenLevelDiscoveryResult> task2 = coordinator.DiscoverCorrespondingFilesAsync(
            selectedHip,
            findHip: false,
            findHop: true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(scanStarted.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        long canceledGen = coordinator.CancelActiveScan();
        releaseScan.Set();

        OpenLevelDiscoveryResult result2 = await task2;
        Assert.Equal(OpenLevelDiscoveryStatus.Canceled, result2.Status);
        Assert.False(result2.IsApplicable);
        Assert.True(canceledGen > result2.Generation);
    }

    [Theory]
    [InlineData(nameof(UnauthorizedAccessException), nameof(OpenLevelDiscoveryStatus.AccessDenied))]
    [InlineData(nameof(IOException), nameof(OpenLevelDiscoveryStatus.IoError))]
    [InlineData(nameof(DirectoryNotFoundException), nameof(OpenLevelDiscoveryStatus.DirectoryNotFound))]
    public async Task DiscoverCorrespondingFilesAsync_CatchesIoExceptionsAndReturnsNonFatalWarning(
        string exceptionType,
        string expectedStatusName)
    {
        OpenLevelDiscoveryStatus expectedStatus = Enum.Parse<OpenLevelDiscoveryStatus>(expectedStatusName);
        string gameRoot = Path.Combine(Path.GetTempPath(), "OpenLevelIoErrorTest");
        string levelDir = Path.Combine(gameRoot, "gl");
        string selectedHip = Path.Combine(levelDir, "gl01.hip");
        string expectedHop = Path.Combine(levelDir, "gl01.HOP");

        using var coordinator = new OpenLevelCoordinator(
            fileExists: path => string.Equals(path, expectedHop, StringComparison.OrdinalIgnoreCase),
            directoryExists: _ => true,
            getFiles: _ => exceptionType switch
            {
                nameof(UnauthorizedAccessException) => throw new UnauthorizedAccessException("Access denied"),
                nameof(DirectoryNotFoundException) => throw new DirectoryNotFoundException("Folder missing"),
                _ => throw new IOException("Network share disconnected"),
            });

        OpenLevelDiscoveryResult result = await coordinator.DiscoverCorrespondingFilesAsync(
            selectedHip,
            findHip: false,
            findHop: true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(expectedStatus, result.Status);
        Assert.True(result.IsApplicable);
        Assert.True(result.HasWarning);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Equal(expectedHop, result.HopPath);
        Assert.Empty(result.LocalizationEntries);
    }

    [Fact]
    public async Task DiscoverCorrespondingFilesAsync_AfterDispose_ReturnsCanceledWithoutInvokingDelegates()
    {
        int calls = 0;
        var coordinator = new OpenLevelCoordinator(
            fileExists: _ => { Interlocked.Increment(ref calls); return true; },
            directoryExists: _ => { Interlocked.Increment(ref calls); return true; },
            getFiles: _ => { Interlocked.Increment(ref calls); return Array.Empty<string>(); });

        coordinator.Dispose();
        OpenLevelDiscoveryResult result = await coordinator.DiscoverCorrespondingFilesAsync(
            Path.Combine(Path.GetTempPath(), "hb01.hip"),
            findHip: true,
            findHop: true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(OpenLevelDiscoveryStatus.Canceled, result.Status);
        Assert.False(result.IsApplicable);
        Assert.Equal(0, Volatile.Read(ref calls));
    }

    [Fact]
    public void MergeLocalizationPaths_DeduplicatesCaseInsensitivelyAndSkipsBlankEntries()
    {
        var existing = new[]
        {
            @"C:\Game\hb\hb01_us.hip",
            @"C:\Game\hb\hb01_de.hip",
        };

        var candidates = new[]
        {
            @"c:\game\hb\HB01_US.HIP",
            "   ",
            null,
            @"  C:\Game\hb\hb01_fr.hip  ",
            @"c:\game\hb\HB01_FR.HIP",
            @"C:\Game\hb\hb01_jp.HOP",
        };

        IReadOnlyList<OpenLevelLocalizationEntry> added =
            OpenLevelCoordinator.MergeLocalizationPaths(existing, candidates);

        Assert.Equal(2, added.Count);
        Assert.Equal(@"C:\Game\hb\hb01_fr.hip", added[0].FilePath);
        Assert.Equal("fr.png", added[0].ImageKey);
        Assert.Equal(@"C:\Game\hb\hb01_jp.HOP", added[1].FilePath);
        Assert.Equal("jp.png", added[1].ImageKey);
    }

    [Fact]
    public void HasDuplicateImportTargets_ComparesCaseInsensitivelyAndIgnoresBlankOrUncheckedFields()
    {
        var caseDuplicateSelection = new OpenLevelImportSelection(
            HipChecked: true,
            HipPath: @"C:\Game\hb\hb01.hip",
            HopChecked: true,
            HopPath: @"c:\game\hb\HB01.HIP",
            BootChecked: false,
            BootPath: @"C:\Game\hb\hb01.hip",
            CheckedLocalizationPaths: Array.Empty<string>());

        Assert.True(OpenLevelCoordinator.HasDuplicateImportTargets(caseDuplicateSelection));

        var uncheckedAndBlankSelection = new OpenLevelImportSelection(
            HipChecked: true,
            HipPath: @"C:\Game\hb\hb01.hip",
            HopChecked: false,
            HopPath: @"c:\game\hb\HB01.HIP",
            BootChecked: true,
            BootPath: "   ",
            CheckedLocalizationPaths: new[] { "", "  ", @"C:\Game\hb\hb01_us.hip" });

        Assert.False(OpenLevelCoordinator.HasDuplicateImportTargets(uncheckedAndBlankSelection));

        IReadOnlyList<OpenLevelImportEntry> entries =
            OpenLevelCoordinator.BuildImportEntries(uncheckedAndBlankSelection);

        Assert.Equal(2, entries.Count);
        Assert.Equal(new OpenLevelImportEntry(@"C:\Game\hb\hb01.hip", "HIP", UpdateCloseAll: true), entries[0]);
        Assert.Equal(new OpenLevelImportEntry(@"C:\Game\hb\hb01_us.hip", "Localization file", UpdateCloseAll: false), entries[1]);
    }

    [Theory]
    [InlineData(false, "", false, "", false, "", 0, nameof(OpenLevelCheckTransition.None), false)]
    [InlineData(true, "   ", false, "", false, "", 0, nameof(OpenLevelCheckTransition.None), false)]
    [InlineData(true, "hb01.hip", false, "", false, "", 0, nameof(OpenLevelCheckTransition.None), true)]
    [InlineData(false, "hb01.hip", false, "", false, "", 0, nameof(OpenLevelCheckTransition.None), false)]
    [InlineData(false, "", true, "hb01.hop", false, "", 0, nameof(OpenLevelCheckTransition.None), true)]
    [InlineData(false, "", false, "", true, "BOOT.HIP", 0, nameof(OpenLevelCheckTransition.None), true)]
    [InlineData(false, "", false, "", false, "", 1, nameof(OpenLevelCheckTransition.None), true)]
    [InlineData(false, "", false, "", false, "", 0, nameof(OpenLevelCheckTransition.Checking), true)]
    [InlineData(false, "", false, "", false, "", 1, nameof(OpenLevelCheckTransition.Unchecking), false)]
    [InlineData(false, "", false, "", false, "", 2, nameof(OpenLevelCheckTransition.Unchecking), true)]
    public void CanImport_EvaluatesAllCheckboxesPathsAndItemCheckTransitions(
        bool hipChecked,
        string hipPath,
        bool hopChecked,
        string hopPath,
        bool bootChecked,
        string bootPath,
        int checkedLocalizationCount,
        string transitionName,
        bool expected)
    {
        OpenLevelCheckTransition transition = Enum.Parse<OpenLevelCheckTransition>(transitionName);
        bool actual = OpenLevelCoordinator.CanImport(
            hipChecked,
            hipPath,
            hopChecked,
            hopPath,
            bootChecked,
            bootPath,
            checkedLocalizationCount,
            transition);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ClipboardHelpers_GuardEmptySelectionsBlankTextAndClipboardExceptions()
    {
        Assert.False(OpenLevelCoordinator.TrySanitizeClipboardPath(null, out string s1));
        Assert.Equal(string.Empty, s1);
        Assert.False(OpenLevelCoordinator.TrySanitizeClipboardPath("   \r\n\t ", out string s2));
        Assert.Equal(string.Empty, s2);
        Assert.True(OpenLevelCoordinator.TrySanitizeClipboardPath("  C:\\Game\\hb01_us.hip \r\n", out string s3));
        Assert.Equal(@"C:\Game\hb01_us.hip", s3);

        // Empty selection does not invoke clipboard write.
        bool writeCalled = false;
        Assert.False(OpenLevelCoordinator.TryCopySelectedPath(
            Array.Empty<string>(),
            _ => writeCalled = true,
            out string noSelError));
        Assert.False(writeCalled);
        Assert.Null(noSelError);

        // ExternalException and ThreadStateException are caught safely on copy.
        Assert.False(OpenLevelCoordinator.TryCopySelectedPath(
            new[] { @"C:\Game\hb01_us.hip" },
            _ => throw new ExternalException("Clipboard busy"),
            out string copyExtError));
        Assert.Equal("Clipboard busy", copyExtError);

        Assert.False(OpenLevelCoordinator.TryCopySelectedPath(
            new[] { @"C:\Game\hb01_us.hip" },
            _ => throw new ThreadStateException("Not STA"),
            out string copyStaError));
        Assert.Equal("Not STA", copyStaError);

        // Valid copy trims and writes.
        string copied = null;
        Assert.True(OpenLevelCoordinator.TryCopySelectedPath(
            new[] { "  C:\\Game\\hb01_us.hip  " },
            text => copied = text,
            out string okCopyError));
        Assert.Equal(@"C:\Game\hb01_us.hip", copied);
        Assert.Null(okCopyError);

        // ExternalException, ThreadStateException, and blank text are guarded on paste.
        Assert.False(OpenLevelCoordinator.TryReadClipboardPath(
            () => throw new ExternalException("Locked"),
            out string lockedPath,
            out string pasteExtError));
        Assert.Equal(string.Empty, lockedPath);
        Assert.Equal("Locked", pasteExtError);

        Assert.False(OpenLevelCoordinator.TryReadClipboardPath(
            () => throw new ThreadStateException("Not STA"),
            out string staPath,
            out string pasteStaError));
        Assert.Equal(string.Empty, staPath);
        Assert.Equal("Not STA", pasteStaError);

        Assert.False(OpenLevelCoordinator.TryReadClipboardPath(
            () => "   ",
            out string blankPath,
            out string blankError));
        Assert.Equal(string.Empty, blankPath);
        Assert.Null(blankError);

        Assert.True(OpenLevelCoordinator.TryReadClipboardPath(
            () => "  C:\\Game\\hb01_es.hip\r\n",
            out string validPaste,
            out string validPasteError));
        Assert.Equal(@"C:\Game\hb01_es.hip", validPaste);
        Assert.Null(validPasteError);
    }

    [Fact]
    public void OpenLevelHelper_ResolvesBootHipInGrandparentDirectoryAndMatchesLocalizationRegex()
    {
        string root = Path.Combine(Path.GetTempPath(), "OpenLevelHelperGame");
        string levelFile = Path.Combine(root, "hb", "hb01.hip");
        string expectedBoot = Path.Combine(root, "BOOT.HIP");

        Assert.True(OpenLevelHelper.TryGetBootHipPath(
            levelFile,
            candidate => string.Equals(candidate, expectedBoot, StringComparison.OrdinalIgnoreCase),
            out string resolvedBoot));
        Assert.Equal(expectedBoot, resolvedBoot);

        Assert.False(OpenLevelHelper.TryGetBootHipPath(levelFile, _ => false, out string missingBoot));
        Assert.Null(missingBoot);

        Regex regex = OpenLevelHelper.CreateLocalizationRegex(levelFile);
        Assert.True(OpenLevelHelper.IsMatchingLocalizationFile(regex, Path.Combine(root, "hb", "hb01_uk.hip")));
        Assert.False(OpenLevelHelper.IsMatchingLocalizationFile(regex, Path.Combine(root, "hb", "hb01.hip")));
    }
}
