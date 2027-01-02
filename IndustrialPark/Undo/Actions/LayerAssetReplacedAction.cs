using IndustrialPark.Archives;

namespace IndustrialPark.Undo.Actions;

public class LayerAssetReplacedAction : IReversibleAction
{
    private readonly LayerRepository layerRepository;
    private readonly int index;
    private readonly uint oldAssetID;
    private readonly uint newAssetID;

    public LayerAssetReplacedAction(LayerRepository layerRepository, int index, uint oldAssetID, uint newAssetID)
    {
        this.layerRepository = layerRepository;
        this.index = index;
        this.oldAssetID = oldAssetID;
        this.newAssetID = newAssetID;
    }

    public void Undo() => layerRepository.ReplaceAsset(index, newAssetID, oldAssetID);

    public void Redo() => layerRepository.ReplaceAsset(index, oldAssetID, newAssetID);

    public override string ToString() => $"Asset [{oldAssetID:X8}] replaced by [{newAssetID:X8}] in layer at index {index}";
}
