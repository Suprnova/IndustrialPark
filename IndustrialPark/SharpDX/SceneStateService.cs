using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;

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

public readonly record struct LodTableEntry(uint BaseModelAssetId, float MaxDistance);

public readonly record struct PiptStateDiff(
    IReadOnlyDictionary<uint, List<PipeInfo>> ApplyModelEntries,
    IReadOnlyCollection<uint> ResetModelIds)
{
    public static PiptStateDiff Empty { get; } = new(
        new Dictionary<uint, List<PipeInfo>>(),
        Array.Empty<uint>());
}

public sealed class SceneStateService
{
    private readonly record struct EnvLightKitClaim(SceneLightKitState State, AssetLKIT Legacy);

    public static SceneStateService Default { get; } = new();

    private readonly object lightKitLock = new();
    private readonly object fogLock = new();
    private readonly object pickLock = new();
    private readonly object lodLock = new();
    private readonly object piptLock = new();

    private readonly List<SceneLightKitState> lightKitStates = new();
    private readonly Dictionary<uint, AssetLKIT> legacyLightKits = new();
    private readonly Dictionary<AssetLKIT, LightKitLight[]> normalizedLightKits = new();
    private readonly List<object> envLightKitOrder = new();
    private readonly Dictionary<object, EnvLightKitClaim> envLightKits = new();
    private readonly List<SceneFogState> fogStates = new();
    private readonly Dictionary<uint, AssetFOG> legacyFogs = new();
    private readonly Dictionary<uint, uint> pickEntries = new();
    private readonly Dictionary<uint, uint> unscopedPickEntries = new();
    private readonly List<object> pickSourceOrder = new();
    private readonly Dictionary<object, PickupTableEntry[]> pickSources = new();
    private readonly Dictionary<uint, float> lodMaxDistances = new();
    private readonly Dictionary<uint, float> unscopedLodMaxDistances = new();
    private readonly List<object> lodSourceOrder = new();
    private readonly Dictionary<object, LodTableEntry[]> lodSources = new();
    private readonly List<object> piptSourceOrder = new();
    private readonly Dictionary<object, Dictionary<uint, List<PipeInfo>>> piptSources = new();

    private AssetLKIT _sceneLightKit;
    private SceneLightKitState _activeLightKitState;
    private AssetFOG _activeFog;
    private SceneFogState? _activeFogState;

    public AssetLKIT SceneLightKit
    {
        get => _sceneLightKit;
        set
        {
            _sceneLightKit = value;
            _activeLightKitState = value != null ? SceneLightKitState.FromLegacy(value) : null;
        }
    }

    public SceneLightKitState ActiveLightKitState
    {
        get => _activeLightKitState;
        set
        {
            _activeLightKitState = value;
            if (value == null)
                _sceneLightKit = null;
        }
    }

    public AssetFOG ActiveFog
    {
        get => _activeFog;
        set
        {
            _activeFog = value;
            _activeFogState = value != null ? SceneFogState.FromLegacy(value) : null;
        }
    }

    public SceneFogState? ActiveFogState
    {
        get => _activeFogState;
        set
        {
            _activeFogState = value;
            if (!value.HasValue)
                _activeFog = null;
        }
    }

    public bool RenderBasedOnLodt { get; set; }
    public bool RenderBasedOnPipt { get; set; } = true;

    internal Dictionary<uint, uint> PickEntriesBacking => pickEntries;

    public void AddLightKit(AssetLKIT lkit)
    {
        if (lkit == null)
            return;

        LightKitLight[] normalizedLights = AssetRenderer.NormalizeLightKitLights(lkit.Lights);
        SceneLightKitState state = SceneLightKitState.FromLegacy(lkit);
        lock (lightKitLock)
        {
            RemoveLightKitStateLocked(lkit.assetID);
            lightKitStates.Add(state);
            legacyLightKits[lkit.assetID] = lkit;
            normalizedLightKits[lkit] = normalizedLights;
            _activeLightKitState = state;
            _sceneLightKit = lkit;
        }
    }

    public void AddLightKit(SceneLightKitState state)
    {
        if (state == null)
            return;

        SceneLightKitState normalizedState = NormalizeLightKitState(state);
        lock (lightKitLock)
        {
            RemoveLightKitStateLocked(normalizedState.AssetID);
            lightKitStates.Add(normalizedState);
            _activeLightKitState = normalizedState;
            _sceneLightKit = legacyLightKits.TryGetValue(normalizedState.AssetID, out AssetLKIT legacy) ? legacy : null;
        }
    }

    public void RemoveLightKit(AssetLKIT lkit)
    {
        if (lkit == null)
            return;

        lock (lightKitLock)
        {
            RemoveLightKitLocked(lkit.assetID, lkit);
        }
    }

    public void RemoveLightKit(uint assetId)
    {
        lock (lightKitLock)
            RemoveLightKitLocked(assetId, null);
    }

    public void SetEnvironmentLightKit(object source, AssetLKIT lkit)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (lkit == null)
        {
            SetEnvironmentLightKit(source, (SceneLightKitState)null);
            return;
        }

        LightKitLight[] normalizedLights = AssetRenderer.NormalizeLightKitLights(lkit.Lights);
        SceneLightKitState state = SceneLightKitState.FromLegacy(lkit);
        lock (lightKitLock)
        {
            envLightKits.TryGetValue(source, out EnvLightKitClaim previousClaim);
            if (!envLightKits.ContainsKey(source))
                envLightKitOrder.Add(source);

            normalizedLightKits[lkit] = normalizedLights;
            envLightKits[source] = new EnvLightKitClaim(state, lkit);

            if (previousClaim.Legacy != null && !ReferenceEquals(previousClaim.Legacy, lkit))
                RemoveUnusedNormalizedLightKitLocked(previousClaim.Legacy);

            ReevaluateActiveLightKitLocked();
        }
    }

    public void SetEnvironmentLightKit(object source, SceneLightKitState state)
    {
        ArgumentNullException.ThrowIfNull(source);

        SceneLightKitState normalizedState = state != null ? NormalizeLightKitState(state) : null;
        lock (lightKitLock)
        {
            envLightKits.TryGetValue(source, out EnvLightKitClaim previousClaim);
            if (!envLightKits.ContainsKey(source))
                envLightKitOrder.Add(source);

            AssetLKIT legacy = normalizedState != null && legacyLightKits.TryGetValue(normalizedState.AssetID, out AssetLKIT foundLegacy)
                ? foundLegacy
                : null;
            envLightKits[source] = new EnvLightKitClaim(normalizedState, legacy);

            if (previousClaim.Legacy != null && !ReferenceEquals(previousClaim.Legacy, legacy))
                RemoveUnusedNormalizedLightKitLocked(previousClaim.Legacy);

            ReevaluateActiveLightKitLocked();
        }
    }

    public void RemoveEnvironmentLightKit(object source)
    {
        if (source == null)
            return;

        lock (lightKitLock)
        {
            if (!envLightKits.Remove(source, out EnvLightKitClaim removedClaim))
                return;

            envLightKitOrder.Remove(source);
            if (removedClaim.Legacy != null)
                RemoveUnusedNormalizedLightKitLocked(removedClaim.Legacy);

            ReevaluateActiveLightKitLocked();
        }
    }

    private void RemoveLightKitStateLocked(uint assetId)
    {
        for (int i = lightKitStates.Count - 1; i >= 0; i--)
        {
            if (lightKitStates[i].AssetID == assetId)
                lightKitStates.RemoveAt(i);
        }
    }

    private void RemoveLightKitLocked(uint assetId, AssetLKIT explicitLegacy)
    {
        RemoveLightKitStateLocked(assetId);
        legacyLightKits.Remove(assetId, out AssetLKIT removedLegacy);

        List<AssetLKIT> clearedEnvLegacies = null;
        for (int i = 0; i < envLightKitOrder.Count; i++)
        {
            object source = envLightKitOrder[i];
            EnvLightKitClaim claim = envLightKits[source];
            if (claim.State?.AssetID == assetId || (explicitLegacy != null && ReferenceEquals(claim.Legacy, explicitLegacy)))
            {
                if (claim.Legacy != null)
                {
                    clearedEnvLegacies ??= new List<AssetLKIT>();
                    clearedEnvLegacies.Add(claim.Legacy);
                }
                envLightKits[source] = new EnvLightKitClaim(null, null);
            }
        }

        if (explicitLegacy != null)
            RemoveUnusedNormalizedLightKitLocked(explicitLegacy);
        if (removedLegacy != null && !ReferenceEquals(removedLegacy, explicitLegacy))
            RemoveUnusedNormalizedLightKitLocked(removedLegacy);
        if (clearedEnvLegacies != null)
        {
            foreach (AssetLKIT envLegacy in clearedEnvLegacies)
                RemoveUnusedNormalizedLightKitLocked(envLegacy);
        }

        ReevaluateActiveLightKitLocked();
    }

    private void RemoveUnusedNormalizedLightKitLocked(AssetLKIT lkit)
    {
        if (lkit == null)
            return;

        if (legacyLightKits.TryGetValue(lkit.assetID, out AssetLKIT registeredLegacy) && ReferenceEquals(registeredLegacy, lkit))
            return;

        foreach (EnvLightKitClaim claim in envLightKits.Values)
        {
            if (ReferenceEquals(claim.Legacy, lkit))
                return;
        }

        normalizedLightKits.Remove(lkit);
    }

    private void ReevaluateActiveLightKitLocked()
    {
        if (envLightKitOrder.Count > 0)
        {
            EnvLightKitClaim activeClaim = envLightKits[envLightKitOrder[^1]];
            _activeLightKitState = activeClaim.State;
            _sceneLightKit = activeClaim.Legacy ?? (activeClaim.State != null && legacyLightKits.TryGetValue(activeClaim.State.AssetID, out AssetLKIT envLegacy) ? envLegacy : null);
            return;
        }

        if (lightKitStates.Count > 0)
        {
            _activeLightKitState = lightKitStates[^1];
            _sceneLightKit = legacyLightKits.TryGetValue(_activeLightKitState.AssetID, out AssetLKIT legacy) ? legacy : null;
        }
        else
        {
            _activeLightKitState = null;
            _sceneLightKit = null;
        }
    }

    private static SceneLightKitState NormalizeLightKitState(SceneLightKitState state)
    {
        if (state.Lights == null || state.Lights.Length == 0)
            return new SceneLightKitState(state.AssetID, Array.Empty<SceneLightEntry>());

        SceneLightEntry[] normalized = new SceneLightEntry[state.Lights.Length];
        for (int i = 0; i < state.Lights.Length; i++)
        {
            SceneLightEntry light = state.Lights[i];
            Vector3 dir = light.Direction;
            float lenSq = dir.LengthSquared();
            if (lenSq > 0f && float.IsFinite(lenSq))
                dir /= MathF.Sqrt(lenSq);
            else
                dir = Vector3.Zero;

            normalized[i] = light with { Direction = dir };
        }

        return new SceneLightKitState(state.AssetID, normalized);
    }

    internal IReadOnlyList<LightKitLight> GetNormalizedLights(AssetLKIT lkit)
    {
        if (lkit == null)
            return Array.Empty<LightKitLight>();

        lock (lightKitLock)
            return normalizedLightKits.TryGetValue(lkit, out LightKitLight[] lights)
                ? lights
                : Array.Empty<LightKitLight>();
    }

    public void ClearActiveLightKit()
    {
        lock (lightKitLock)
        {
            _sceneLightKit = null;
            _activeLightKitState = null;
        }
    }

    public void AddFog(AssetFOG fog)
    {
        if (fog == null)
            return;

        SceneFogState state = SceneFogState.FromLegacy(fog);
        lock (fogLock)
        {
            RemoveFogStateLocked(fog.assetID);
            fogStates.Add(state);
            legacyFogs[fog.assetID] = fog;
            _activeFogState = state;
            _activeFog = fog;
        }
    }

    public void AddFog(SceneFogState fog)
    {
        lock (fogLock)
        {
            RemoveFogStateLocked(fog.AssetID);
            fogStates.Add(fog);
            _activeFogState = fog;
            _activeFog = legacyFogs.TryGetValue(fog.AssetID, out AssetFOG legacy) ? legacy : null;
        }
    }

    public void RemoveFog(AssetFOG fog)
    {
        if (fog == null)
            return;

        RemoveFog(fog.assetID);
    }

    public void RemoveFog(uint assetId)
    {
        lock (fogLock)
        {
            RemoveFogStateLocked(assetId);
            legacyFogs.Remove(assetId);

            if (fogStates.Count > 0)
            {
                _activeFogState = fogStates[^1];
                _activeFog = legacyFogs.TryGetValue(_activeFogState.Value.AssetID, out AssetFOG legacy) ? legacy : null;
            }
            else
            {
                _activeFogState = null;
                _activeFog = null;
            }
        }
    }

    private void RemoveFogStateLocked(uint assetId)
    {
        for (int i = fogStates.Count - 1; i >= 0; i--)
        {
            if (fogStates[i].AssetID == assetId)
                fogStates.RemoveAt(i);
        }
    }

    public void RegisterPickEntries(IEnumerable<EntryPICK> entries, bool clearExisting = true) =>
        RegisterPickEntries(
            entries?.Select(e => new PickupTableEntry(e.PickupHash, e.Model)),
            clearExisting);

    public void RegisterPickEntries(IEnumerable<PickupTableEntry> entries, bool clearExisting = true)
    {
        lock (pickLock)
        {
            if (clearExisting)
                unscopedPickEntries.Clear();

            if (entries != null)
            {
                foreach (PickupTableEntry entry in entries)
                    unscopedPickEntries[entry.PickupHash] = entry.ModelAssetId;
            }

            RebuildPickEntriesLocked();
        }
    }

    public void RegisterPickEntries(object source, IEnumerable<EntryPICK> entries) =>
        RegisterPickEntries(
            source,
            entries?.Select(e => new PickupTableEntry(e.PickupHash, e.Model)));

    public void RegisterPickEntries(object source, IEnumerable<PickupTableEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(source);

        PickupTableEntry[] snapshot = entries != null ? entries.ToArray() : Array.Empty<PickupTableEntry>();
        lock (pickLock)
        {
            if (!pickSources.ContainsKey(source))
                pickSourceOrder.Add(source);
            pickSources[source] = snapshot;
            RebuildPickEntriesLocked();
        }
    }

    public void UnregisterPickEntries(IEnumerable<EntryPICK> entries) =>
        UnregisterPickEntries(entries?.Select(e => new PickupTableEntry(e.PickupHash, e.Model)));

    public void UnregisterPickEntries(IEnumerable<PickupTableEntry> entries)
    {
        if (entries == null)
            return;

        lock (pickLock)
        {
            foreach (PickupTableEntry entry in entries)
                unscopedPickEntries.Remove(entry.PickupHash);

            RebuildPickEntriesLocked();
        }
    }

    public void UnregisterPickEntries(object source)
    {
        if (source == null)
            return;

        lock (pickLock)
        {
            if (!pickSources.Remove(source))
                return;

            pickSourceOrder.Remove(source);
            RebuildPickEntriesLocked();
        }
    }

    public void SetPickEntry(uint pickupHash, uint modelId)
    {
        lock (pickLock)
        {
            unscopedPickEntries[pickupHash] = modelId;
            RebuildPickEntriesLocked();
        }
    }

    public void ClearPickEntries()
    {
        lock (pickLock)
        {
            unscopedPickEntries.Clear();
            pickSources.Clear();
            pickSourceOrder.Clear();
            pickEntries.Clear();
        }
    }

    private void RebuildPickEntriesLocked()
    {
        pickEntries.Clear();
        foreach (KeyValuePair<uint, uint> pair in unscopedPickEntries)
            pickEntries[pair.Key] = pair.Value;

        for (int i = 0; i < pickSourceOrder.Count; i++)
        {
            PickupTableEntry[] sourceEntries = pickSources[pickSourceOrder[i]];
            for (int j = 0; j < sourceEntries.Length; j++)
            {
                PickupTableEntry entry = sourceEntries[j];
                pickEntries[entry.PickupHash] = entry.ModelAssetId;
            }
        }
    }

    public bool TryGetPickupModel(uint pickupHash, out uint modelId)
    {
        lock (pickLock)
            return pickEntries.TryGetValue(pickupHash, out modelId);
    }

    public bool ContainsPickupEntry(uint pickupHash)
    {
        lock (pickLock)
            return pickEntries.ContainsKey(pickupHash);
    }

    public void RegisterLodEntries(IEnumerable<EntryLODT> entries) =>
        RegisterLodEntries(entries?.Select(e => new LodTableEntry(e.BaseModel, e.MaxDistance)));

    public void RegisterLodEntries(IEnumerable<LodTableEntry> entries)
    {
        if (entries == null)
            return;

        lock (lodLock)
        {
            foreach (LodTableEntry entry in entries)
                unscopedLodMaxDistances[entry.BaseModelAssetId] = entry.MaxDistance;

            RebuildLodEntriesLocked();
        }
    }

    public void RegisterLodEntries(object source, IEnumerable<EntryLODT> entries) =>
        RegisterLodEntries(
            source,
            entries?.Select(e => new LodTableEntry(e.BaseModel, e.MaxDistance)));

    public void RegisterLodEntries(object source, IEnumerable<LodTableEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(source);

        LodTableEntry[] snapshot = entries != null ? entries.ToArray() : Array.Empty<LodTableEntry>();
        lock (lodLock)
        {
            if (!lodSources.ContainsKey(source))
                lodSourceOrder.Add(source);
            lodSources[source] = snapshot;
            RebuildLodEntriesLocked();
        }
    }

    public void UnregisterLodEntries(IEnumerable<EntryLODT> entries) =>
        UnregisterLodEntries(entries?.Select(e => new LodTableEntry(e.BaseModel, e.MaxDistance)));

    public void UnregisterLodEntries(IEnumerable<LodTableEntry> entries)
    {
        if (entries == null)
            return;

        lock (lodLock)
        {
            foreach (LodTableEntry entry in entries)
            {
                if (unscopedLodMaxDistances.TryGetValue(entry.BaseModelAssetId, out float distance) && distance == entry.MaxDistance)
                    unscopedLodMaxDistances.Remove(entry.BaseModelAssetId);
            }

            RebuildLodEntriesLocked();
        }
    }

    public void UnregisterLodEntries(object source)
    {
        if (source == null)
            return;

        lock (lodLock)
        {
            if (!lodSources.Remove(source))
                return;

            lodSourceOrder.Remove(source);
            RebuildLodEntriesLocked();
        }
    }

    public void SetLodMaxDistance(uint modelId, float maxDistance)
    {
        lock (lodLock)
        {
            unscopedLodMaxDistances[modelId] = maxDistance;
            RebuildLodEntriesLocked();
        }
    }

    public void ClearLodEntries()
    {
        lock (lodLock)
        {
            unscopedLodMaxDistances.Clear();
            lodSources.Clear();
            lodSourceOrder.Clear();
            lodMaxDistances.Clear();
        }
    }

    private void RebuildLodEntriesLocked()
    {
        lodMaxDistances.Clear();
        foreach (KeyValuePair<uint, float> pair in unscopedLodMaxDistances)
            lodMaxDistances[pair.Key] = pair.Value;

        for (int i = 0; i < lodSourceOrder.Count; i++)
        {
            LodTableEntry[] sourceEntries = lodSources[lodSourceOrder[i]];
            for (int j = 0; j < sourceEntries.Length; j++)
            {
                LodTableEntry entry = sourceEntries[j];
                lodMaxDistances[entry.BaseModelAssetId] = entry.MaxDistance;
            }
        }
    }

    public float GetMaxDistance(uint modelId, float defaultDistance = SharpRenderer.DefaultLODTDistance)
    {
        lock (lodLock)
            return lodMaxDistances.TryGetValue(modelId, out float maxDistance) ? maxDistance : defaultDistance;
    }

    public PiptStateDiff RegisterPiptEntries(object source, IReadOnlyDictionary<uint, List<PipeInfo>> entries)
    {
        ArgumentNullException.ThrowIfNull(source);

        var snapshot = new Dictionary<uint, List<PipeInfo>>();
        if (entries != null)
        {
            foreach (KeyValuePair<uint, List<PipeInfo>> pair in entries)
            {
                if (pair.Value != null && pair.Value.Count > 0)
                    snapshot[pair.Key] = new List<PipeInfo>(pair.Value);
            }
        }

        lock (piptLock)
        {
            var affectedModelIds = new HashSet<uint>();
            if (piptSources.TryGetValue(source, out Dictionary<uint, List<PipeInfo>> previous))
            {
                foreach (uint modelId in previous.Keys)
                    affectedModelIds.Add(modelId);
            }
            else
            {
                piptSourceOrder.Add(source);
            }

            foreach (uint modelId in snapshot.Keys)
                affectedModelIds.Add(modelId);

            piptSources[source] = snapshot;
            return ComputePiptDiffLocked(affectedModelIds);
        }
    }

    public PiptStateDiff UnregisterPiptEntries(object source)
    {
        if (source == null)
            return PiptStateDiff.Empty;

        lock (piptLock)
        {
            if (!piptSources.Remove(source, out Dictionary<uint, List<PipeInfo>> removed))
                return PiptStateDiff.Empty;

            piptSourceOrder.Remove(source);
            if (removed.Count == 0)
                return PiptStateDiff.Empty;

            var affectedModelIds = new HashSet<uint>(removed.Keys);
            return ComputePiptDiffLocked(affectedModelIds);
        }
    }

    public bool TryGetEffectivePiptEntries(uint modelId, out IReadOnlyList<PipeInfo> entries)
    {
        lock (piptLock)
        {
            List<PipeInfo> effective = FindEffectivePiptEntriesLocked(modelId);
            if (effective != null)
            {
                entries = new List<PipeInfo>(effective);
                return true;
            }

            entries = null;
            return false;
        }
    }

    private PiptStateDiff ComputePiptDiffLocked(HashSet<uint> affectedModelIds)
    {
        if (affectedModelIds.Count == 0)
            return PiptStateDiff.Empty;

        var applyEntries = new Dictionary<uint, List<PipeInfo>>();
        var resetModelIds = new List<uint>();

        foreach (uint modelId in affectedModelIds)
        {
            List<PipeInfo> effective = FindEffectivePiptEntriesLocked(modelId);
            if (effective != null)
                applyEntries[modelId] = new List<PipeInfo>(effective);
            else
                resetModelIds.Add(modelId);
        }

        return new PiptStateDiff(applyEntries, resetModelIds);
    }

    private List<PipeInfo> FindEffectivePiptEntriesLocked(uint modelId)
    {
        for (int i = piptSourceOrder.Count - 1; i >= 0; i--)
        {
            Dictionary<uint, List<PipeInfo>> sourceEntries = piptSources[piptSourceOrder[i]];
            if (sourceEntries.TryGetValue(modelId, out List<PipeInfo> list))
                return list;
        }

        return null;
    }
}
