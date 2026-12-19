using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;

namespace IndustrialPark.ArchiveEditors;

internal static class AssetEditorFactory
{
    public static InternalEditor CreateAssetEditor(AssetHost host, ArchiveEditor ae)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (host.LegacyAsset != null)
        {
            return host.LegacyAsset switch
            {
                AssetRenderWareModel model when model.IsCollisionModel => new InternalCollModelEditor(model, ae),
                AssetRenderWareModel model => new InternalModelEditor(model, ae),
                AssetFLY => new InternalFlyEditor(host, ae),
                AssetRWTX rwtx => new InternalTextureEditor(rwtx, ae),
                AssetSound sound => new InternalSoundEditor(sound, ae),
                AssetTEXT => new InternalTextEditor(host, ae),
                _ => new InternalAssetEditor(host, ae),
            };
        }

        if (host.EvilHopAsset != null)
        {
            return host.EvilHopAsset switch
            {
                EvilHop.Assets.TextAsset => new InternalTextEditor(host, ae),
                EvilHop.Assets.FlyAsset => new InternalFlyEditor(host, ae),
                _ => new InternalAssetEditor(host, ae),
            };
        }

        return new InternalAssetEditor(host, ae);
    }

    public static AssetHost ResolveHostForAsset(Asset asset, Func<Asset, ArchiveEditor> resolveArchiveEditor = null)
    {
        ArgumentNullException.ThrowIfNull(asset);

        var ae = resolveArchiveEditor != null
            ? resolveArchiveEditor(asset)
            : Program.ArchiveManager?.ArchiveEditorContainingAsset(asset);
        if (ae?.archive != null && ae.archive.TryGetHost(asset.assetID, out var existingHost) && ReferenceEquals(existingHost.LegacyAsset, asset))
            return existingHost;

        return AssetHost.FromLegacy(asset, ae?.archive?.Platform ?? Platform.GameCube, asset.alignment);
    }

    public static bool MatchesHost(InternalEditor editor, AssetHost host)
    {
        if (editor == null || host == null)
            return false;

        return MatchesHost(editor.GetAssetHost(), editor.GetAsset(), host);
    }

    public static bool MatchesHost(AssetHost editorHost, Asset editorLegacyAsset, AssetHost host)
    {
        if (host == null)
            return false;
        if (ReferenceEquals(editorHost, host))
            return true;
        if (host.LegacyAsset != null && ReferenceEquals(editorLegacyAsset, host.LegacyAsset))
            return true;
        if (host.EvilHopAsset != null && ReferenceEquals(editorHost?.EvilHopAsset, host.EvilHopAsset))
            return true;
        return false;
    }
}
