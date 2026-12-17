using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark;

public sealed class SceneStateService
{
    public static SceneStateService Default { get; } = new();

    private readonly object lightKitLock = new();
    private readonly object fogLock = new();
    private readonly object pickLock = new();
    private readonly object lodLock = new();

    private readonly List<AssetLKIT> lightKits = new();
    private readonly Dictionary<AssetLKIT, LightKitLight[]> normalizedLightKits = new();
    private readonly List<AssetFOG> fogs = new();
    private readonly Dictionary<uint, uint> pickEntries = new();
    private readonly Dictionary<uint, float> lodMaxDistances = new();

    public AssetLKIT SceneLightKit { get; set; }
    public AssetFOG ActiveFog { get; set; }
    public bool RenderBasedOnLodt { get; set; }
    public bool RenderBasedOnPipt { get; set; } = true;

    internal Dictionary<uint, uint> PickEntriesBacking => pickEntries;

    public void AddLightKit(AssetLKIT lkit)
    {
        if (lkit == null)
            return;

        LightKitLight[] normalizedLights = AssetRenderer.NormalizeLightKitLights(lkit.Lights);
        lock (lightKitLock)
        {
            lightKits.Remove(lkit);
            lightKits.Add(lkit);
            normalizedLightKits[lkit] = normalizedLights;
            SceneLightKit = lkit;
        }
    }

    public void RemoveLightKit(AssetLKIT lkit)
    {
        if (lkit == null)
            return;

        lock (lightKitLock)
        {
            lightKits.Remove(lkit);
            normalizedLightKits.Remove(lkit);
            SceneLightKit = lightKits.Count > 0 ? lightKits[^1] : null;
        }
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
            SceneLightKit = null;
    }

    public void AddFog(AssetFOG fog)
    {
        if (fog == null)
            return;

        lock (fogLock)
        {
            fogs.Remove(fog);
            fogs.Add(fog);
            ActiveFog = fog;
        }
    }

    public void RemoveFog(AssetFOG fog)
    {
        if (fog == null)
            return;

        lock (fogLock)
        {
            fogs.Remove(fog);
            ActiveFog = fogs.Count > 0 ? fogs[^1] : null;
        }
    }

    public void RegisterPickEntries(IEnumerable<EntryPICK> entries, bool clearExisting = true)
    {
        lock (pickLock)
        {
            if (clearExisting)
                pickEntries.Clear();

            if (entries == null)
                return;

            foreach (EntryPICK entry in entries)
                pickEntries[entry.PickupHash] = entry.Model;
        }
    }

    public void UnregisterPickEntries(IEnumerable<EntryPICK> entries)
    {
        if (entries == null)
            return;

        lock (pickLock)
        {
            foreach (EntryPICK entry in entries)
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

    public void RegisterLodEntries(IEnumerable<EntryLODT> entries)
    {
        if (entries == null)
            return;

        lock (lodLock)
        {
            foreach (EntryLODT entry in entries)
                lodMaxDistances[entry.BaseModel] = entry.MaxDistance;
        }
    }

    public void UnregisterLodEntries(IEnumerable<EntryLODT> entries)
    {
        if (entries == null)
            return;

        lock (lodLock)
        {
            foreach (EntryLODT entry in entries)
            {
                if (lodMaxDistances.TryGetValue(entry.BaseModel, out float distance) && distance == entry.MaxDistance)
                    lodMaxDistances.Remove(entry.BaseModel);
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
