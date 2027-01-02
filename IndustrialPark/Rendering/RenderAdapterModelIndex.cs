using System.Buffers;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

internal sealed class RenderAdapterModelIndex
{
    private readonly Dictionary<uint, HashSet<uint>> _renderAdapterIdsByModelId = new();
    private readonly Dictionary<uint, IndexedModelIds> _indexedModelIdsByAdapterId = new();
    private readonly List<uint> _scratchModelIds = new(4);

    public void Update(uint adapterId, IAssetRenderAdapter adapter, AssetRenderer renderer)
    {
        _scratchModelIds.Clear();
        if (adapter is IModelDependentRenderAdapter modelDependent)
            modelDependent.CollectReferencedModelIds(renderer, _scratchModelIds);

        DeduplicateModelIds(_scratchModelIds);

        bool hadExisting = _indexedModelIdsByAdapterId.TryGetValue(adapterId, out var existing);
        if (_scratchModelIds.Count == 0)
        {
            if (hadExisting)
            {
                RemoveAdapterFromModelBuckets(adapterId, in existing);
                _indexedModelIdsByAdapterId.Remove(adapterId);
            }
            return;
        }

        if (hadExisting && existing.Matches(_scratchModelIds))
            return;

        if (hadExisting)
            RemoveAdapterFromModelBuckets(adapterId, in existing);

        for (int i = 0; i < _scratchModelIds.Count; i++)
        {
            uint modelId = _scratchModelIds[i];
            if (!_renderAdapterIdsByModelId.TryGetValue(modelId, out var adapterIds))
            {
                adapterIds = new HashSet<uint>();
                _renderAdapterIdsByModelId[modelId] = adapterIds;
            }
            adapterIds.Add(adapterId);
        }

        _indexedModelIdsByAdapterId[adapterId] = IndexedModelIds.FromList(_scratchModelIds);
    }

    public void Remove(uint adapterId)
    {
        if (_indexedModelIdsByAdapterId.Remove(adapterId, out var existing))
            RemoveAdapterFromModelBuckets(adapterId, in existing);
    }

    public bool TryGetAdapterIds(uint modelId, out IReadOnlyCollection<uint> adapterIds)
    {
        if (_renderAdapterIdsByModelId.TryGetValue(modelId, out var ids))
        {
            adapterIds = ids;
            return true;
        }

        adapterIds = null;
        return false;
    }

    public int RentDependentAdapters(
        uint modelId,
        uint aliasId,
        IReadOnlyDictionary<uint, IAssetRenderAdapter> renderAdapters,
        out IAssetRenderAdapter[] rentedAdapters)
    {
        _renderAdapterIdsByModelId.TryGetValue(modelId, out var primaryIds);
        HashSet<uint> aliasIds = null;
        if (aliasId != 0 && aliasId != modelId)
            _renderAdapterIdsByModelId.TryGetValue(aliasId, out aliasIds);

        int capacity = (primaryIds?.Count ?? 0) + (aliasIds?.Count ?? 0);
        if (capacity == 0)
        {
            rentedAdapters = null;
            return 0;
        }

        rentedAdapters = ArrayPool<IAssetRenderAdapter>.Shared.Rent(capacity);
        int matchedCount = 0;
        if (primaryIds != null)
        {
            foreach (uint adapterId in primaryIds)
            {
                if (renderAdapters.TryGetValue(adapterId, out var userAdapter))
                    rentedAdapters[matchedCount++] = userAdapter;
            }
        }

        if (aliasIds != null)
        {
            foreach (uint adapterId in aliasIds)
            {
                if (primaryIds != null && primaryIds.Contains(adapterId))
                    continue;

                if (renderAdapters.TryGetValue(adapterId, out var userAdapter))
                    rentedAdapters[matchedCount++] = userAdapter;
            }
        }

        if (matchedCount == 0)
        {
            ArrayPool<IAssetRenderAdapter>.Shared.Return(rentedAdapters);
            rentedAdapters = null;
        }

        return matchedCount;
    }

    private void RemoveAdapterFromModelBuckets(uint adapterId, in IndexedModelIds modelIds)
    {
        for (int i = 0; i < modelIds.Count; i++)
        {
            uint modelId = modelIds.GetAt(i);
            if (!_renderAdapterIdsByModelId.TryGetValue(modelId, out var adapterIds))
                continue;

            adapterIds.Remove(adapterId);
            if (adapterIds.Count == 0)
                _renderAdapterIdsByModelId.Remove(modelId);
        }
    }

    private static void DeduplicateModelIds(List<uint> modelIds)
    {
        int count = modelIds.Count;
        if (count <= 1)
            return;

        if (count == 2)
        {
            if (modelIds[0] == modelIds[1])
                modelIds.RemoveAt(1);
            return;
        }

        int write = 0;
        for (int read = 0; read < count; read++)
        {
            uint id = modelIds[read];
            bool duplicate = false;
            for (int j = 0; j < write; j++)
            {
                if (modelIds[j] == id)
                {
                    duplicate = true;
                    break;
                }
            }

            if (!duplicate)
                modelIds[write++] = id;
        }

        if (write < count)
            modelIds.RemoveRange(write, count - write);
    }

    private readonly struct IndexedModelIds
    {
        public readonly int Count;
        private readonly uint first;
        private readonly uint second;
        private readonly uint[] extra;

        private IndexedModelIds(int count, uint first, uint second, uint[] extra)
        {
            Count = count;
            this.first = first;
            this.second = second;
            this.extra = extra;
        }

        public static IndexedModelIds FromList(List<uint> modelIds)
        {
            int count = modelIds.Count;
            if (count == 1)
                return new IndexedModelIds(1, modelIds[0], 0, null);
            if (count == 2)
                return new IndexedModelIds(2, modelIds[0], modelIds[1], null);

            var extra = new uint[count - 2];
            for (int i = 2; i < count; i++)
                extra[i - 2] = modelIds[i];

            return new IndexedModelIds(count, modelIds[0], modelIds[1], extra);
        }

        public uint GetAt(int index) =>
            index == 0 ? first : index == 1 ? second : extra[index - 2];

        public bool Matches(List<uint> modelIds)
        {
            if (Count != modelIds.Count)
                return false;

            if (Count == 1)
                return first == modelIds[0];

            if (Count == 2)
            {
                uint a = modelIds[0];
                uint b = modelIds[1];
                return (first == a && second == b) || (first == b && second == a);
            }

            for (int i = 0; i < Count; i++)
            {
                uint expected = GetAt(i);
                bool found = false;
                for (int j = 0; j < Count; j++)
                {
                    if (modelIds[j] == expected)
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                    return false;
            }

            return true;
        }
    }
}
