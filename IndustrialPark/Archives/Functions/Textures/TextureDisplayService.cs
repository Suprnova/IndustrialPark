using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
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

    public void SetupTextureDisplay(
        IEnumerable<AssetRWTX> assets,
        IArchiveDisplaySink displaySink = null,
        IArchivePromptService promptService = null)
    {
        displaySink ??= ArchiveHostDefaults.Current.Display;
        promptService ??= ArchiveHostDefaults.Current.Prompts;

        displaySink.BeginTextureUpdates();
        try
        {
            foreach (var rwtx in assets)
                EnableTextureForDisplay(rwtx, displaySink, promptService);
        }
        finally
        {
            displaySink.EndTextureUpdates();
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
        var decoded = new List<PreDecodedTexture>();
        var errors = new List<TextureDecodeError>();
        try
        {
            if (assets != null)
            {
                foreach (var rwtx in assets)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (rwtx == null)
                        continue;

                    if (TryDecodeTextureForDisplay(rwtx, out var preDecoded, out var error))
                        decoded.Add(preDecoded);
                    else if (error != null)
                        errors.Add(error);
                }
            }
        }
        catch (OperationCanceledException)
        {
            foreach (var texture in decoded)
                texture.ReleaseBuffers();
            decoded.Clear();
            throw;
        }

        return new PreDecodedTextureBatch(decoded, errors);
    }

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
