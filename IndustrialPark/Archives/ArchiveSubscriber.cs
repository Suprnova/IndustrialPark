using IndustrialPark.Assets;
using IndustrialPark.Undo;
using System;

namespace IndustrialPark.Archives;

public class ArchiveSubscriber
{
    private readonly Archive archive;
    private readonly ArchiveSession session;
    private readonly AssetRepository assetRepository;
    private readonly LayerRepository layerRepository;
    private readonly IArchiveHost host;

    public ArchiveSubscriber(
        Archive archive,
        ArchiveSession session,
        AssetRepository assetRepository,
        LayerRepository layerRepository,
        IArchiveHost host = null)
    {
        this.archive = archive;
        this.session = session;
        this.assetRepository = assetRepository;
        this.layerRepository = layerRepository;
        this.host = host ?? HeadlessArchiveHost.Instance;
    }

    public void SubscribeToArchiveHeaderSet(Action<Platform, GameVersion, DateTime, string> action) => session.ArchiveHeaderSet += action;
    public void SubscribeToModDateSet(Action<int> action) => session.ModDateSet += action;
    public void SubscribeToAssetAdded(Action<Asset> action) => assetRepository.AssetAdded += action;
    public void UnsubscribeFromAssetAdded(Action<Asset> action) => assetRepository.AssetAdded -= action;
    public void SubscribeToAssetRemoved(AssetRepository.AssetRemovedHandler action) => assetRepository.AssetRemoved += action;
    public void UnsubscribeFromAssetRemoved(AssetRepository.AssetRemovedHandler action) => assetRepository.AssetRemoved -= action;
    public void SubscribeToHostAdded(Action<AssetHost> action) => assetRepository.HostAdded += action;
    public void UnsubscribeFromHostAdded(Action<AssetHost> action) => assetRepository.HostAdded -= action;
    public void SubscribeToHostRemoved(AssetRepository.HostRemovedHandler action) => assetRepository.HostRemoved += action;
    public void UnsubscribeFromHostRemoved(AssetRepository.HostRemovedHandler action) => assetRepository.HostRemoved -= action;
    public void SubscribeToAutoLayersChanged(Action<bool> action) => layerRepository.AutoLayersChanged += action;
    public void SubscribeToLayerAdded(Action<int> action) => layerRepository.LayerAdded += action;
    public void SubscribeToLayerRemoved(Action<int> action) => layerRepository.LayerRemoved += action;
    public void SubscribeToLayerSwapped(Action<int, int> action) => layerRepository.LayerSwapped += action;
    public void SubscribeToLayerTypeChanged(Action<int, LayerType> action) => layerRepository.LayerTypeChanged += action;
    public void SubscribeToLayerRenamed(Action<int, string> action) => layerRepository.LayerRenamed += action;
    public void SubscribeToLayerIndicesSet(Action<int[]> action) => layerRepository.LayerIndicesSet += action;
    public void SubscribeToLayerAssetAdded(Action<int, uint> action) => layerRepository.LayerAssetAdded += action;
    public void SubscribeToLayerAssetRemoved(Action<int, uint> action) => layerRepository.LayerAssetRemoved += action;

    public void RegisterPreAssetsSubscriptions()
    {
        SubscribeToAssetAdded((asset) =>
        {
            switch (asset)
            {
                case AssetRWTX rwtx:
                    TextureConverter.EnableTextureForDisplay(rwtx, host.Display, host.Prompts);
                    break;
                case AssetSFX sfx:
                    sfx.GetAttach = attachID => archive.TryGetAsset(attachID, out Asset asset) ? asset : null;
                    break;
                case AssetSDFX sdfx:
                    sdfx.GetSGRP = sgrp => archive.TryGetAsset(sgrp, out AssetSGRP SGRP) ? SGRP : null;
                    break;
                case DynaGObjectTeleport teleport:
                    teleport.GetMRKR = mrkr => archive.TryGetAsset(mrkr, out AssetMRKR MRKR) ? MRKR : null;
                    break;
                case AssetPICK pick:
                    pick.RegisterGlobalEntries();
                    break;
                case AssetTPIK tpik:
                    tpik.RegisterGlobalEntries();
                    break;
                case AssetLODT lodt:
                    lodt.RegisterGlobalEntries();
                    break;
            }
        });

        SubscribeToAssetRemoved((asset, _) =>
        {
            if (asset is IDisposableAsset ida)
                ida.Dispose();
        });

        host.Display.RegisterArchiveSubscriptions(archive);
        host.Workspace.RegisterArchiveSubscriptions(archive);
    }

    public void SetupUndoBuffer(object owner, IUndoTransactionHost undoHost)
    {
        ArgumentNullException.ThrowIfNull(undoHost);

        // TODO: SubscribeToArchiveHeaderSet
        // TODO: SubscribeToModDateSet

        SubscribeToHostAdded((host) => undoHost.AddActionToTransaction(owner, new AssetAddedAction(session, assetRepository, host)));
        SubscribeToHostRemoved((host, isDisposing) => {
            if (!isDisposing)
                undoHost.AddActionToTransaction(owner, new AssetAddedAction(session, assetRepository, host, true));
        });

        SubscribeToAutoLayersChanged((value) => undoHost.AddActionToTransaction(owner, new AutoLayersChangedAction(layerRepository, value)));
        SubscribeToLayerTypeChanged((index, type) => undoHost.AddActionToTransaction(owner, new LayerTypeChangedAction(layerRepository, index, type)));
        SubscribeToLayerAdded((index) => undoHost.AddActionToTransaction(owner, new LayerAddedAction(layerRepository, index)));
        SubscribeToLayerRemoved((index) => undoHost.AddActionToTransaction(owner, new LayerAddedAction(layerRepository, index, true)));
        SubscribeToLayerSwapped((index1, index2) => undoHost.AddActionToTransaction(owner, new LayerSwappedAction(layerRepository, index1, index2)));
        SubscribeToLayerRenamed((index, name) => undoHost.AddActionToTransaction(owner, new LayerRenamedAction(layerRepository, index, name)));
        SubscribeToLayerIndicesSet((indices) => undoHost.AddActionToTransaction(owner, new AllLayersMovedAction(layerRepository, indices)));
        SubscribeToLayerAssetAdded((index, assetID) => undoHost.AddActionToTransaction(owner, new LayerAssetAddedAction(layerRepository, index, assetID)));
        SubscribeToLayerAssetRemoved((index, assetID) => undoHost.AddActionToTransaction(owner, new LayerAssetAddedAction(layerRepository, index, assetID, true)));
    }
}