namespace IndustrialPark.Rendering;

/// <summary>
/// Reusable versioned cache for resolving an <see cref="IModelResourceAdapter"/> from an
/// <see cref="IModelAdapterLookup"/> without repeating dictionary lookups on steady-state frames.
/// </summary>
public struct VersionedModelAdapterCache
{
    private IModelAdapterLookup cachedSource;
    private int cachedVersion;
    private uint cachedModelId;
    private IModelResourceAdapter cachedAdapter;

    public IModelResourceAdapter Resolve(IModelAdapterLookup source, uint modelId)
    {
        if (source == null || modelId == 0)
            return null;

        int version = source.ModelAdaptersVersion;
        if (ReferenceEquals(cachedSource, source) &&
            cachedVersion == version &&
            cachedModelId == modelId)
        {
            return cachedAdapter;
        }

        cachedAdapter = source.GetModelAdapter(modelId);
        cachedSource = source;
        cachedVersion = version;
        cachedModelId = modelId;
        return cachedAdapter;
    }
}
