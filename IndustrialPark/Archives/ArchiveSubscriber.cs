using EvilHop.Assets;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialPark.Archives;

public class ArchiveSubscriber
{
    private readonly Archive archive;
    private readonly ArchiveSession session;
    private readonly AssetRepository assetRepository;
    private readonly LayerRepository layerRepository;
    private readonly IArchiveHost host;
    private readonly Dictionary<uint, Action<bool>> globalTablePropertyHandlers = new();
    private readonly Dictionary<uint, uint[]> registeredPickupTypeHashes = new();
    private bool preAssetsSubscriptionsRegistered;
    private HashSet<uint> suppressedRwtxAssetIdsDuringReplay;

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
    public void SubscribeToLayerAssetReplaced(Action<int, uint, uint> action) => layerRepository.LayerAssetReplaced += action;

    public bool AttachSubscriptionsAndDisplay(PreDecodedTextureBatch preDecodedTextures = null)
    {
        if (preAssetsSubscriptionsRegistered)
        {
            preDecodedTextures?.ReleaseBuffers();
            return false;
        }

        RegisterPreAssetsSubscriptions();

        HashSet<uint> suppressedIds = null;
        if (preDecodedTextures != null)
        {
            suppressedIds = [];
            foreach (var texture in preDecodedTextures.Textures)
                suppressedIds.Add(texture.AssetID);
            foreach (var error in preDecodedTextures.Errors)
                suppressedIds.Add(error.AssetID);
        }

        host.Display.BeginTextureUpdates();
        try
        {
            TextureConverter.UploadPreDecodedTexturesCore(preDecodedTextures, host.Display);
            suppressedRwtxAssetIdsDuringReplay = suppressedIds;
            assetRepository.ReplayExisting();
        }
        finally
        {
            suppressedRwtxAssetIdsDuringReplay = null;
            preDecodedTextures?.ReleaseBuffers();
            host.Display.EndTextureUpdates();
        }

        return true;
    }

    public void RegisterPreAssetsSubscriptions()
    {
        if (preAssetsSubscriptionsRegistered)
            return;

        preAssetsSubscriptionsRegistered = true;

        SubscribeToAssetAdded((asset) =>
        {
            switch (asset)
            {
                case AssetRWTX rwtx:
                    if (suppressedRwtxAssetIdsDuringReplay?.Contains(rwtx.assetID) == true)
                        break;
                    TextureConverter.EnableTextureForDisplay(rwtx, host.Display, host.Prompts);
                    break;
                case AssetSFX sfx:
                    sfx.GetAttach = attachID => archive.TryGetHost(attachID, out AssetHost target)
                        ? EvilHopHostLookups.ResolveLegacyAttachAsset(target)
                        : null;
                    break;
                case AssetSDFX sdfx:
                    sdfx.GetSGRP = sgrp => archive.TryGetHost(sgrp, out AssetHost target)
                        ? EvilHopHostLookups.ResolveLegacySoundGroup(target)
                        : null;
                    break;
                case DynaGObjectTeleport teleport:
                    teleport.GetMRKR = mrkr => archive.TryGetHost(mrkr, out AssetHost target)
                        ? EvilHopHostLookups.ResolveLegacyMarker(target)
                        : null;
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

        SubscribeToHostAdded(addedHost =>
        {
            if (addedHost == null || !addedHost.IsEvilHopBacked)
                return;

            switch (addedHost.EvilHopAsset)
            {
                case SoundFXAsset:
                    EvilHopHostLookups.SetAttachPositionLookup(addedHost, attachId =>
                        archive.TryGetHost(attachId, out AssetHost target) && EvilHopHostLookups.TryExtractWorldPosition(target, out Vector3 pos)
                            ? pos
                            : null);
                    break;
                case SoundEffectAsset:
                    EvilHopHostLookups.SetSoundGroupRadiiLookup(addedHost, sgrpId =>
                        archive.TryGetHost(sgrpId, out AssetHost target) && EvilHopHostLookups.TryExtractSoundGroupRadii(target, out float inner, out float outer)
                            ? (inner, outer)
                            : null);
                    break;
                case TeleportDynamicAsset:
                    EvilHopHostLookups.SetMarkerPositionLookup(addedHost, markerId =>
                        archive.TryGetHost(markerId, out AssetHost target) && EvilHopHostLookups.TryExtractMarkerPosition(target, out Vector3 pos)
                            ? pos
                            : null);
                    EvilHopHostLookups.SetMarkerPositionWriter(addedHost, (markerId, pos) =>
                        archive.TryGetHost(markerId, out AssetHost target) && EvilHopHostLookups.TryWriteMarkerPosition(target, pos));
                    EvilHopHostLookups.SetMarkerHostLookup(addedHost, markerId =>
                        archive.TryGetHost(markerId, out AssetHost target) && EvilHopHostLookups.TryExtractMarkerPosition(target, out _)
                            ? target
                            : null);
                    break;
                case PickupTableAsset pick:
                    RegisterEvilHopPickGlobalEntries(addedHost, pick);
                    break;
                case PickupTypesAsset tpik:
                    RegisterEvilHopTpikGlobalEntries(addedHost, tpik);
                    break;
                case LODTableAsset lodt:
                    RegisterEvilHopLodtGlobalEntries(addedHost, lodt);
                    break;
                case RingControlDynamicAsset ringControl:
                    RegisterEvilHopRingModelGlobalEntry(addedHost, ringControl);
                    break;
            }
        });

        SubscribeToHostRemoved((removedHost, _) =>
        {
            if (removedHost == null || !removedHost.IsEvilHopBacked)
                return;

            EvilHopHostLookups.Clear(removedHost);

            if (globalTablePropertyHandlers.Remove(removedHost.AssetID, out Action<bool> propertyHandler))
                removedHost.AssetPropertyChanged -= propertyHandler;

            switch (removedHost.EvilHopAsset)
            {
                case PickupTableAsset:
                    SceneStateService.Default.UnregisterPickEntries(removedHost);
                    break;
                case PickupTypesAsset tpik:
                    UnregisterEvilHopTpikGlobalEntries(removedHost.AssetID, tpik);
                    break;
                case LODTableAsset:
                    SceneStateService.Default.UnregisterLodEntries(removedHost);
                    break;
                case RingControlDynamicAsset:
                    SceneStateService.Default.UnregisterRingModel(removedHost);
                    break;
            }
        });

        host.Display.RegisterArchiveSubscriptions(archive);
        host.Workspace.RegisterArchiveSubscriptions(archive);
    }

    private void RegisterEvilHopPickGlobalEntries(AssetHost addedHost, PickupTableAsset pick)
    {
        if (globalTablePropertyHandlers.Remove(addedHost.AssetID, out Action<bool> previousHandler))
            addedHost.AssetPropertyChanged -= previousHandler;

        SceneStateService.Default.RegisterPickEntries(addedHost, ToPickupTableEntries(pick));
        Action<bool> handler = _ => SceneStateService.Default.RegisterPickEntries(addedHost, ToPickupTableEntries(pick));
        globalTablePropertyHandlers[addedHost.AssetID] = handler;
        addedHost.AssetPropertyChanged += handler;
    }

    private void RegisterEvilHopTpikGlobalEntries(AssetHost addedHost, PickupTypesAsset tpik)
    {
        if (globalTablePropertyHandlers.Remove(addedHost.AssetID, out Action<bool> previousHandler))
            addedHost.AssetPropertyChanged -= previousHandler;

        ApplyEvilHopTpikEntries(addedHost.AssetID, tpik);
        Action<bool> handler = _ => ApplyEvilHopTpikEntries(addedHost.AssetID, tpik);
        globalTablePropertyHandlers[addedHost.AssetID] = handler;
        addedHost.AssetPropertyChanged += handler;
    }

    private void ApplyEvilHopTpikEntries(uint hostAssetId, PickupTypesAsset tpik)
    {
        if (registeredPickupTypeHashes.TryGetValue(hostAssetId, out uint[] previousHashes))
        {
            foreach (uint previousHash in previousHashes)
                AssetTPIK.tpikEntries.Remove(previousHash);
        }

        if (tpik?.Entries == null || tpik.Entries.Count == 0)
        {
            registeredPickupTypeHashes[hostAssetId] = Array.Empty<uint>();
            return;
        }

        uint[] hashes = new uint[tpik.Entries.Count];
        for (int i = 0; i < tpik.Entries.Count; i++)
        {
            PickupTypesAsset.Entry entry = tpik.Entries[i];
            uint hash = entry.TypeHash.Value;
            hashes[i] = hash;
            AssetTPIK.tpikEntries[hash] = new EntryTPIK
            {
                PickupHash = hash,
                Model = entry.ModelId.Value,
                PulseModel = entry.PulseModelId.Value,
                PulseTime = entry.PulseTime,
                PulseAddScale = entry.PulseAddScale,
                PulseMoveDown = entry.PulseMoveDown,
                ColorRed = entry.ColorMultiplier.R,
                ColorGreen = entry.ColorMultiplier.G,
                ColorBlue = entry.ColorMultiplier.B,
                Color = (uint)entry.Color,
                FlyingSoundGroup = entry.FlyingSoundGroupId.Value,
                PickupSoundGroup = entry.UsedSoundGroupId.Value,
                DeniedSoundGroup = entry.CantUseSoundGroupId.Value,
                HealthValue = entry.HealthGain,
                PowerValue = entry.PowerGain,
                SaveFlag = entry.SaveFlag,
                BInitialized = (byte)entry.Initialized
            };
        }

        registeredPickupTypeHashes[hostAssetId] = hashes;
    }

    private void UnregisterEvilHopTpikGlobalEntries(uint hostAssetId, PickupTypesAsset tpik)
    {
        if (registeredPickupTypeHashes.Remove(hostAssetId, out uint[] hashes))
        {
            foreach (uint hash in hashes)
                AssetTPIK.tpikEntries.Remove(hash);
            return;
        }

        if (tpik?.Entries == null)
            return;

        foreach (PickupTypesAsset.Entry entry in tpik.Entries)
            AssetTPIK.tpikEntries.Remove(entry.TypeHash.Value);
    }

    private void RegisterEvilHopLodtGlobalEntries(AssetHost addedHost, LODTableAsset lodt)
    {
        if (globalTablePropertyHandlers.Remove(addedHost.AssetID, out Action<bool> previousHandler))
            addedHost.AssetPropertyChanged -= previousHandler;

        SceneStateService.Default.RegisterLodEntries(addedHost, ToLodTableEntries(lodt));
        Action<bool> handler = _ => SceneStateService.Default.RegisterLodEntries(addedHost, ToLodTableEntries(lodt));
        globalTablePropertyHandlers[addedHost.AssetID] = handler;
        addedHost.AssetPropertyChanged += handler;
    }

    private void RegisterEvilHopRingModelGlobalEntry(AssetHost addedHost, RingControlDynamicAsset ringControl)
    {
        if (globalTablePropertyHandlers.Remove(addedHost.AssetID, out Action<bool> previousHandler))
            addedHost.AssetPropertyChanged -= previousHandler;

        SceneStateService.Default.RegisterRingModel(addedHost, ringControl.Physical.ModelForRings.Value);
        Action<bool> handler = _ => SceneStateService.Default.RegisterRingModel(addedHost, ringControl.Physical.ModelForRings.Value);
        globalTablePropertyHandlers[addedHost.AssetID] = handler;
        addedHost.AssetPropertyChanged += handler;
    }

    internal static IEnumerable<PickupTableEntry> ToPickupTableEntries(PickupTableAsset pick) =>
        pick?.Entries == null
            ? Array.Empty<PickupTableEntry>()
            : pick.Entries.Select(e => new PickupTableEntry(e.PickupHash, e.ModelId.Value));

    internal static IEnumerable<LodTableEntry> ToLodTableEntries(LODTableAsset lodt) =>
        lodt?.Entries == null
            ? Array.Empty<LodTableEntry>()
            : lodt.Entries.Select(e => new LodTableEntry(e.BaseModelId.Value, e.NoRenderDistance));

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
        SubscribeToLayerAssetReplaced((index, oldAssetID, newAssetID) => undoHost.AddActionToTransaction(owner, new LayerAssetReplacedAction(layerRepository, index, oldAssetID, newAssetID)));
    }
}