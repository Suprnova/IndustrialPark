using EvilHop.Assets;
using EvilHop.Blocks;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Archives;

public class LayerRepository
{
    private List<Layer> Layers;
    private readonly Dictionary<uint, int> assetLayerIndex = [];
    private bool hasDuplicateAssetIds;
    private AssetSession assetSession;
    private HIPB hipbBlock;

    internal AssetSession AssetSession => assetSession;
    internal HIPB HipbBlock => hipbBlock;

    public bool AutoLayers
    {
        get;
        set
        {
            if (value)
                DisposeSession();

            if (field != value)
            {
                field = value;
                AutoLayersChanged?.Invoke(value);
            }
        }
    }

    public event Action<bool> AutoLayersChanged;
    public event Action<int> LayerAdded;
    public event Action<int> LayerRemoved;
    public event Action<int, int> LayerSwapped;
    public event Action<int, LayerType> LayerTypeChanged;
    public event Action<int, string> LayerRenamed;
    public event Action<int[]> LayerIndicesSet;
    public event Action<int, uint> LayerAssetAdded;
    public event Action<int, uint> LayerAssetRemoved;
    public event Action<int, uint, uint> LayerAssetReplaced;

    public LayerRepository(bool autoLayers = false)
    {
        this.AutoLayers = autoLayers;
        Layers = [];
    }

    public LayerRepository(IReadOnlyList<ArchiveLayerEntry> layers, Func<int, string> getLayerName) : this(false)
    {
        for (int i = 0; i < layers.Count; i++)
        {
            var layer = LayerService.FromLayerEntry(layers[i], getLayerName(i));
            layer.OpenedAssetIDs = [.. layer.AssetIDs];
            Layers.Add(layer);
        }
        RebuildAssetLayerIndex();
    }

    internal void AttachSession(AssetSession session, HIPB hipb)
    {
        DisposeSession();
        assetSession = session;
        hipbBlock = hipb;
    }

    internal void DisposeSession()
    {
        var current = assetSession;
        assetSession = null;
        hipbBlock = null;
        current?.Dispose();
    }

    private bool IsValidIndex(int index) => !AutoLayers && index >= 0 && index < Layers.Count;

    public int LayerCount => Layers.Count;

    public LayerType GetLayerType(int index) => Layers[index].Type;

    public void SetLayerType(int index, LayerType type)
    {
        if (!IsValidIndex(index) || Layers[index].Type == type)
            return;

        LayerTypeChanged?.Invoke(index, type);
        Layers[index].Type = type;

        if (assetSession != null && index < assetSession.Layers.Count)
            assetSession.Layers[index].Type = type;
    }

    public string LayerToString(int index) => "Layer " + index.ToString("D2") + ": "
        + (string.IsNullOrWhiteSpace(Layers[index].LayerName) ? Layers[index].Type.ToString() : Layers[index].LayerName)
        + " [" + Layers[index].AssetIDs.Count() + "]";

    /// <remarks>
    /// Callers should treat the returned list as read-only; asset membership mutations
    /// must go through <see cref="AddAsset"/> and <see cref="RemoveAsset"/> so the reverse index stays synchronized.
    /// </remarks>
    public List<uint> GetLayerAssetIDs(int index) => IsValidIndex(index) ? Layers[index].AssetIDs : [];

    public int GetFirstActiveLayerIndex()
    {
        if (AutoLayers)
            return -1;
        for (int i = 0; i < Layers.Count; i++)
            if (Layers[i].AssetIDs.Count > 0)
                return i;
        return -1;
    }

    public int Add(LayerType layerType = LayerType.Default, int index = -1)
    {
        if (AutoLayers)
            return -1;

        if (index == -1 || index >= Layers.Count)
            index = Layers.Count;

        var layer = new Layer(layerType);
        Layers.Insert(index, layer);
        if (index < Layers.Count - 1)
            RebuildAssetLayerIndex();

        if (assetSession != null)
        {
            var evilLayer = assetSession.InsertLayer(index, layerType);
            evilLayer.DebugValue = unchecked((uint)-1);
            SyncLayerNamesFromHipb();
        }

        LayerAdded?.Invoke(index);

        return index;
    }

    public int Insert(int index, Layer layer)
    {
        if (AutoLayers || layer == null)
            return -1;

        if (index < 0 || index > Layers.Count)
            index = Layers.Count;

        layer.AssetIDs ??= [];
        Layers.Insert(index, layer);
        if (index < Layers.Count - 1)
        {
            RebuildAssetLayerIndex();
        }
        else
        {
            var assetIds = layer.AssetIDs;
            for (int j = 0; j < assetIds.Count; j++)
            {
                if (!assetLayerIndex.TryAdd(assetIds[j], index))
                    hasDuplicateAssetIds = true;
            }
        }

        if (assetSession != null)
        {
            var evilLayer = assetSession.InsertLayer(index, layer.Type);
            evilLayer.DebugValue = unchecked((uint)-1);
            if (hipbBlock != null)
            {
                if (string.IsNullOrWhiteSpace(layer.LayerName))
                    hipbBlock.LayerNames.Remove(index);
                else
                    hipbBlock.LayerNames[index] = layer.LayerName;
            }
            SyncLayerNamesFromHipb();
        }

        LayerAdded?.Invoke(index);

        return index;
    }

    public void Add(params IEnumerable<Layer> layers)
    {
        if (AutoLayers || layers == null)
            return;

        foreach (var layer in layers)
            Insert(Layers.Count, layer);
    }

    public void RemoveLayer(int index)
    {
        if (!IsValidIndex(index))
            return;

        LayerRemoved?.Invoke(index);
        Layers.RemoveAt(index);
        RebuildAssetLayerIndex();

        if (assetSession != null && index < assetSession.Layers.Count)
        {
            assetSession.RemoveLayer(assetSession.Layers[index]);
            SyncLayerNamesFromHipb();
        }
    }

    public void RemoveLayersOfType(LayerType type)
    {
        if (AutoLayers)
            return;

        var layers = Layers.Where(l => l.Type == type).ToList();
        foreach (var layer in layers)
        {
            int i = Layers.IndexOf(layer);
            LayerRemoved?.Invoke(i);
            Layers.RemoveAt(i);
            RebuildAssetLayerIndex();

            if (assetSession != null && i < assetSession.Layers.Count)
                assetSession.RemoveLayer(assetSession.Layers[i]);
        }

        if (assetSession != null)
            SyncLayerNamesFromHipb();
    }

    public void ClearLayers()
    {
        for (int i = Layers.Count - 1; i >= 0; i--)
            LayerRemoved?.Invoke(i);

        Layers = [];
        assetLayerIndex.Clear();
        hasDuplicateAssetIds = false;

        if (assetSession != null)
        {
            while (assetSession.Layers.Count > 0)
                assetSession.RemoveLayer(assetSession.Layers[assetSession.Layers.Count - 1]);
        }

        hipbBlock?.LayerNames.Clear();
    }

    public bool MoveLayerUp(int index) => SwapLayers(index, index - 1);

    public bool MoveLayerDown(int index) => SwapLayers(index, index + 1);

    public bool SwapLayers(int index1, int index2)
    {
        if (IsValidIndex(index1) && IsValidIndex(index2))
        {
            (Layers[index1], Layers[index2]) = (Layers[index2], Layers[index1]);

            if (index1 != index2)
            {
                if (hasDuplicateAssetIds)
                {
                    RebuildAssetLayerIndex();
                }
                else
                {
                    var firstAssets = Layers[index1].AssetIDs;
                    for (int i = 0; i < firstAssets.Count; i++)
                        assetLayerIndex[firstAssets[i]] = index1;

                    var secondAssets = Layers[index2].AssetIDs;
                    for (int i = 0; i < secondAssets.Count; i++)
                        assetLayerIndex[secondAssets[i]] = index2;
                }
            }

            if (assetSession != null && index1 != index2 && index1 < assetSession.Layers.Count && index2 < assetSession.Layers.Count)
            {
                int low = Math.Min(index1, index2);
                int high = Math.Max(index1, index2);
                if (high == low + 1)
                {
                    assetSession.MoveLayer(assetSession.Layers[high], low);
                }
                else
                {
                    assetSession.MoveLayer(assetSession.Layers[high], low);
                    assetSession.MoveLayer(assetSession.Layers[low + 1], high);
                }
                SyncLayerNamesFromHipb();
            }

            LayerSwapped?.Invoke(index1, index2);
            return true;
        }
        return false;
    }

    public int GetLayerFromAssetID(uint assetID) =>
        AutoLayers ? -1 : (assetLayerIndex.TryGetValue(assetID, out int layerIndex) ? layerIndex : -1);

    public bool RenameLayer(int index, string name)
    {
        if (!IsValidIndex(index))
            return false;

        LayerRenamed?.Invoke(index, name);
        Layers[index].LayerName = name;

        if (hipbBlock != null)
        {
            if (string.IsNullOrWhiteSpace(name))
                hipbBlock.LayerNames.Remove(index);
            else
                hipbBlock.LayerNames[index] = name;
        }

        return true;
    }

    public void SetLayerIndices(int[] indices)
    {
        if (LayerCount != indices.Length)
            return;

        var newLayers = new Layer[indices.Length];
        for (int i = 0; i < indices.Length; i++)
            newLayers[indices[i]] = Layers[i];

        Layers = newLayers.ToList();
        RebuildAssetLayerIndex();

        ApplySessionLayerPermutation(indices);

        LayerIndicesSet?.Invoke(indices);
    }

    public void AddAsset(int layerIndex, uint assetID)
    {
        if (AutoLayers || !IsValidIndex(layerIndex))
            return;

        if (assetLayerIndex.TryGetValue(assetID, out int existingLayer))
        {
            if (existingLayer == layerIndex)
                return;

            if (Layers[layerIndex].AssetIDs.Contains(assetID))
                return;

            Layers[layerIndex].AssetIDs.Add(assetID);
            hasDuplicateAssetIds = true;
            if (layerIndex < existingLayer)
                assetLayerIndex[assetID] = layerIndex;
        }
        else
        {
            Layers[layerIndex].AssetIDs.Add(assetID);
            assetLayerIndex[assetID] = layerIndex;
        }

        LayerAssetAdded?.Invoke(layerIndex, assetID);
    }

    public bool RemoveAsset(uint assetID)
    {
        if (AutoLayers)
            return false;

        if (!assetLayerIndex.TryGetValue(assetID, out int layerIndex))
            return false;

        if (!Layers[layerIndex].AssetIDs.Remove(assetID))
            return false;

        if (hasDuplicateAssetIds)
        {
            int nextLayer = FindFirstLayerContaining(assetID, layerIndex);
            if (nextLayer != -1)
                assetLayerIndex[assetID] = nextLayer;
            else
                assetLayerIndex.Remove(assetID);
        }
        else
        {
            assetLayerIndex.Remove(assetID);
        }

        LayerAssetRemoved?.Invoke(layerIndex, assetID);
        return true;
    }

    public bool ReplaceAsset(int layerIndex, uint oldAssetID, uint newAssetID)
    {
        if (AutoLayers || !IsValidIndex(layerIndex))
            return false;

        var assetIds = Layers[layerIndex].AssetIDs;
        int slotIndex = assetIds.IndexOf(oldAssetID);
        if (slotIndex == -1)
            return false;

        if (oldAssetID == newAssetID)
            return true;

        if (assetIds.Contains(newAssetID))
            return false;

        assetIds[slotIndex] = newAssetID;
        Layers[layerIndex].ReplaceOpenedAssetID(oldAssetID, newAssetID);

        if (assetLayerIndex.TryGetValue(oldAssetID, out int oldMappedLayer) && oldMappedLayer == layerIndex)
        {
            if (hasDuplicateAssetIds)
            {
                int nextLayer = FindFirstLayerContaining(oldAssetID, layerIndex);
                if (nextLayer != -1)
                    assetLayerIndex[oldAssetID] = nextLayer;
                else
                    assetLayerIndex.Remove(oldAssetID);
            }
            else
            {
                assetLayerIndex.Remove(oldAssetID);
            }
        }

        if (assetLayerIndex.TryGetValue(newAssetID, out int existingNewLayer))
        {
            hasDuplicateAssetIds = true;
            if (layerIndex < existingNewLayer)
                assetLayerIndex[newAssetID] = layerIndex;
        }
        else
        {
            assetLayerIndex[newAssetID] = layerIndex;
        }

        LayerAssetReplaced?.Invoke(layerIndex, oldAssetID, newAssetID);
        return true;
    }

    public int GetOrCreateLayerOfType(LayerType layerType)
    {
        if (AutoLayers)
            return -1;
        int layerIndex = Layers.FindIndex(l => l.Type == layerType);
        if (layerIndex == -1)
            layerIndex = Add(layerType);
        return layerIndex;
    }

    public IEnumerable<ArchiveLayerEntry> ToLayerEntries() => Layers.Select(l => l.ToLayerEntry());

    public void SetLayers(IEnumerable<Layer> layers)
    {
        for (int i = Layers.Count - 1; i >= 0; i--)
            LayerRemoved?.Invoke(i);

        Layers = [.. layers];
        RebuildAssetLayerIndex();

        if (assetSession != null)
        {
            while (assetSession.Layers.Count > 0)
                assetSession.RemoveLayer(assetSession.Layers[assetSession.Layers.Count - 1]);

            for (int i = 0; i < Layers.Count; i++)
            {
                var evilLayer = assetSession.InsertLayer(i, Layers[i].Type);
                evilLayer.DebugValue = unchecked((uint)-1);
                if (hipbBlock != null)
                {
                    if (string.IsNullOrWhiteSpace(Layers[i].LayerName))
                        hipbBlock.LayerNames.Remove(i);
                    else
                        hipbBlock.LayerNames[i] = Layers[i].LayerName;
                }
            }
        }

        for (int i = 0; i < Layers.Count; i++)
            LayerAdded?.Invoke(i);
    }

    public void SortLayers(GameVersion game)
    {
        List<Layer> layersOld = [.. Layers];
        Layers = [.. Layers.OrderBy(f => LayerService.LayerTypeGenericToSpecific(f.Type, game), new LayerComparer(game))];
        RebuildAssetLayerIndex();

        var indices = new int[Layers.Count];
        for (int i = 0; i < Layers.Count; i++)
            indices[i] = Layers.IndexOf(layersOld[i]);

        ApplySessionLayerPermutation(indices);

        LayerIndicesSet?.Invoke(indices);
    }

    public string GetLayerName(int index) => IsValidIndex(index) ? Layers[index].LayerName : null;

    public Dictionary<int, string> GetLayerNames()
    {
        if (assetSession != null && hipbBlock != null)
        {
            return hipbBlock.LayerNames
                .Where(kv => kv.Key >= 0 && kv.Key < Layers.Count && !string.IsNullOrWhiteSpace(kv.Value))
                .ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        return Layers
            .Select((l, i) => (l, i))
            .Where(x => !string.IsNullOrWhiteSpace(x.l.LayerName))
            .ToDictionary(x => x.i, x => x.l.LayerName);
    }

    public int GetJSPInfoInsertIndex()
    {
        int lastJSPINFOIndex = Layers.FindLastIndex(l => l.Type == LayerType.JSPInfo);
        if (lastJSPINFOIndex == -1)
            lastJSPINFOIndex = Layers.FindLastIndex(l => l.Type == LayerType.TextureStream);
        if (lastJSPINFOIndex == -1)
            lastJSPINFOIndex = Layers.FindLastIndex(l => l.Type == LayerType.Texture);

        return lastJSPINFOIndex != -1 ? (lastJSPINFOIndex + 1) : 0;
    }

    public int CreateNewTextureLayer()
    {
        if (AutoLayers)
            return -1;
        int index = Layers.FindLastIndex(l => l.Type == LayerType.Texture) + 1;
        return Add(LayerType.Texture, index);
    }

    private void ApplySessionLayerPermutation(int[] indices)
    {
        if (assetSession == null || assetSession.Layers.Count != indices.Length)
            return;

        var oldEvilLayers = assetSession.Layers.ToArray();
        var targetEvilLayers = new EvilHop.Assets.Layer[indices.Length];
        for (int i = 0; i < indices.Length; i++)
            targetEvilLayers[indices[i]] = oldEvilLayers[i];

        for (int targetIdx = 0; targetIdx < targetEvilLayers.Length; targetIdx++)
        {
            if (!ReferenceEquals(assetSession.Layers[targetIdx], targetEvilLayers[targetIdx]))
                assetSession.MoveLayer(targetEvilLayers[targetIdx], targetIdx);
        }

        SyncLayerNamesFromHipb();
    }

    private void SyncLayerNamesFromHipb()
    {
        if (hipbBlock == null)
            return;

        for (int i = 0; i < Layers.Count; i++)
            Layers[i].LayerName = hipbBlock.LayerNames.TryGetValue(i, out string name) ? name : null;
    }

    private void RebuildAssetLayerIndex()
    {
        assetLayerIndex.Clear();
        hasDuplicateAssetIds = false;
        for (int i = 0; i < Layers.Count; i++)
        {
            var assetIds = Layers[i].AssetIDs;
            for (int j = 0; j < assetIds.Count; j++)
            {
                if (!assetLayerIndex.TryAdd(assetIds[j], i))
                    hasDuplicateAssetIds = true;
            }
        }
    }

    private int FindFirstLayerContaining(uint assetID, int startLayerIndex)
    {
        for (int i = startLayerIndex; i < Layers.Count; i++)
        {
            if (Layers[i].AssetIDs.Contains(assetID))
                return i;
        }
        return -1;
    }
}
