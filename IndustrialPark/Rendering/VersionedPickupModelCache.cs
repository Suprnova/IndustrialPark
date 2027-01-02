namespace IndustrialPark.Rendering;

/// <summary>
/// Reusable versioned cache for resolving pickup model IDs from an <see cref="IPickupTableLookup"/>
/// without repeating table lookups across render-loop calls within a frame.
/// </summary>
public struct VersionedPickupModelCache
{
    private IPickupTableLookup cachedSource;
    private int cachedVersion;
    private uint cachedPickupHash;
    private bool cachedFound;
    private uint cachedModelId;

    public bool TryResolve(IPickupTableLookup source, uint pickupHash, out uint modelId)
    {
        if (source == null)
        {
            modelId = 0;
            return false;
        }

        int version = source.PickupTableVersion;
        if (ReferenceEquals(cachedSource, source) &&
            cachedVersion == version &&
            cachedPickupHash == pickupHash)
        {
            modelId = cachedModelId;
            return cachedFound;
        }

        cachedFound = source.TryGetPickupModel(pickupHash, out uint resolvedModelId);
        cachedModelId = cachedFound ? resolvedModelId : 0;
        cachedSource = source;
        cachedVersion = version;
        cachedPickupHash = pickupHash;
        modelId = cachedModelId;
        return cachedFound;
    }

    public uint ResolveModelId(IPickupTableLookup source, uint pickupHash) =>
        TryResolve(source, pickupHash, out uint modelId) ? modelId : 0;
}
