using IndustrialPark.Async;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Archives;

public sealed class ExternalTxdConverter : IExternalTxdConverter
{
    public static ExternalTxdConverter Default { get; } = new ExternalTxdConverter();

    internal SemaphoreSlim ConverterLock { get; } = new(1, 1);
    internal Action<bool, bool, string, int> SyncOverride;
    internal Func<bool, bool, string, int, CancellationToken, Task> AsyncOverride;

    private readonly Func<string> resourcesFolderProvider;
    private Process txdgenProcess;
    private bool converterInitialized;
    private bool converterStarted;

    public ExternalTxdConverter(Func<string> resourcesFolderProvider = null)
    {
        this.resourcesFolderProvider = resourcesFolderProvider ?? (() => ArchiveHostDefaults.Current.Resources.ResourcesFolder);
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

        if (!converterInitialized || converterStarted)
            Initialize();

        string ini = BuildIniContent(compress, generateMipmaps, customOutput);
        File.WriteAllText(Path.Combine(TxdGenFolder, "txdgen.ini"), ini);

        var errors = new StringBuilder();
        DataReceivedEventHandler onError = (_, e) =>
        {
            if (e.Data != null && errors.Length < 8192)
                errors.AppendLine(e.Data.Substring(0, Math.Min(e.Data.Length, 8192 - errors.Length)));
        };
        txdgenProcess.ErrorDataReceived += onError;
        try
        {
            txdgenProcess.Start();
            converterStarted = true;
            txdgenProcess.BeginOutputReadLine();
            txdgenProcess.BeginErrorReadLine();
            if (!txdgenProcess.WaitForExit(waitMilliseconds))
            {
                if (!txdgenProcess.HasExited)
                {
                    try { txdgenProcess.Kill(); }
                    catch (InvalidOperationException) when (txdgenProcess.HasExited) { }
                }
                txdgenProcess.WaitForExit();
                throw new TimeoutException("Texture conversion timed out.");
            }
            txdgenProcess.WaitForExit();
            if (txdgenProcess.ExitCode != 0)
                throw new IOException($"Texture conversion failed with exit code {txdgenProcess.ExitCode}: {errors}");
        }
        catch
        {
            if (converterStarted && !txdgenProcess.HasExited)
            {
                try { txdgenProcess.Kill(); }
                catch (InvalidOperationException) when (txdgenProcess.HasExited) { }
                txdgenProcess.WaitForExit();
            }
            throw;
        }
        finally
        {
            txdgenProcess.ErrorDataReceived -= onError;
        }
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

        string ini = BuildIniContent(compress, generateMipmaps, customOutput);
        await File.WriteAllTextAsync(Path.Combine(TxdGenFolder, "txdgen.ini"), ini, cancellationToken).ConfigureAwait(false);

        var result = await ExternalProcessRunner.Default.RunAsync(
            new ExternalProcessRequest(
                FileName: Path.Combine(TxdGenFolder, "txdgen.exe"),
                WorkingDirectory: TxdGenFolder,
                Timeout: TimeSpan.FromMilliseconds(waitMilliseconds)),
            cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
            throw new IOException($"Texture conversion failed with exit code {result.ExitCode}: {result.StandardError}");
    }

    public void Initialize()
    {
        txdgenProcess?.Dispose();
        txdgenProcess = new Process();
        txdgenProcess.StartInfo.FileName = Path.Combine(TxdGenFolder, "txdgen.exe");
        txdgenProcess.StartInfo.WorkingDirectory = TxdGenFolder;
        txdgenProcess.StartInfo.CreateNoWindow = true;
        txdgenProcess.StartInfo.RedirectStandardOutput = true;
        txdgenProcess.StartInfo.RedirectStandardError = true;
        txdgenProcess.StartInfo.UseShellExecute = false;
        txdgenProcess.EnableRaisingEvents = true;
        converterInitialized = true;
        converterStarted = false;
    }

    public void Close()
    {
        if (converterInitialized && converterStarted && txdgenProcess != null && !txdgenProcess.HasExited)
            txdgenProcess.Kill();
    }

    public void CheckProcessState()
    {
        if (!txdgenProcess.HasExited)
        {
            txdgenProcess.Kill();
            txdgenProcess.WaitForExit();
            throw new TimeoutException("Texture conversion timed out.");
        }
        if (txdgenProcess.ExitCode != 0)
            throw new IOException($"Texture conversion failed with exit code {txdgenProcess.ExitCode}.");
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
