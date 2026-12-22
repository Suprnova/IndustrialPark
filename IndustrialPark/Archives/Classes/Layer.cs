using IndustrialPark.Archives.Container;
using System.Collections.Generic;

namespace IndustrialPark.Archives;

public class Layer
{
    public LayerType Type;
    public List<uint> AssetIDs;
    public string LayerName;

    /// <summary>
    /// The assets this layer was opened with, or <see langword="null"/> for a layer made since.
    /// </summary>
    internal List<uint> OpenedAssetIDs;

    public Layer(LayerType type)
    {
        Type = type;
        AssetIDs = new List<uint>();
        LayerName = null;
    }

    public Layer(LayerType type, int assetCountBuffer, string layerName)
    {
        Type = type;
        AssetIDs = new List<uint>(assetCountBuffer);
        LayerName = layerName;
    }

    public ArchiveLayerEntry ToLayerEntry() => new()
    {
        Type = Type,
        AssetIds = AssetIDs,
        DebugValue = -1,
        KeepsOpenedOrder = KeepsOpenedOrder()
    };

    private bool KeepsOpenedOrder()
    {
        if (OpenedAssetIDs == null)
            return false;

        int kept = 0;
        for (int i = 0; i < OpenedAssetIDs.Count && kept < AssetIDs.Count; i++)
            if (OpenedAssetIDs[i] == AssetIDs[kept])
                kept++;
        return kept == AssetIDs.Count;
    }

    internal void ReplaceOpenedAssetID(uint oldAssetID, uint newAssetID)
    {
        if (OpenedAssetIDs == null || oldAssetID == newAssetID)
            return;

        int index = OpenedAssetIDs.IndexOf(oldAssetID);
        if (index >= 0)
            OpenedAssetIDs[index] = newAssetID;
    }
}
