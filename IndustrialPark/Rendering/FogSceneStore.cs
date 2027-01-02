using System.Collections.Generic;

namespace IndustrialPark.Rendering;

internal sealed class FogSceneStore
{
    private readonly object syncLock = new();
    private readonly List<SceneFogState> fogStates = new();

    private SceneFogState? _activeFogState;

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
            }
        }
    }

    public void AddFog(SceneFogState fog)
    {
        lock (syncLock)
        {
            RemoveFogStateLocked(fog.AssetID);
            fogStates.Add(fog);
            _activeFogState = fog;
        }
    }

    public void RemoveFog(uint assetId)
    {
        lock (syncLock)
        {
            RemoveFogStateLocked(assetId);
            _activeFogState = fogStates.Count > 0 ? fogStates[^1] : null;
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
