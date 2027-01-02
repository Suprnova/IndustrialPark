using IndustrialPark.ArchiveEditors;
using IndustrialPark.ArchiveEditors.Dialogs;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using IndustrialPark.MainWindow.Forms;

namespace IndustrialPark.Other;

public readonly record struct ArchiveSoakProgress(int Completed, int Total, string Message);

/// <summary>
/// Opens every HIP/HOP file found in a set of paths and produces a text report with load statistics and asset errors.
/// </summary>
public static class ArchiveSoak
{
    private static readonly string[] Extensions = [".hip", ".hop"];

    private class SoakAssetError
    {
        public AssetError Error;
        public AssetKind? AssetType;
    }

    private class SoakFileResult
    {
        public string Path;
        public long FileSize;
        public GameVersion? Game = null;
        public Platform? Platform = null;
        public bool Opened;
        public string Exception;
        public int AssetCount;
        public int LayerCount;
        public TimeSpan LoadTime;
        public Dictionary<AssetKind, int> AssetsPerType = [];
        public List<SoakAssetError> Errors = [];
        public List<SoakAssetError> NoDataAssets = [];
    }

    /// <summary>
    /// Runs the soak over the given paths.
    /// </summary>
    /// <param name="paths">Files or directories (searched recursively) containing HIP/HOP files</param>
    /// <returns>The text report</returns>
    public static string Run(bool showProgressBar = false, params IEnumerable<string> paths)
    {
        ProgressBar progressBar = null;
        IProgress<ArchiveSoakProgress> progress = null;
        if (showProgressBar)
        {
            progressBar = new ProgressBar("Soaking archives...");
            progressBar.Show();
            progress = new SynchronousProgress(report =>
            {
                if (progressBar.IsDisposed)
                    return;

                if (report.Completed == 0)
                {
                    if (report.Total > 0)
                        progressBar.SetProgressBar(0, report.Total, 1);
                }
                else if (report.Total > 0)
                {
                    progressBar.PerformStep(report.Message);
                }
            });
        }

        try
        {
            return Run(progress, paths);
        }
        finally
        {
            if (progressBar != null && !progressBar.IsDisposed)
                progressBar.CompleteAndClose();
        }
    }

    public static string Run(
        IProgress<ArchiveSoakProgress> progress,
        IEnumerable<string> paths,
        Func<IReadOnlyList<GameVersion>, GameVersion?> selectGame = null,
        Func<Platform?> selectPlatform = null,
        CancellationToken cancellationToken = default)
    {
        var totalStopwatch = Stopwatch.StartNew();
        var startTime = DateTime.Now;

        var inputs = paths?.ToList() ?? [];
        var files = CollectFiles(inputs, out var invalidInputs);
        var results = new List<SoakFileResult>(files.Count);

        selectGame ??= candidates => ChooseGame.GetGame(candidates);
        selectPlatform ??= () => ChoosePlatformDialog.GetPlatform();

        progress?.Report(new ArchiveSoakProgress(0, files.Count, "Starting..."));

        Platform? knownPlatform = null;

        for (int i = 0; i < files.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            string fileName = files[i];
            var result = new SoakFileResult { Path = fileName };
            results.Add(result);
            progress?.Report(new ArchiveSoakProgress(i + 1, files.Count, $"Opening {Path.GetFileName(fileName)}"));

            Archive archive = null;
            var stopwatch = Stopwatch.StartNew();
            try
            {
                result.FileSize = new FileInfo(fileName).Length;

                var openResult = Archive.Open(fileName, new ArchiveOpenOptions
                {
                    KnownPlatform = knownPlatform,
                    ResolveUnknownGame = candidates =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        return selectGame(candidates);
                    },
                    ResolveUnknownPlatform = () =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        return knownPlatform = selectPlatform();
                    },
                    ValidateMetadata = (game, platform) =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        result.Game = game;
                        result.Platform = platform;
                    }
                });

                archive = openResult.Archive;
                var errors = openResult.Errors;
                var assetTypes = openResult.AssetTypes;
                stopwatch.Stop();

                result.Opened = true;
                result.LayerCount = archive.LayerCount;
                foreach (var host in archive.Hosts)
                {
                    result.AssetCount++;
                    result.AssetsPerType[host.AssetKind] = result.AssetsPerType.GetValueOrDefault(host.AssetKind) + 1;
                }

                foreach (var error in errors)
                {
                    var assetError = new SoakAssetError
                    {
                        Error = error,
                        AssetType = archive.TryGetHost(error.assetID, out AssetHost host) ? host.AssetKind :
                            assetTypes.TryGetValue(error.assetID, out var manifestKind) ? manifestKind : (AssetKind?)null
                    };
                    if (error.reason == ErrorReason.NoData)
                        result.NoDataAssets.Add(assetError);
                    else
                        result.Errors.Add(assetError);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                results.Remove(result);
                break;
            }
            catch (Exception ex)
            {
                result.Opened = false;
                result.Exception = $"{ex.GetType().Name}: {ex.Message}";
            }
            finally
            {
                stopwatch.Stop();
                result.LoadTime = stopwatch.Elapsed;
                try
                {
                    archive?.Dispose();
                }
                catch (Exception ex)
                {
                    result.Exception ??= $"Error disposing archive: {ex.GetType().Name}: {ex.Message}";
                }
            }
        }

        totalStopwatch.Stop();
        return BuildReport(inputs, invalidInputs, results, startTime, totalStopwatch.Elapsed);
    }

    private sealed class SynchronousProgress(Action<ArchiveSoakProgress> handler) : IProgress<ArchiveSoakProgress>
    {
        public void Report(ArchiveSoakProgress value) => handler(value);
    }

    private static List<string> CollectFiles(List<string> inputs, out List<string> invalidInputs)
    {
        invalidInputs = [];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<string>();

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive
        };

        void Add(string file)
        {
            var full = Path.GetFullPath(file);
            if (seen.Add(full))
                files.Add(full);
        }

        foreach (var input in inputs)
        {
            if (string.IsNullOrWhiteSpace(input))
                continue;

            try
            {
                if (File.Exists(input))
                {
                    if (IsHipHop(input))
                        Add(input);
                    else
                        invalidInputs.Add($"{input} (not a HIP/HOP file)");
                }
                else if (Directory.Exists(input))
                {
                    foreach (var file in Directory.EnumerateFiles(input, "*", options).Where(IsHipHop).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                        Add(file);
                }
                else
                    invalidInputs.Add($"{input} (not found)");
            }
            catch (Exception ex)
            {
                invalidInputs.Add($"{input} ({ex.Message})");
            }
        }

        return files;
    }

    private static bool IsHipHop(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private static string TypeName(AssetKind? assetType) =>
        assetType == null ? "Unknown" : AssetTypeContainer.AssetTypeToString(assetType);

    private static string FormatError(SoakAssetError e) =>
        $"[{e.Error.reason}] [{e.Error.assetID:X8}] {e.Error.assetName} ({TypeName(e.AssetType)})" +
        (string.IsNullOrWhiteSpace(e.Error.ErrorMessage) ? "" : $": {e.Error.ErrorMessage}");

    private static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024.0):0.00} MB" : $"{bytes / 1024.0:0.00} KB";

    private static string BuildReport(List<string> inputs, List<string> invalidInputs, List<SoakFileResult> results, DateTime startTime, TimeSpan totalTime)
    {
        var sb = new StringBuilder();
        var opened = results.Where(r => r.Opened).ToList();
        var failed = results.Where(r => !r.Opened).ToList();
        var withErrors = opened.Where(r => r.Errors.Count > 0).ToList();
        var allErrors = opened.SelectMany(r => r.Errors).ToList();

        sb.AppendLine("==================================================");
        sb.AppendLine("           INDUSTRIAL PARK SOAK REPORT");
        sb.AppendLine("==================================================");
        sb.AppendLine($"Started:        {startTime:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Total duration: {totalTime:hh\\:mm\\:ss\\.fff}");
        sb.AppendLine($"Version:        {new IPversion().version}");
        sb.AppendLine();
        sb.AppendLine("Input paths:");
        foreach (var input in inputs)
            sb.AppendLine($"  {input}");
        if (invalidInputs.Count > 0)
        {
            sb.AppendLine("Skipped input paths:");
            foreach (var input in invalidInputs)
                sb.AppendLine($"  {input}");
        }
        sb.AppendLine();

        AppendSummary(sb, "SUMMARY", results);

        var hips = results.Where(r => Path.GetExtension(r.Path).Equals(".hip", StringComparison.OrdinalIgnoreCase)).ToList();
        var hops = results.Where(r => Path.GetExtension(r.Path).Equals(".hop", StringComparison.OrdinalIgnoreCase)).ToList();
        if (hips.Count > 0 && hops.Count > 0)
        {
            AppendSummary(sb, "SUMMARY (HIP ONLY)", hips);
            AppendSummary(sb, "SUMMARY (HOP ONLY)", hops);
        }

        Section(sb, "FILES PER GAME / PLATFORM");
        Table(sb, ["Game", "Platform", "Files", "Opened", "With Errors", "Failed", "Assets", "Errors", "No Data"],
            results.GroupBy(r => (r.Game, r.Platform))
                .OrderBy(g => g.Key.Game).ThenBy(g => g.Key.Platform)
                .Select(g => new[]
                {
                    g.Key.Game.ToString(),
                    g.Key.Platform.ToString(),
                    g.Count().ToString(),
                    g.Count(r => r.Opened).ToString(),
                    g.Count(r => r.Opened && r.Errors.Count > 0).ToString(),
                    g.Count(r => !r.Opened).ToString(),
                    g.Sum(r => r.AssetCount).ToString(),
                    g.Sum(r => r.Errors.Count).ToString(),
                    g.Sum(r => r.NoDataAssets.Count).ToString(),
                }));

        Section(sb, "ERRORS PER REASON");
        if (allErrors.Count == 0)
            sb.AppendLine("No asset errors.");
        else
            Table(sb, ["Reason", "Errors", "Files"],
                allErrors.GroupBy(e => e.Error.reason)
                    .OrderByDescending(g => g.Count())
                    .Select(g => new[]
                    {
                        g.Key.ToString(),
                        g.Count().ToString(),
                        opened.Count(r => r.Errors.Any(e => e.Error.reason == g.Key)).ToString()
                    }));

        Section(sb, "ERRORS PER ASSET TYPE");
        if (allErrors.Count == 0)
            sb.AppendLine("No asset errors.");
        else
        {
            var reasons = allErrors.Select(e => e.Error.reason).Distinct().OrderBy(r => r).ToList();
            Table(sb, ["Asset Type", "Errors", .. reasons.Select(r => r.ToString())],
                allErrors.GroupBy(e => e.AssetType)
                    .OrderByDescending(g => g.Count()).ThenBy(g => TypeName(g.Key))
                    .Select(g => (string[])[
                        TypeName(g.Key),
                        g.Count().ToString(),
                        .. reasons.Select(reason => g.Count(e => e.Error.reason == reason).ToString())
                    ]));
        }

        Section(sb, "ASSETS PER ASSET TYPE");
        var assetsPerType = new Dictionary<AssetKind, int>();
        foreach (var r in opened)
            foreach (var (type, count) in r.AssetsPerType)
                assetsPerType[type] = assetsPerType.GetValueOrDefault(type) + count;
        var errorsPerType = allErrors.Where(e => e.AssetType.HasValue).GroupBy(e => e.AssetType.Value).ToDictionary(g => g.Key, g => g.Count());
        var noDataPerType = opened.SelectMany(r => r.NoDataAssets)
            .Where(e => e.AssetType.HasValue).GroupBy(e => e.AssetType.Value).ToDictionary(g => g.Key, g => g.Count());
        if (assetsPerType.Count == 0)
            sb.AppendLine("No assets.");
        else
            Table(sb, ["Asset Type", "Assets", "Files", "Errors", "Error Rate", "No Data"],
                assetsPerType.OrderByDescending(kv => kv.Value).ThenBy(kv => TypeName(kv.Key))
                    .Select(kv =>
                    {
                        var errors = errorsPerType.GetValueOrDefault(kv.Key);
                        return new[]
                        {
                            TypeName(kv.Key),
                            kv.Value.ToString(),
                            opened.Count(r => r.AssetsPerType.ContainsKey(kv.Key)).ToString(),
                            errors.ToString(),
                            errors == 0 ? "-" : $"{100.0 * errors / kv.Value:0.##}%",
                            noDataPerType.GetValueOrDefault(kv.Key).ToString()
                        };
                    }));

        const int top = 10;

        Section(sb, $"FILES WITH MOST ERRORS (TOP {top})");
        if (withErrors.Count == 0)
            sb.AppendLine("No files with asset errors.");
        else
            Table(sb, ["Errors", "Assets", "File"],
                withErrors.OrderByDescending(r => r.Errors.Count).Take(top)
                    .Select(r => new[] { r.Errors.Count.ToString(), r.AssetCount.ToString(), r.Path }));

        Section(sb, $"SLOWEST FILES TO OPEN (TOP {top})");
        if (opened.Count == 0)
            sb.AppendLine("No files opened.");
        else
            Table(sb, ["Time", "Size", "Assets", "File"],
                opened.OrderByDescending(r => r.LoadTime).Take(top)
                    .Select(r => new[] { $"{r.LoadTime.TotalMilliseconds:0} ms", FormatSize(r.FileSize), r.AssetCount.ToString(), r.Path }));

        Section(sb, "FILES THAT FAILED TO OPEN");
        if (failed.Count == 0)
            sb.AppendLine("None.");
        else
            foreach (var r in failed)
            {
                sb.AppendLine(r.Path);
                sb.AppendLine($"    {r.Exception}");
            }
        sb.AppendLine();

        Section(sb, "DETAILS PER ARCHIVE");
        foreach (var r in results)
        {
            sb.AppendLine(r.Path);
            if (!r.Opened)
            {
                sb.AppendLine($"    FAILED TO OPEN: {r.Exception}");
            }
            else
            {
                sb.AppendLine($"    {r.Game} | {r.Platform} | {r.AssetCount} assets | {r.LayerCount} layers | {FormatSize(r.FileSize)} | {r.LoadTime.TotalMilliseconds:0} ms | {r.Errors.Count} error(s) | {r.NoDataAssets.Count} no-data asset(s)");
                foreach (var e in r.Errors)
                    sb.AppendLine($"    {FormatError(e)}");
                foreach (var e in r.NoDataAssets)
                    sb.AppendLine($"    {FormatError(e)}");
                if (r.Exception != null)
                    sb.AppendLine($"    {r.Exception}");
            }
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static void AppendSummary(StringBuilder sb, string title, List<SoakFileResult> results)
    {
        var opened = results.Where(r => r.Opened).ToList();
        var withErrors = opened.Count(r => r.Errors.Count > 0);
        var errorCount = opened.Sum(r => r.Errors.Count);
        var totalAssets = opened.Sum(r => r.AssetCount);

        Section(sb, title);
        Table(sb, null,
        [
            ["Files found", results.Count.ToString()],
            ["Files opened", opened.Count.ToString()],
            ["  Without asset errors", (opened.Count - withErrors).ToString()],
            ["  With asset errors", withErrors.ToString()],
            ["Files failed to open", (results.Count - opened.Count).ToString()],
            ["Total assets", totalAssets.ToString()],
            ["Total asset errors", errorCount.ToString()],
            ["Assets with no data", opened.Sum(r => r.NoDataAssets.Count).ToString()],
            ["Asset error rate", totalAssets == 0 ? "-" : $"{100.0 * errorCount / totalAssets:0.###}%"],
            ["Total layers", opened.Sum(r => r.LayerCount).ToString()],
            ["Average assets per file", opened.Count == 0 ? "-" : $"{(double)totalAssets / opened.Count:0.##}"],
            ["Total size of files", FormatSize(results.Sum(r => r.FileSize))],
            ["Total load time", $"{TimeSpan.FromTicks(results.Sum(r => r.LoadTime.Ticks)):hh\\:mm\\:ss\\.fff}"],
        ]);
    }

    private static void Section(StringBuilder sb, string title)
    {
        sb.AppendLine($"--- {title} " + new string('-', Math.Max(3, 46 - title.Length)));
    }

    private static void Table(StringBuilder sb, string[] header, IEnumerable<string[]> rows)
    {
        var allRows = rows.ToList();
        if (header != null)
            allRows.Insert(0, header);
        if (allRows.Count == 0)
        {
            sb.AppendLine();
            return;
        }

        var columns = allRows.Max(r => r.Length);
        var widths = new int[columns];
        foreach (var row in allRows)
            for (int i = 0; i < row.Length; i++)
                widths[i] = Math.Max(widths[i], row[i]?.Length ?? 0);

        for (int r = 0; r < allRows.Count; r++)
        {
            var row = allRows[r];
            var line = new StringBuilder();
            for (int i = 0; i < row.Length; i++)
            {
                var cell = row[i] ?? "";
                // left align the first column and the last one when it holds paths, right align numbers
                var leftAlign = i == 0 || (i == row.Length - 1 && header != null && header[i] == "File");
                line.Append(leftAlign ? cell.PadRight(widths[i]) : cell.PadLeft(widths[i]));
                if (i < row.Length - 1)
                    line.Append("  ");
            }
            sb.AppendLine(line.ToString().TrimEnd());

            if (r == 0 && header != null)
                sb.AppendLine(string.Join("  ", widths.Select(w => new string('-', w))));
        }
        sb.AppendLine();
    }
}
