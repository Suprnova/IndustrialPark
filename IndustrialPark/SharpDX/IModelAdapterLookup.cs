namespace IndustrialPark;

public interface IModelAdapterLookup
{
    int ModelAdaptersVersion { get; }
    IModelResourceAdapter GetModelAdapter(uint assetID);
}
