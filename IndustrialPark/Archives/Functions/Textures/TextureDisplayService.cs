using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace IndustrialPark.Archives;

public sealed class TextureDisplayService
{
    public static TextureDisplayService Default { get; } = new TextureDisplayService(TextureBitmapDecoder.Default);

    private readonly TextureBitmapDecoder decoder;

    public TextureDisplayService(TextureBitmapDecoder decoder)
    {
        this.decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
    }

    private readonly record struct FallbackDecodeItem(int SlotIndex, AssetRWTX Asset, NamedTexture Texture, int RenderWareVersion);

    public void SetupTextureDisplay(
        IEnumerable<AssetRWTX> assets,
        IArchiveDisplaySink displaySink = null,
        IArchivePromptService promptService = null)
    {
        displaySink ??= ArchiveHostDefaults.Current.Display;
        promptService ??= ArchiveHostDefaults.Current.Prompts;

        var batch = PreDecodeTexturesForDisplay(assets);
        try
        {
            displaySink.BeginTextureUpdates();
            try
            {
                foreach (var texture in batch.Textures)
                {
                    if (texture.Mipmaps == null)
                        continue;

                    try
                    {
                        displaySink.AddTextureMipmaps(
                            texture.TextureName,
                            texture.TextureNativeStruct,
                            texture.Width,
                            texture.Height,
                            texture.Mipmaps);
                    }
                    catch (Exception ex)
                    {
                        promptService.ShowMessage($"Unable to add {texture.AssetName} to texture display: {ex.Message}");
                    }
                    finally
                    {
                        texture.ReleaseBuffers();
                    }
                }

                foreach (var error in batch.Errors)
                    promptService.ShowMessage(error.Message);
            }
            finally
            {
                displaySink.EndTextureUpdates();
            }
        }
        finally
        {
            batch.ReleaseBuffers();
        }
    }

    public bool TryDecodeTextureForDisplay(
        AssetRWTX rwtx,
        out PreDecodedTexture preDecoded,
        out TextureDecodeError error)
    {
        ArgumentNullException.ThrowIfNull(rwtx);

        try
        {
            var texture = new NamedTexture(DisplayTextureName(rwtx.assetName, out _), rwtx.Native);
            var decoded = decoder.DecodeNative(texture.Native, true);
            if (!decoded.HasValue)
                decoder.DecodeFallback([texture], true, (_, value) => decoded = value);
            if (!decoded.HasValue)
                throw new InvalidDataException($"Unable to decode texture '{texture.Name}'.");

            preDecoded = new PreDecodedTexture(
                rwtx.assetID,
                rwtx.assetName,
                texture.Name,
                texture.Native.textureNativeStruct,
                decoded.Value.Width,
                decoded.Value.Height,
                decoded.Value.Mipmaps);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            preDecoded = null;
            error = new TextureDecodeError(
                rwtx.assetID,
                rwtx.assetName,
                $"Unable to add {rwtx.assetName} to texture display: {ex.Message}",
                ex);
            return false;
        }
    }

    public PreDecodedTextureBatch PreDecodeTexturesForDisplay(
        IEnumerable<AssetRWTX> assets,
        CancellationToken cancellationToken = default)
    {
        var decodedSlots = new List<PreDecodedTexture>();
        var errorSlots = new List<TextureDecodeError>();
        var fallbackItems = new List<FallbackDecodeItem>();
        try
        {
            if (assets != null)
            {
                foreach (var rwtx in assets)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (rwtx == null)
                        continue;

                    int slotIndex = decodedSlots.Count;
                    decodedSlots.Add(null);
                    errorSlots.Add(null);

                    try
                    {
                        var texture = new NamedTexture(DisplayTextureName(rwtx.assetName, out _), rwtx.Native);
                        var decoded = decoder.DecodeNative(texture.Native, true);
                        if (decoded.HasValue)
                        {
                            decodedSlots[slotIndex] = CreatePreDecodedTexture(rwtx, texture, decoded.Value);
                        }
                        else
                        {
                            if (texture.Native == null)
                                throw new InvalidDataException($"Unable to decode texture '{texture.Name}'.");
                            int rwVersion = texture.Native.renderWareVersion.Write();
                            fallbackItems.Add(new FallbackDecodeItem(slotIndex, rwtx, texture, rwVersion));
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        errorSlots[slotIndex] = CreateDecodeError(rwtx, ex);
                    }
                }
            }

            if (fallbackItems.Count > 0)
            {
                foreach (var group in fallbackItems.GroupBy(item => item.RenderWareVersion))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var groupItems = group.ToList();
                    var namedTextures = new List<NamedTexture>(groupItems.Count);
                    for (int i = 0; i < groupItems.Count; i++)
                        namedTextures.Add(groupItems[i].Texture);

                    try
                    {
                        decoder.DecodeFallback(
                            namedTextures,
                            allMipmaps: true,
                            (groupIndex, decodedValue) =>
                            {
                                var entry = groupItems[groupIndex];
                                decodedSlots[entry.SlotIndex] = CreatePreDecodedTexture(entry.Asset, entry.Texture, decodedValue);
                            },
                            cancellationToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        if (groupItems.Count == 1)
                        {
                            var single = groupItems[0];
                            if (decodedSlots[single.SlotIndex] == null)
                                errorSlots[single.SlotIndex] = CreateDecodeError(single.Asset, ex);
                        }
                        else
                        {
                            RetryFallbackGroupIndividually(groupItems, decodedSlots, errorSlots, cancellationToken);
                        }
                    }

                    for (int i = 0; i < groupItems.Count; i++)
                    {
                        var entry = groupItems[i];
                        if (decodedSlots[entry.SlotIndex] == null && errorSlots[entry.SlotIndex] == null)
                        {
                            errorSlots[entry.SlotIndex] = CreateDecodeError(
                                entry.Asset,
                                new InvalidDataException($"Unable to decode texture '{entry.Texture.Name}'."));
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            for (int i = 0; i < decodedSlots.Count; i++)
                decodedSlots[i]?.ReleaseBuffers();
            decodedSlots.Clear();
            throw;
        }

        var finalDecoded = new List<PreDecodedTexture>(decodedSlots.Count);
        for (int i = 0; i < decodedSlots.Count; i++)
        {
            if (decodedSlots[i] != null)
                finalDecoded.Add(decodedSlots[i]);
        }

        var finalErrors = new List<TextureDecodeError>();
        for (int i = 0; i < errorSlots.Count; i++)
        {
            if (errorSlots[i] != null)
                finalErrors.Add(errorSlots[i]);
        }

        return new PreDecodedTextureBatch(finalDecoded, finalErrors);
    }

    private void RetryFallbackGroupIndividually(
        List<FallbackDecodeItem> groupItems,
        List<PreDecodedTexture> decodedSlots,
        List<TextureDecodeError> errorSlots,
        CancellationToken cancellationToken)
    {
        for (int i = 0; i < groupItems.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var entry = groupItems[i];
            if (decodedSlots[entry.SlotIndex] != null)
                continue;

            try
            {
                decoder.DecodeFallback(
                    [entry.Texture],
                    allMipmaps: true,
                    (_, decodedValue) => decodedSlots[entry.SlotIndex] = CreatePreDecodedTexture(entry.Asset, entry.Texture, decodedValue),
                    cancellationToken);

                if (decodedSlots[entry.SlotIndex] == null)
                    throw new InvalidDataException($"Unable to decode texture '{entry.Texture.Name}'.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errorSlots[entry.SlotIndex] = CreateDecodeError(entry.Asset, ex);
            }
        }
    }

    private static PreDecodedTexture CreatePreDecodedTexture(
        AssetRWTX rwtx,
        NamedTexture texture,
        DecodedTexture decoded) =>
        new PreDecodedTexture(
            rwtx.assetID,
            rwtx.assetName,
            texture.Name,
            texture.Native.textureNativeStruct,
            decoded.Width,
            decoded.Height,
            decoded.Mipmaps);

    private static TextureDecodeError CreateDecodeError(AssetRWTX rwtx, Exception ex) =>
        new TextureDecodeError(
            rwtx.assetID,
            rwtx.assetName,
            $"Unable to add {rwtx.assetName} to texture display: {ex.Message}",
            ex);

    public void UploadPreDecodedTextures(
        PreDecodedTextureBatch batch,
        IArchiveDisplaySink displaySink = null)
    {
        if (batch == null)
            return;

        displaySink ??= ArchiveHostDefaults.Current.Display;
        displaySink.BeginTextureUpdates();
        try
        {
            UploadPreDecodedTexturesCore(batch, displaySink);
        }
        finally
        {
            batch.ReleaseBuffers();
            displaySink.EndTextureUpdates();
        }
    }

    internal static void UploadPreDecodedTexturesCore(
        PreDecodedTextureBatch batch,
        IArchiveDisplaySink displaySink)
    {
        if (batch == null)
            return;

        foreach (var texture in batch.Textures)
        {
            if (texture.Mipmaps == null)
                continue;

            displaySink.AddTextureMipmaps(
                texture.TextureName,
                texture.TextureNativeStruct,
                texture.Width,
                texture.Height,
                texture.Mipmaps);
            texture.ReleaseBuffers();
        }
    }

    public void EnableTextureForDisplay(
        AssetRWTX rwtx,
        IArchiveDisplaySink displaySink = null,
        IArchivePromptService promptService = null)
    {
        displaySink ??= ArchiveHostDefaults.Current.Display;
        promptService ??= ArchiveHostDefaults.Current.Prompts;

        if (TryDecodeTextureForDisplay(rwtx, out var preDecoded, out var error))
        {
            try
            {
                displaySink.AddTextureMipmaps(
                    preDecoded.TextureName,
                    preDecoded.TextureNativeStruct,
                    preDecoded.Width,
                    preDecoded.Height,
                    preDecoded.Mipmaps);
            }
            catch (Exception ex)
            {
                promptService.ShowMessage($"Unable to add {rwtx.assetName} to texture display: {ex.Message}");
            }
            finally
            {
                preDecoded.ReleaseBuffers();
            }
        }
        else if (error != null)
        {
            promptService.ShowMessage(error.Message);
        }
    }

    internal static string DisplayTextureName(string name, out bool isRw3)
    {
        isRw3 = name.EndsWith(".RW3");
        if (name.Length == 31 && !isRw3)
        {
            if (name.EndsWith(".RW"))
            {
                isRw3 = true;
                return name.Substring(0, name.Length - 3);
            }
            if (name.EndsWith(".R"))
            {
                isRw3 = true;
                return name.Substring(0, name.Length - 2);
            }
            if (name.EndsWith("."))
            {
                isRw3 = true;
                return name.Substring(0, name.Length - 1);
            }
        }
        return isRw3 ? name.Substring(0, name.Length - 4) : name;
    }
}
