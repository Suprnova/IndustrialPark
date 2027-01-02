using IndustrialPark.Archives;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;

namespace IndustrialPark.ArchiveEditors.Other;

[Flags]
public enum EditorUpdateKind
{
    None = 0,
    CloseAllState = 1 << 0,
    VisibilityButtons = 1 << 1,
    Toolbar = 1 << 2,
    SceneMatrices = 1 << 3,

    WorkspaceUi = CloseAllState | VisibilityButtons,
    WorkspaceUiWithToolbar = CloseAllState | VisibilityButtons | Toolbar,
    All = CloseAllState | VisibilityButtons | Toolbar | SceneMatrices,
}

public static class EditorUpdateClassifier
{
    public static bool RequiresSceneMatrices(AssetKind kind) => kind.AssetType switch
    {
        AssetType.Model or
        AssetType.ModelInfo or
        AssetType.BSP or
        AssetType.JSP or
        AssetType.PipeInfoTable or
        AssetType.LODTable or
        AssetType.Wireframe or
        AssetType.Spline or
        AssetType.NavigationMesh or
        AssetType.GrassMesh or
        AssetType.DashTrack or
        AssetType.ZipLine or
        AssetType.Volume or
        AssetType.Light or
        AssetType.Duplicator or
        AssetType.Camera or
        AssetType.Marker or
        AssetType.MovePoint or
        AssetType.SoundFX or
        AssetType.SoundEffect => true,
        _ => false,
    };

    public static bool RequiresSceneMatrices(
        AssetHost host,
        IAssetTransformAdapterFactory transformAdapterFactory = null)
    {
        if (host == null)
            return false;

        if (RequiresSceneMatrices(host.AssetKind))
            return true;

        var factory = transformAdapterFactory ?? DefaultAssetTransformAdapterFactory.Instance;
        return factory.CreateTransformAdapter(host) != null;
    }

    public static EditorUpdateKind ClassifyHosts(
        IEnumerable<AssetHost> hosts,
        IAssetTransformAdapterFactory transformAdapterFactory = null)
    {
        if (hosts == null)
            return EditorUpdateKind.None;

        EditorUpdateKind result = EditorUpdateKind.None;
        foreach (AssetHost host in hosts)
        {
            if (host == null)
                continue;

            result |= EditorUpdateKind.WorkspaceUi;
            if (!result.HasFlag(EditorUpdateKind.SceneMatrices) &&
                RequiresSceneMatrices(host, transformAdapterFactory))
            {
                result |= EditorUpdateKind.SceneMatrices;
            }
        }

        return result;
    }
}
