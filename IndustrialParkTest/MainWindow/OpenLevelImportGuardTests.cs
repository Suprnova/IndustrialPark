using IndustrialPark;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class OpenLevelImportGuardTests
{
    private sealed class StubWindow(IntPtr handle) : IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

    private static OpenLevelImportSelection CreateDuplicateSelection(
        string path = @"C:\Game\hb\hb01.hip") =>
        new(
            HipChecked: true,
            HipPath: path,
            HopChecked: true,
            HopPath: path.ToUpperInvariant(),
            BootChecked: false,
            BootPath: string.Empty,
            CheckedLocalizationPaths: Array.Empty<string>());

    private static OpenLevelImportSelection CreateSingleSelection(
        string hipPath = @"C:\Game\hb\hb01.hip") =>
        new(
            HipChecked: true,
            HipPath: hipPath,
            HopChecked: false,
            HopPath: string.Empty,
            BootChecked: false,
            BootPath: string.Empty,
            CheckedLocalizationPaths: Array.Empty<string>());

    private static OpenLevelImportSelection CreateEmptySelection() =>
        new(
            HipChecked: false,
            HipPath: string.Empty,
            HopChecked: false,
            HopPath: string.Empty,
            BootChecked: false,
            BootPath: string.Empty,
            CheckedLocalizationPaths: Array.Empty<string>());

    [Fact]
    public async Task RunImportAsync_RejectsReentrantCallDuringDuplicatePrompt_AndReleasesGateAfter()
    {
        var guard = new OpenLevelImportGuard();
        int promptCount = 0;
        int importCount = 0;
        OpenLevelImportGuardStatus reentrantStatus = OpenLevelImportGuardStatus.Completed;

        OpenLevelImportGuardStatus firstStatus = await guard.RunImportAsync(
            isDisposed: () => false,
            readSelection: () => CreateDuplicateSelection(),
            resolveOwner: () => new StubWindow(new IntPtr(101)),
            runImportAsync: _ =>
            {
                importCount++;
                return Task.CompletedTask;
            },
            confirmDuplicates: _ =>
            {
                promptCount++;
                Assert.True(guard.IsBusy);

                // Simulate a reentrant click while the duplicate confirmation prompt is open.
                reentrantStatus = guard.RunImportAsync(
                    isDisposed: () => false,
                    readSelection: () => CreateDuplicateSelection(),
                    resolveOwner: () => new StubWindow(new IntPtr(101)),
                    runImportAsync: _ =>
                    {
                        importCount++;
                        return Task.CompletedTask;
                    },
                    confirmDuplicates: _ =>
                    {
                        promptCount++;
                        return DialogResult.Yes;
                    }).GetAwaiter().GetResult();

                return DialogResult.Yes;
            });

        Assert.Equal(OpenLevelImportGuardStatus.Completed, firstStatus);
        Assert.Equal(OpenLevelImportGuardStatus.Busy, reentrantStatus);
        Assert.Equal(1, promptCount);
        Assert.Equal(1, importCount);
        Assert.False(guard.IsBusy);
    }

    [Fact]
    public async Task RunImportAsync_RejectsReentrantCallDuringActiveImport_AndReleasesGateOnException()
    {
        var guard = new OpenLevelImportGuard();
        var importStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseImport = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int importCalls = 0;

        Task<OpenLevelImportGuardStatus> firstImportTask = guard.RunImportAsync(
            isDisposed: () => false,
            readSelection: () => CreateSingleSelection(),
            resolveOwner: () => new StubWindow(new IntPtr(202)),
            runImportAsync: async _ =>
            {
                importCalls++;
                importStarted.TrySetResult();
                await releaseImport.Task;
            });

        await importStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(guard.IsBusy);

        OpenLevelImportGuardStatus reentrantStatus = await guard.RunImportAsync(
            isDisposed: () => false,
            readSelection: () => CreateSingleSelection(),
            resolveOwner: () => new StubWindow(new IntPtr(202)),
            runImportAsync: _ =>
            {
                importCalls++;
                return Task.CompletedTask;
            });

        Assert.Equal(OpenLevelImportGuardStatus.Busy, reentrantStatus);
        Assert.Equal(1, importCalls);

        releaseImport.TrySetResult();
        Assert.Equal(OpenLevelImportGuardStatus.Completed, await firstImportTask);
        Assert.False(guard.IsBusy);

        // Verify busy gate is also released in finally when runImportAsync throws.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            guard.RunImportAsync(
                isDisposed: () => false,
                readSelection: () => CreateSingleSelection(),
                resolveOwner: () => null,
                runImportAsync: _ => throw new InvalidOperationException("simulated failure")));

        Assert.False(guard.IsBusy);
    }

    [Fact]
    public async Task RunImportAsync_WhenDisposedDuringDuplicatePrompt_AbortsWithoutRereadingOrImporting()
    {
        var guard = new OpenLevelImportGuard();
        bool disposed = false;
        int readCount = 0;
        int importCalls = 0;

        OpenLevelImportGuardStatus status = await guard.RunImportAsync(
            isDisposed: () => disposed,
            readSelection: () =>
            {
                readCount++;
                return CreateDuplicateSelection();
            },
            resolveOwner: () => new StubWindow(new IntPtr(303)),
            runImportAsync: _ =>
            {
                importCalls++;
                return Task.CompletedTask;
            },
            confirmDuplicates: _ =>
            {
                disposed = true;
                return DialogResult.Yes;
            });

        Assert.Equal(OpenLevelImportGuardStatus.Disposed, status);
        Assert.Equal(1, readCount);
        Assert.Equal(0, importCalls);
        Assert.False(guard.IsBusy);
    }

    [Fact]
    public async Task RunImportAsync_WhenSelectionClearedDuringDuplicatePrompt_AbortsWithNoTargets()
    {
        var guard = new OpenLevelImportGuard();
        OpenLevelImportSelection currentSelection = CreateDuplicateSelection();
        int readCount = 0;
        int importCalls = 0;

        OpenLevelImportGuardStatus status = await guard.RunImportAsync(
            isDisposed: () => false,
            readSelection: () =>
            {
                readCount++;
                return currentSelection;
            },
            resolveOwner: () => new StubWindow(new IntPtr(404)),
            runImportAsync: _ =>
            {
                importCalls++;
                return Task.CompletedTask;
            },
            confirmDuplicates: _ =>
            {
                currentSelection = CreateEmptySelection();
                return DialogResult.Yes;
            });

        Assert.Equal(OpenLevelImportGuardStatus.NoTargets, status);
        Assert.Equal(2, readCount);
        Assert.Equal(0, importCalls);
        Assert.False(guard.IsBusy);
    }

    [Fact]
    public async Task RunImportAsync_WhenSelectionModifiedDuringDuplicatePrompt_ImportsUpdatedSelection()
    {
        var guard = new OpenLevelImportGuard();
        OpenLevelImportSelection currentSelection = CreateDuplicateSelection(@"C:\Game\hb\hb01.hip");
        IReadOnlyList<OpenLevelImportEntry> importedEntries = null;

        OpenLevelImportGuardStatus status = await guard.RunImportAsync(
            isDisposed: () => false,
            readSelection: () => currentSelection,
            resolveOwner: () => new StubWindow(new IntPtr(505)),
            runImportAsync: entries =>
            {
                importedEntries = entries;
                return Task.CompletedTask;
            },
            confirmDuplicates: _ =>
            {
                currentSelection = new OpenLevelImportSelection(
                    HipChecked: true,
                    HipPath: @"C:\Game\jf\jf01.hip",
                    HopChecked: true,
                    HopPath: @"C:\Game\jf\jf01.hop",
                    BootChecked: false,
                    BootPath: string.Empty,
                    CheckedLocalizationPaths: new[] { @"C:\Game\jf\jf01_us.hip" });
                return DialogResult.Yes;
            });

        Assert.Equal(OpenLevelImportGuardStatus.Completed, status);
        Assert.NotNull(importedEntries);
        Assert.Equal(3, importedEntries.Count);
        Assert.Equal(@"C:\Game\jf\jf01.hip", importedEntries[0].FilePath);
        Assert.Equal(@"C:\Game\jf\jf01.hop", importedEntries[1].FilePath);
        Assert.Equal(@"C:\Game\jf\jf01_us.hip", importedEntries[2].FilePath);
        Assert.False(guard.IsBusy);
    }

    [Fact]
    public async Task RunImportAsync_WhenDuplicatePromptDeclined_CancelsWithoutImportingAndReleasesGate()
    {
        var guard = new OpenLevelImportGuard();
        int importCalls = 0;

        OpenLevelImportGuardStatus status = await guard.RunImportAsync(
            isDisposed: () => false,
            readSelection: () => CreateDuplicateSelection(),
            resolveOwner: () => new StubWindow(new IntPtr(606)),
            runImportAsync: _ =>
            {
                importCalls++;
                return Task.CompletedTask;
            },
            confirmDuplicates: _ => DialogResult.No);

        Assert.Equal(OpenLevelImportGuardStatus.CanceledByDuplicatePrompt, status);
        Assert.Equal(0, importCalls);
        Assert.False(guard.IsBusy);
    }

    [Fact]
    public async Task RunImportAsync_DefaultDuplicatePrompt_ForwardsResolvedOwnerToMessageBox()
    {
        var guard = new OpenLevelImportGuard();
        var expectedOwner = new StubWindow(new IntPtr(707));
        IWin32Window capturedOwner = null;
        string capturedText = null;
        string capturedCaption = null;
        MessageBoxButtons? capturedButtons = null;
        MessageBoxIcon? capturedIcon = null;
        int importCalls = 0;

        using (IndustrialPark.Other.MessageBox.OverrideForTesting(
            (resolvedOwner, text, caption, buttons, icon, _) =>
            {
                capturedOwner = resolvedOwner;
                capturedText = text;
                capturedCaption = caption;
                capturedButtons = buttons;
                capturedIcon = icon;
                return DialogResult.Yes;
            },
            owner => ModalOwnerResolver.Resolve(owner, () => null, () => null)))
        {
            OpenLevelImportGuardStatus status = await guard.RunImportAsync(
                isDisposed: () => false,
                readSelection: () => CreateDuplicateSelection(),
                resolveOwner: () => expectedOwner,
                runImportAsync: _ =>
                {
                    importCalls++;
                    return Task.CompletedTask;
                });

            Assert.Equal(OpenLevelImportGuardStatus.Completed, status);
        }

        Assert.Same(expectedOwner, capturedOwner);
        Assert.Equal("Are you sure you want to open duplicate files?", capturedText);
        Assert.Equal("Duplicate files detected", capturedCaption);
        Assert.Equal(MessageBoxButtons.YesNo, capturedButtons);
        Assert.Equal(MessageBoxIcon.Warning, capturedIcon);
        Assert.Equal(1, importCalls);
        Assert.False(guard.IsBusy);
    }

    [Fact]
    public void OpenLevelSource_AllMessageBoxCallsPassModalOwnerResolver()
    {
        string repoRoot = FindRepositoryRoot();
        string openLevelPath = Path.Combine(repoRoot, "IndustrialPark", "MainWindow", "Forms", "OpenLevel.cs");
        string source = File.ReadAllText(openLevelPath);

        MatchCollection matches = Regex.Matches(source, @"MessageBox\.Show\s*\(([^;]+)\)");
        Assert.True(matches.Count >= 3, $"Expected at least 3 MessageBox.Show calls in OpenLevel.cs, found {matches.Count}.");
        Assert.All(matches.Cast<Match>(), match =>
            Assert.Contains("ModalOwnerResolver.Resolve(this)", match.Groups[1].Value, StringComparison.Ordinal));
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IndustrialPark.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException($"Could not locate IndustrialPark.sln above '{AppContext.BaseDirectory}'.");
    }
}
