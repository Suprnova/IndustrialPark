using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using static IndustrialPark.Archives.TextureIOHelper;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public readonly record struct TextureFilePartitionResult(
        IReadOnlyList<string> Accepted,
        IReadOnlyList<string> Skipped);

    public readonly record struct TextureImportPathPartition(
        IReadOnlyList<string> RwTexFiles,
        IReadOnlyList<string> BitmapFiles);

    public readonly record struct TextureCompressionFlags(bool TransFix, bool Compress);

    public static class ImportTexturesCoordinator
    {
        public const int MaxTextureNameLength = 31;

        public static TextureFilePartitionResult PartitionFilesByNameLength(IEnumerable<string> files)
        {
            var accepted = new List<string>();
            var skipped = new List<string>();

            if (files == null)
                return new TextureFilePartitionResult(accepted, skipped);

            foreach (string file in files)
            {
                if (string.IsNullOrEmpty(file))
                    continue;

                if (Path.GetFileNameWithoutExtension(file).Length <= MaxTextureNameLength)
                    accepted.Add(file);
                else
                    skipped.Add(file);
            }

            return new TextureFilePartitionResult(accepted, skipped);
        }

        public static string FormatSkippedTexturesWarning(IReadOnlyList<string> skipped)
        {
            if (skipped == null || skipped.Count == 0)
                return null;

            return skipped.Count == 1
                ? $"Unable to add texture {skipped[0]}: name must not exceed {MaxTextureNameLength} characters."
                : $"Unable to add {skipped.Count} textures: names must not exceed {MaxTextureNameLength} characters.";
        }

        public static TextureImportPathPartition PartitionImportPaths(IEnumerable<string> filePaths)
        {
            var rwTexFiles = new List<string>();
            var bitmapFiles = new List<string>();

            if (filePaths == null)
                return new TextureImportPathPartition(rwTexFiles, bitmapFiles);

            foreach (string path in filePaths)
            {
                if (string.IsNullOrEmpty(path))
                    continue;

                if (string.Equals(Path.GetExtension(path), ".rwtex", StringComparison.OrdinalIgnoreCase))
                    rwTexFiles.Add(path);
                else
                    bitmapFiles.Add(path);
            }

            return new TextureImportPathPartition(rwTexFiles, bitmapFiles);
        }

        public static string BuildTextureAssetName(string filePath, bool appendRw3) =>
            Path.GetFileNameWithoutExtension(filePath) + (appendRw3 ? ".RW3" : "");

        public static TextureCompressionFlags ReconcileCompressionFlags(
            bool transFixChecked,
            bool compressChecked,
            bool transFixChanged)
        {
            if (transFixChanged && transFixChecked)
                return new TextureCompressionFlags(TransFix: true, Compress: false);

            if (!transFixChanged && compressChecked)
                return new TextureCompressionFlags(TransFix: false, Compress: true);

            return new TextureCompressionFlags(transFixChecked, compressChecked);
        }

        public static void ApplyScoobyTextureFix(
            GameVersion game,
            Platform platform,
            IList<AssetRecord> records,
            CancellationToken cancellationToken = default,
            Func<byte[], byte[]> fixForScooby = null)
        {
            if (game != GameVersion.N100F || records == null)
                return;

            for (int i = 0; i < records.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                byte[] data = records[i].Data;
                if (fixForScooby != null)
                {
                    data = fixForScooby(data);
                }
                else
                {
                    FixTextureForScooby(ref data);
                }

                if (platform == Platform.GameCube && data != null && data.Length > 0x8E) // TEMP FIX
                    data[0x8E] = 0x1;

                records[i] = records[i] with { Data = data };
            }
        }

        public static async Task<List<AssetRecord>> ImportTexturesAsync(
            GameVersion game,
            Platform platform,
            IReadOnlyList<string> filePaths,
            bool appendRw3,
            bool flip,
            bool mipmaps,
            bool compress,
            bool transFix,
            IProgress<OperationProgress> progress = null,
            CancellationToken cancellationToken = default,
            Func<string, CancellationToken, Task<byte[]>> readRwTexDataAsync = null,
            Func<IReadOnlyList<string>, IProgress<OperationProgress>, CancellationToken, Task<List<AssetRecord>>> createFromBitmapsAsync = null,
            Func<byte[], byte[]> fixForScooby = null)
        {
            ArgumentNullException.ThrowIfNull(filePaths);

            var result = new List<AssetRecord>();
            var forBitmap = new List<string>();

            for (int i = 0; i < filePaths.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string filePath = filePaths[i];
                if (string.Equals(Path.GetExtension(filePath), ".rwtex", StringComparison.OrdinalIgnoreCase))
                {
                    progress?.Report(OperationProgress.Create(i, filePaths.Count, Path.GetFileName(filePath)));
                    byte[] data;
                    if (readRwTexDataAsync != null)
                    {
                        data = await readRwTexDataAsync(filePath, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        byte[] rawBytes = await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
                        data = ReadFileMethods.ExportRenderWareFile(
                            new TextureDictionary_0016(new TextureNative_0015(rawBytes)),
                            currentTextureVersion(game, platform));
                    }

                    string assetName = BuildTextureAssetName(filePath, appendRw3);
                    result.Add(new AssetRecord(assetName, AssetType.Texture, AssetService.AssetFlagsFromAssetType(AssetType.Texture, game, platform), data, game, platform));
                }
                else
                {
                    forBitmap.Add(filePath);
                }
            }

            if (forBitmap.Count > 0)
            {
                List<AssetRecord> bitmapRecords = createFromBitmapsAsync != null
                    ? await createFromBitmapsAsync(forBitmap, progress, cancellationToken).ConfigureAwait(false)
                    : await CreateRWTXsFromBitmapsAsync(
                        game,
                        platform,
                        forBitmap,
                        appendRw3,
                        flip,
                        mipmaps,
                        compress,
                        transFix,
                        progress,
                        cancellationToken).ConfigureAwait(false);

                result.AddRange(bitmapRecords);
            }

            ApplyScoobyTextureFix(game, platform, result, cancellationToken, fixForScooby);
            return result;
        }
    }
}
