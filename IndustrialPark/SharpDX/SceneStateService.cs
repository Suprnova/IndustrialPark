using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public readonly record struct SceneFogState(
    uint AssetID,
    Vector4 FogColor,
    Vector4 BackgroundColor,
    float StartDistance,
    float EndDistance)
{
    public static SceneFogState FromLegacy(AssetFOG fog)
    {
        ArgumentNullException.ThrowIfNull(fog);
        return new SceneFogState(
            fog.assetID,
            fog.FogColor?.ToVector4() ?? Vector4.Zero,
            fog.BackgroundColor?.ToVector4() ?? Vector4.Zero,
            fog.StartDistance,
            fog.EndDistance);
    }
}

public readonly record struct SceneLightEntry(
    int Type,
    float ColorRed,
    float ColorGreen,
    float ColorBlue,
    float ColorAlpha,
    Vector3 Direction);

public sealed record SceneLightKitState(uint AssetID, SceneLightEntry[] Lights)
{
    public static SceneLightKitState FromLegacy(AssetLKIT lkit)
    {
        ArgumentNullException.ThrowIfNull(lkit);
        LightKitLight[] normalized = AssetRenderer.NormalizeLightKitLights(lkit.Lights);
        SceneLightEntry[] entries = new SceneLightEntry[normalized.Length];
        for (int i = 0; i < normalized.Length; i++)
        {
            LightKitLight light = normalized[i];
            entries[i] = new SceneLightEntry(
                light.Type,
                light.ColorRed,
                light.ColorGreen,
                light.ColorBlue,
                light.ColorAlpha,
                light.DirectionVector);
        }

        return new SceneLightKitState(lkit.assetID, entries);
    }
}

public readonly record struct PickupTableEntry(uint PickupHash, uint ModelAssetId);

public readonly record struct PickupTypeRenderEntry(
    uint PickupHash,
    uint ModelAssetId,
    uint PulseModelAssetId,
    float ColorRed,
    float ColorGreen,
    float ColorBlue);

public readonly record struct LodTableEntry(uint BaseModelAssetId, float MaxDistance);

public readonly record struct PiptStateDiff(
    IReadOnlyDictionary<uint, List<PipeInfo>> ApplyModelEntries,
    IReadOnlyCollection<uint> ResetModelIds)
{
    public static PiptStateDiff Empty { get; } = new(
        new Dictionary<uint, List<PipeInfo>>(),
        Array.Empty<uint>());
}

public sealed class SceneStateService : IPickupTableLookup
{
    public static SceneStateService Default { get; } = new();

    private readonly LightKitSceneStore lightKits = new();
    private readonly FogSceneStore fogs = new();
    private readonly PickupTableSceneStore pickupTables = new();
    private readonly PickupTypesSceneStore pickupTypes = new();
    private readonly LodTableSceneStore lodTables = new();
    private readonly PiptDiffSceneStore piptDiffs = new();
    private readonly object ringModelLock = new();
    private readonly List<(object Source, uint ModelAssetId)> ringModelSources = new();
    private uint? directRingModelAssetId;

    public AssetLKIT SceneLightKit
    {
        get => lightKits.SceneLightKit;
        set => lightKits.SceneLightKit = value;
    }

    public SceneLightKitState ActiveLightKitState
    {
        get => lightKits.ActiveLightKitState;
        set => lightKits.ActiveLightKitState = value;
    }

    public AssetFOG ActiveFog
    {
        get => fogs.ActiveFog;
        set => fogs.ActiveFog = value;
    }

    public SceneFogState? ActiveFogState
    {
        get => fogs.ActiveFogState;
        set => fogs.ActiveFogState = value;
    }

    internal (AssetFOG ActiveFog, SceneFogState? ActiveFogState) GetActiveFogSnapshot() =>
        fogs.GetActiveFogSnapshot();

    public bool RenderBasedOnLodt { get; set; }
    public bool RenderBasedOnPipt { get; set; } = true;
    public bool DrawMovePointsAsPoints { get; set; }

    public uint RingModelAssetId
    {
        get
        {
            lock (ringModelLock)
            {
                if (directRingModelAssetId.HasValue)
                    return directRingModelAssetId.Value;

                return ringModelSources.Count > 0 ? ringModelSources[^1].ModelAssetId : 0u;
            }
        }
        set
        {
            lock (ringModelLock)
            {
                directRingModelAssetId = value;
            }
        }
    }

    internal bool HasRingModelState
    {
        get
        {
            lock (ringModelLock)
            {
                return directRingModelAssetId.HasValue || ringModelSources.Count > 0;
            }
        }
    }

    public void RegisterRingModel(object source, uint modelAssetId)
    {
        if (source == null)
        {
            RingModelAssetId = modelAssetId;
            return;
        }

        lock (ringModelLock)
        {
            directRingModelAssetId = null;
            for (int i = 0; i < ringModelSources.Count; i++)
            {
                if (ReferenceEquals(ringModelSources[i].Source, source))
                {
                    ringModelSources[i] = (source, modelAssetId);
                    return;
                }
            }

            ringModelSources.Add((source, modelAssetId));
        }
    }

    public void UnregisterRingModel(object source)
    {
        if (source == null)
            return;

        lock (ringModelLock)
        {
            for (int i = ringModelSources.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(ringModelSources[i].Source, source))
                    ringModelSources.RemoveAt(i);
            }
        }
    }

    public void ClearRingModel()
    {
        lock (ringModelLock)
        {
            ringModelSources.Clear();
            directRingModelAssetId = null;
        }
    }

    /// <summary>
    /// Mutable backing dictionary for pickup table entries.
    /// Direct writes bypass <see cref="PickupTableVersion"/>; prefer <see cref="SetPickEntry"/> or <see cref="ClearPickEntries"/>.
    /// </summary>
    internal Dictionary<uint, uint> PickEntriesBacking => pickupTables.PickEntriesBacking;

    public int PickupTableVersion => pickupTables.PickupTableVersion;

    public void AddLightKit(AssetLKIT lkit) => lightKits.AddLightKit(lkit);

    public void AddLightKit(SceneLightKitState state) => lightKits.AddLightKit(state);

    public void RemoveLightKit(AssetLKIT lkit) => lightKits.RemoveLightKit(lkit);

    public void RemoveLightKit(uint assetId) => lightKits.RemoveLightKit(assetId);

    public void SetEnvironmentLightKit(object source, uint lightKitAssetId) => lightKits.SetEnvironmentLightKit(source, lightKitAssetId);

    public void SetEnvironmentLightKit(object source, AssetLKIT lkit) => lightKits.SetEnvironmentLightKit(source, lkit);

    public void SetEnvironmentLightKit(object source, SceneLightKitState state) => lightKits.SetEnvironmentLightKit(source, state);

    public void RemoveEnvironmentLightKit(object source) => lightKits.RemoveEnvironmentLightKit(source);

    internal IReadOnlyList<LightKitLight> GetNormalizedLights(AssetLKIT lkit) => lightKits.GetNormalizedLights(lkit);

    public void ClearActiveLightKit() => lightKits.ClearActiveLightKit();

    public void AddFog(AssetFOG fog) => fogs.AddFog(fog);

    public void AddFog(SceneFogState fog) => fogs.AddFog(fog);

    public void RemoveFog(AssetFOG fog) => fogs.RemoveFog(fog);

    public void RemoveFog(uint assetId) => fogs.RemoveFog(assetId);

    public void RegisterPickEntries(IEnumerable<PickupTableEntry> entries, bool clearExisting = true) =>
        pickupTables.RegisterPickEntries(entries, clearExisting);

    public void RegisterPickEntries(object source, IEnumerable<PickupTableEntry> entries) =>
        pickupTables.RegisterPickEntries(source, entries);

    public void UnregisterPickEntries(IEnumerable<PickupTableEntry> entries) =>
        pickupTables.UnregisterPickEntries(entries);

    public void UnregisterPickEntries(object source) =>
        pickupTables.UnregisterPickEntries(source);

    public void SetPickEntry(uint pickupHash, uint modelId) =>
        pickupTables.SetPickEntry(pickupHash, modelId);

    public void ClearPickEntries() => pickupTables.ClearPickEntries();

    public bool TryGetPickupModel(uint pickupHash, out uint modelId) =>
        pickupTables.TryGetPickupModel(pickupHash, out modelId);

    public bool ContainsPickupEntry(uint pickupHash) =>
        pickupTables.ContainsPickupEntry(pickupHash);

    public void RegisterPickupTypeEntries(IEnumerable<PickupTypeRenderEntry> entries, bool clearExisting = true) =>
        pickupTypes.RegisterPickupTypeEntries(entries, clearExisting);

    public void RegisterPickupTypeEntries(object source, IEnumerable<PickupTypeRenderEntry> entries) =>
        pickupTypes.RegisterPickupTypeEntries(source, entries);

    public void UnregisterPickupTypeEntries(IEnumerable<PickupTypeRenderEntry> entries) =>
        pickupTypes.UnregisterPickupTypeEntries(entries);

    public void UnregisterPickupTypeEntries(object source) =>
        pickupTypes.UnregisterPickupTypeEntries(source);

    public void SetPickupTypeEntry(PickupTypeRenderEntry entry) =>
        pickupTypes.SetPickupTypeEntry(entry);

    public void ClearPickupTypeEntries() => pickupTypes.ClearPickupTypeEntries();

    public bool TryGetPickupType(uint pickupHash, out PickupTypeRenderEntry entry) =>
        pickupTypes.TryGetPickupType(pickupHash, out entry);

    public bool ContainsPickupTypeEntry(uint pickupHash) =>
        pickupTypes.ContainsPickupTypeEntry(pickupHash);

    public void RegisterLodEntries(IEnumerable<EntryLODT> entries) =>
        lodTables.RegisterLodEntries(entries);

    public void RegisterLodEntries(IEnumerable<LodTableEntry> entries) =>
        lodTables.RegisterLodEntries(entries);

    public void RegisterLodEntries(object source, IEnumerable<EntryLODT> entries) =>
        lodTables.RegisterLodEntries(source, entries);

    public void RegisterLodEntries(object source, IEnumerable<LodTableEntry> entries) =>
        lodTables.RegisterLodEntries(source, entries);

    public void UnregisterLodEntries(IEnumerable<EntryLODT> entries) =>
        lodTables.UnregisterLodEntries(entries);

    public void UnregisterLodEntries(IEnumerable<LodTableEntry> entries) =>
        lodTables.UnregisterLodEntries(entries);

    public void UnregisterLodEntries(object source) =>
        lodTables.UnregisterLodEntries(source);

    public void SetLodMaxDistance(uint modelId, float maxDistance) =>
        lodTables.SetLodMaxDistance(modelId, maxDistance);

    public void ClearLodEntries() => lodTables.ClearLodEntries();

    public float GetMaxDistance(uint modelId, float defaultDistance = SharpRenderer.DefaultLODTDistance) =>
        lodTables.GetMaxDistance(modelId, defaultDistance);

    public PiptStateDiff RegisterPiptEntries(object source, IReadOnlyDictionary<uint, List<PipeInfo>> entries) =>
        piptDiffs.RegisterPiptEntries(source, entries);

    public PiptStateDiff UnregisterPiptEntries(object source) =>
        piptDiffs.UnregisterPiptEntries(source);

    public bool TryGetEffectivePiptEntries(uint modelId, out IReadOnlyList<PipeInfo> entries) =>
        piptDiffs.TryGetEffectivePiptEntries(modelId, out entries);
}
