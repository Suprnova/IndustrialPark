namespace IndustrialPark.Rendering;

public interface IPickupTableLookup
{
    int PickupTableVersion { get; }
    bool TryGetPickupModel(uint pickupHash, out uint modelId);
}
