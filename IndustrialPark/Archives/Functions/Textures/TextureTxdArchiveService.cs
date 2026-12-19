using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.Archives;

public sealed class TextureTxdArchiveService
{
    public static TextureTxdArchiveService Default { get; } = new TextureTxdArchiveService();

    public TextureTxdExportSnapshot CaptureTxdExportSnapshot(IEnumerable<AssetRWTX> assets)
    {
        var textNativeList = new List<TextureNative_0015>();
        var warnings = new List<string>();
        int fileVersion = 0;

        if (assets != null)
        {
            foreach (var asset in assets)
            {
                if (asset == null)
                    continue;

                try
                {
                    var natives = asset.Natives ?? throw new InvalidDataException("Texture asset has no native entries.");
                    foreach (var native in natives)
                    {
                        var texture = TextureNativeCloner.Clone(native);
                        fileVersion = texture.renderWareVersion;
                        texture.textureNativeStruct.textureName = TextureDisplayService.DisplayTextureName(asset.assetName, out bool isRw3);
                        if (isRw3)
                            texture.textureNativeStruct.textureName += ".RW3";
                        textNativeList.Add(texture);
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add($"Unable to add {asset.assetName} to TXD archive: {ex.Message}");
                }
            }
        }

        return new TextureTxdExportSnapshot(textNativeList, fileVersion, warnings);
    }

    public void ExportTxd(IEnumerable<AssetRWTX> assets, string fileName, IArchivePromptService promptService = null)
    {
        var snapshot = CaptureTxdExportSnapshot(assets);
        ExportTxd(snapshot, fileName, promptService);
    }

    public void ExportTxd(TextureTxdExportSnapshot snapshot, string fileName, IArchivePromptService promptService = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        promptService ??= ArchiveHostDefaults.Current.Prompts;

        foreach (var warning in snapshot.Warnings)
            promptService.ShowMessage(warning);

        var orderedTextures = snapshot.Textures
            .OrderBy(f => f.textureNativeStruct.textureName)
            .ToList();
        var rws = new TextureDictionary_0016(orderedTextures);

        File.WriteAllBytes(fileName, ReadFileMethods.ExportRenderWareFile(rws, snapshot.FileVersion));
    }

    public List<AssetRWTX> ImportTxd(string fileName, GameVersion game)
    {
        var assets = new List<AssetRWTX>();

        foreach (RWSection rw in ReadFileMethods.ReadRenderWareFile(fileName))
        {
            if (rw is TextureDictionary_0016 td)
            {
                foreach (TextureNative_0015 tn in td.textureNativeList)
                {
                    string textureName = tn.textureNativeStruct.textureName;
                    byte[] data = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(tn), tn.renderWareVersion);

                    if (game == GameVersion.N100F)
                        RenderWareTextureVersionHelper.FixTextureForScooby(ref data);

                    assets.Add(new AssetRWTX(textureName, data));
                }
            }
        }

        return assets;
    }
}
