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

public sealed class SceneStateService
{
    public static SceneStateService Default { get; } = new();

    private readonly object lightKitLock = new();
    private readonly object fogLock = new();
    private readonly object pickLock = new();
    private readonly object lodLock = new();

    private readonly List<SceneLightKitState> lightKitStates = new();
    private readonly Dictionary<uint, AssetLKIT> legacyLightKits = new();
    private readonly Dictionary<AssetLKIT, LightKitLight[]> normalizedLightKits = new();
    private readonly List<SceneFogState> fogStates = new();
    private readonly Dictionary<uint, AssetFOG> legacyFogs = new();
    private readonly Dictionary<uint, uint> pickEntries = new();
    private readonly Dictionary<uint, float> lodMaxDistances = new();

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
            normalizedLightKits.Remove(lkit);
            RemoveLightKitLocked(lkit.assetID);
        }
    }

    public void RemoveLightKit(uint assetId)
    {
        lock (lightKitLock)
            RemoveLightKitLocked(assetId);
    }

    private void RemoveLightKitStateLocked(uint assetId)
    {
        for (int i = lightKitStates.Count - 1; i >= 0; i--)
        {
            if (lightKitStates[i].AssetID == assetId)
                lightKitStates.RemoveAt(i);
        }
    }

    private void RemoveLightKitLocked(uint assetId)
    {
        RemoveLightKitStateLocked(assetId);
        if (legacyLightKits.Remove(assetId, out AssetLKIT removedLegacy))
            normalizedLightKits.Remove(removedLegacy);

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
                pickEntries.Clear();

            if (entries == null)
                return;

            foreach (PickupTableEntry entry in entries)
                pickEntries[entry.PickupHash] = entry.ModelAssetId;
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
                pickEntries.Remove(entry.PickupHash);
        }
    }

    public void SetPickEntry(uint pickupHash, uint modelId)
    {
        lock (pickLock)
            pickEntries[pickupHash] = modelId;
    }

    public void ClearPickEntries()
    {
        lock (pickLock)
            pickEntries.Clear();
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
                lodMaxDistances[entry.BaseModelAssetId] = entry.MaxDistance;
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
                if (lodMaxDistances.TryGetValue(entry.BaseModelAssetId, out float distance) && distance == entry.MaxDistance)
                    lodMaxDistances.Remove(entry.BaseModelAssetId);
            }
        }
    }

    public void SetLodMaxDistance(uint modelId, float maxDistance)
    {
        lock (lodLock)
            lodMaxDistances[modelId] = maxDistance;
    }

    public void ClearLodEntries()
    {
        lock (lodLock)
            lodMaxDistances.Clear();
    }

    public float GetMaxDistance(uint modelId, float defaultDistance = SharpRenderer.DefaultLODTDistance)
    {
        lock (lodLock)
            return lodMaxDistances.TryGetValue(modelId, out float maxDistance) ? maxDistance : defaultDistance;
    }
}
