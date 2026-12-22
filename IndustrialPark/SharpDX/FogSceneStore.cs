using IndustrialPark.Assets;
using System.Collections.Generic;

namespace IndustrialPark;

internal sealed class FogSceneStore
{
    private readonly object syncLock = new();
    private readonly List<SceneFogState> fogStates = new();
    private readonly Dictionary<uint, AssetFOG> legacyFogs = new();

    private AssetFOG _activeFog;
    private SceneFogState? _activeFogState;

    public AssetFOG ActiveFog
    {
        get
        {
            lock (syncLock)
                return _activeFog;
        }
        set
        {
            SceneFogState? state = value != null ? SceneFogState.FromLegacy(value) : null;
            lock (syncLock)
            {
                _activeFog = value;
                _activeFogState = state;
            }
        }
    }

    public SceneFogState? ActiveFogState
    {
        get
        {
            lock (syncLock)
                return _activeFogState;
        }
        set
        {
            lock (syncLock)
            {
                _activeFogState = value;
                if (!value.HasValue || (_activeFog != null && _activeFog.assetID != value.Value.AssetID))
                    _activeFog = null;
            }
        }
    }

    internal (AssetFOG ActiveFog, SceneFogState? ActiveFogState) GetActiveFogSnapshot()
    {
        lock (syncLock)
            return (_activeFog, _activeFogState);
    }

    public void AddFog(AssetFOG fog)
    {
        if (fog == null)
            return;

        SceneFogState state = SceneFogState.FromLegacy(fog);
        lock (syncLock)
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
        lock (syncLock)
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
        lock (syncLock)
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
}
