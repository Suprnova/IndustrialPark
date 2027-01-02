using IndustrialPark.Other.Async;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Archives;

public sealed class ExternalTxdConverter : IExternalTxdConverter, IDisposable
{
    public static ExternalTxdConverter Default { get; } = new ExternalTxdConverter();

    internal SemaphoreSlim ConverterLock { get; } = new(1, 1);
    internal Action<bool, bool, string, int> SyncOverride;
    internal Func<bool, bool, string, int, CancellationToken, Task> AsyncOverride;

    private readonly Func<string> resourcesFolderProvider;
    private readonly IExternalProcessRunner processRunner;
    private readonly object lifecycleLock = new();
    private CancellationTokenSource shutdownCts = new();
    private bool disposed;
    private long lifecycleGeneration;
    private int? lastExitCode;
    private string lastStandardError;
    private bool lastTimedOut;

    public ExternalTxdConverter(
        Func<string> resourcesFolderProvider = null,
        IExternalProcessRunner processRunner = null)
    {
        this.resourcesFolderProvider = resourcesFolderProvider ?? (() => ArchiveHostDefaults.Current.Resources.ResourcesFolder);
        this.processRunner = processRunner ?? ExternalProcessRunner.Default;
    }

    public string TxdGenFolder => Path.Combine(resourcesFolderProvider(), "txdgen_1.0");
    public string TempGcTxdsDir => Path.Combine(TxdGenFolder, "Temp", "txds_gc");
    public string TempPcTxdsDir => Path.Combine(TxdGenFolder, "Temp", "txds_pc");
    public string PathToGcTxd => Path.Combine(TempGcTxdsDir, "temp.txd");
    public string PathToPcTxd => Path.Combine(TempPcTxdsDir, "temp.txd");

    public void Convert(bool compress = false, bool generateMipmaps = false, string customOutput = null, int waitMilliseconds = 300000)
    {
        ConverterLock.Wait();
        try
        {
            ConvertUnlocked(compress, generateMipmaps, customOutput, waitMilliseconds);
        }
        finally
        {
            ConverterLock.Release();
        }
    }

    public void Decode()
    {
        ConverterLock.Wait();
        try
        {
            DecodeUnlocked();
        }
        finally
        {
            ConverterLock.Release();
        }
    }

    internal void DecodeUnlocked() => ConvertUnlocked(false, false, null, 60000);

    public async Task ConvertAsync(
        bool compress = false,
        bool generateMipmaps = false,
        string customOutput = null,
        int waitMilliseconds = 300000,
        CancellationToken cancellationToken = default)
    {
        await ConverterLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ConvertAsyncUnlocked(compress, generateMipmaps, customOutput, waitMilliseconds, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ConverterLock.Release();
        }
    }

    public Task DecodeAsync(CancellationToken cancellationToken = default) =>
        ConvertAsync(false, false, null, 60000, cancellationToken);

    internal Task DecodeAsyncUnlocked(CancellationToken cancellationToken = default) =>
        ConvertAsyncUnlocked(false, false, null, 60000, cancellationToken);

    public byte[] ConvertTxdBytes(
        byte[] inputTxd,
        bool compress,
        bool generateMipmaps,
        string customOutput,
        bool inputIsPcDir,
        int waitMilliseconds = 300000)
    {
        ArgumentNullException.ThrowIfNull(inputTxd);

        ConverterLock.Wait();
        try
        {
            EnsureTempDirectories();
            string inputPath = inputIsPcDir ? PathToPcTxd : PathToGcTxd;
            string outputPath = inputIsPcDir ? PathToGcTxd : PathToPcTxd;

            try
            {
                if (File.Exists(outputPath))
                    File.Delete(outputPath);

                File.WriteAllBytes(inputPath, inputTxd);
                ConvertUnlocked(compress, generateMipmaps, customOutput, waitMilliseconds);

                if (!File.Exists(outputPath))
                    throw new InvalidDataException("External texture conversion did not produce an output dictionary.");

                return File.ReadAllBytes(outputPath);
            }
            finally
            {
                CleanupTempFiles();
            }
        }
        finally
        {
            ConverterLock.Release();
        }
    }

    public async Task<byte[]> ConvertTxdBytesAsync(
        byte[] inputTxd,
        bool compress,
        bool generateMipmaps,
        string customOutput,
        bool inputIsPcDir,
        int waitMilliseconds = 300000,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputTxd);

        await ConverterLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureTempDirectories();
            string inputPath = inputIsPcDir ? PathToPcTxd : PathToGcTxd;
            string outputPath = inputIsPcDir ? PathToGcTxd : PathToPcTxd;

            try
            {
                if (File.Exists(outputPath))
                    File.Delete(outputPath);

                await File.WriteAllBytesAsync(inputPath, inputTxd, cancellationToken).ConfigureAwait(false);
                await ConvertAsyncUnlocked(compress, generateMipmaps, customOutput, waitMilliseconds, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();

                if (!File.Exists(outputPath))
                    throw new InvalidDataException("External texture conversion did not produce an output dictionary.");

                return await File.ReadAllBytesAsync(outputPath, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                CleanupTempFiles();
            }
        }
        finally
        {
            ConverterLock.Release();
        }
    }

    internal string BuildIniContent(bool compress, bool generateMipmaps, string customOutput) =>
        "[Main]\r\n" +
        (customOutput ??
        $"gameRoot={TempGcTxdsDir}\r\n" +
        $"outputRoot={TempPcTxdsDir}\r\n" +
        "targetVersion=VC\r\n" +
        "targetPlatform=PC\r\n"
        ) +
        "clearMipmaps=false\r\n" +
        $"generateMipmaps={generateMipmaps.ToString().ToLower()}\r\n" +
        "mipGenMode=default\r\n" +
        "mipGenMaxLevel=10\r\n" +
        "improveFiltering=true\r\n" +
        $"compressTextures={compress.ToString().ToLower()}\r\n" +
        "compressionQuality=1.0\r\n" +
        "palRuntimeType=PNGQUANT\r\n" +
        "dxtRuntimeType=SQUISH\r\n" +
        "warningLevel=0\r\n" +
        "ignoreSecureWarnings=true\r\n" +
        "reconstructIMGArchives=false\r\n" +
        "fixIncompatibleRasters=true\r\n" +
        "dxtPackedDecompression=false\r\n" +
        "imgArchivesCompressed=false\r\n" +
        "ignoreSerializationRegions=true";

    internal void ConvertUnlocked(bool compress, bool generateMipmaps, string customOutput, int waitMilliseconds)
    {
        var syncOverride = SyncOverride;
        if (syncOverride != null)
        {
            syncOverride(compress, generateMipmaps, customOutput, waitMilliseconds);
            return;
        }

        RunTxdGenAsync(compress, generateMipmaps, customOutput, waitMilliseconds, CancellationToken.None)
            .GetAwaiter()
            .GetResult();
    }

    internal async Task ConvertAsyncUnlocked(
        bool compress = false,
        bool generateMipmaps = false,
        string customOutput = null,
        int waitMilliseconds = 300000,
        CancellationToken cancellationToken = default)
    {
        var asyncOverride = AsyncOverride;
        if (asyncOverride != null)
        {
            await asyncOverride(compress, generateMipmaps, customOutput, waitMilliseconds, cancellationToken).ConfigureAwait(false);
            return;
        }

        await RunTxdGenAsync(compress, generateMipmaps, customOutput, waitMilliseconds, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunTxdGenAsync(
        bool compress,
        bool generateMipmaps,
        string customOutput,
        int waitMilliseconds,
        CancellationToken cancellationToken)
    {
        using var linkedCts = CreateLinkedExecutionCts(cancellationToken, out long runGeneration);
        CancellationToken executionToken = linkedCts.Token;

        Directory.CreateDirectory(TxdGenFolder);
        string ini = BuildIniContent(compress, generateMipmaps, customOutput);
        await File.WriteAllTextAsync(Path.Combine(TxdGenFolder, "txdgen.ini"), ini, executionToken).ConfigureAwait(false);

        ExternalProcessResult result;
        try
        {
            result = await processRunner.RunAsync(
                new ExternalProcessRequest(
                    FileName: Path.Combine(TxdGenFolder, "txdgen.exe"),
                    WorkingDirectory: TxdGenFolder,
                    Timeout: TimeSpan.FromMilliseconds(waitMilliseconds)),
                executionToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            lock (lifecycleLock)
            {
                if (lifecycleGeneration == runGeneration)
                {
                    lastTimedOut = true;
                    lastExitCode = null;
                    lastStandardError = null;
                }
            }
            throw;
        }

        lock (lifecycleLock)
        {
            if (lifecycleGeneration == runGeneration)
            {
                lastTimedOut = false;
                lastExitCode = result.ExitCode;
                lastStandardError = result.StandardError;
            }
        }

        if (result.ExitCode != 0)
        {
            string stderr = result.StandardError?.Trim();
            string message = string.IsNullOrEmpty(stderr)
                ? $"Texture conversion failed with exit code {result.ExitCode}."
                : $"Texture conversion failed with exit code {result.ExitCode}: {stderr}";
            throw new IOException(message);
        }
    }

    private CancellationTokenSource CreateLinkedExecutionCts(CancellationToken callerToken, out long runGeneration)
    {
        lock (lifecycleLock)
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(ExternalTxdConverter));

            if (shutdownCts == null || shutdownCts.IsCancellationRequested)
                shutdownCts = new CancellationTokenSource();

            lastTimedOut = false;
            lastExitCode = null;
            lastStandardError = null;
            runGeneration = lifecycleGeneration;

            return CancellationTokenSource.CreateLinkedTokenSource(callerToken, shutdownCts.Token);
        }
    }

    public void Initialize()
    {
        CancellationTokenSource oldCts = null;
        lock (lifecycleLock)
        {
            if (disposed)
                return;

            lifecycleGeneration++;
            lastTimedOut = false;
            lastExitCode = null;
            lastStandardError = null;

            if (shutdownCts == null || shutdownCts.IsCancellationRequested)
            {
                oldCts = shutdownCts;
                shutdownCts = new CancellationTokenSource();
            }
        }

        oldCts?.Dispose();
    }

    public void Close()
    {
        CancelAndResetShutdownCts(markDisposed: false);
    }

    public void Dispose()
    {
        CancelAndResetShutdownCts(markDisposed: true);
    }

    private void CancelAndResetShutdownCts(bool markDisposed)
    {
        CancellationTokenSource ctsToCancel;
        lock (lifecycleLock)
        {
            if (markDisposed)
                disposed = true;

            lifecycleGeneration++;
            lastTimedOut = false;
            lastExitCode = null;
            lastStandardError = null;

            ctsToCancel = shutdownCts;
            shutdownCts = null;
        }

        if (ctsToCancel == null)
            return;

        try
        {
            ctsToCancel.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            ctsToCancel.Dispose();
        }
    }

    public void CheckProcessState()
    {
        bool timedOut;
        int? exitCode;
        string stderr;

        lock (lifecycleLock)
        {
            timedOut = lastTimedOut;
            exitCode = lastExitCode;
            stderr = lastStandardError;
        }

        if (timedOut)
            throw new TimeoutException("Texture conversion timed out.");

        if (exitCode is int code && code != 0)
        {
            string trimmedError = stderr?.Trim();
            string message = string.IsNullOrEmpty(trimmedError)
                ? $"Texture conversion failed with exit code {code}."
                : $"Texture conversion failed with exit code {code}: {trimmedError}";
            throw new IOException(message);
        }
    }

    private void EnsureTempDirectories()
    {
        if (!Directory.Exists(TempPcTxdsDir))
            Directory.CreateDirectory(TempPcTxdsDir);
        if (!Directory.Exists(TempGcTxdsDir))
            Directory.CreateDirectory(TempGcTxdsDir);
    }

    private void CleanupTempFiles()
    {
        if (File.Exists(PathToGcTxd))
            File.Delete(PathToGcTxd);
        if (File.Exists(PathToPcTxd))
            File.Delete(PathToPcTxd);
    }
}
