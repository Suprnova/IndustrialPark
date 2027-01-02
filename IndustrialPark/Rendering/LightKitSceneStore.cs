using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

internal sealed class LightKitSceneStore
{
    private readonly record struct EnvLightKitClaim(uint TargetAssetId, SceneLightKitState FallbackState);

    private readonly object syncLock = new();
    private readonly List<SceneLightKitState> lightKitStates = new();
    private readonly List<object> envLightKitOrder = new();
    private readonly Dictionary<object, EnvLightKitClaim> envLightKits = new();

    private SceneLightKitState _activeLightKitState;

    public SceneLightKitState ActiveLightKitState
    {
        get
        {
            lock (syncLock)
                return _activeLightKitState;
        }
        set
        {
            lock (syncLock)
                _activeLightKitState = value;
        }
    }

    public void AddLightKit(SceneLightKitState state)
    {
        if (state == null)
            return;

        SceneLightKitState normalizedState = NormalizeLightKitState(state);
        lock (syncLock)
        {
            RemoveLightKitStateLocked(normalizedState.AssetID);
            lightKitStates.Add(normalizedState);
            ReevaluateActiveLightKitLocked();
        }
    }

    public void RemoveLightKit(uint assetId)
    {
        lock (syncLock)
            RemoveLightKitLocked(assetId);
    }

    public void SetEnvironmentLightKit(object source, uint lightKitAssetId)
    {
        ArgumentNullException.ThrowIfNull(source);

        lock (syncLock)
        {
            if (!envLightKits.ContainsKey(source))
                envLightKitOrder.Add(source);

            envLightKits[source] = new EnvLightKitClaim(lightKitAssetId, null);
            ReevaluateActiveLightKitLocked();
        }
    }

    public void SetEnvironmentLightKit(object source, SceneLightKitState state)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (state == null)
        {
            SetEnvironmentLightKit(source, 0u);
            return;
        }

        SceneLightKitState normalizedState = NormalizeLightKitState(state);
        lock (syncLock)
        {
            if (!envLightKits.ContainsKey(source))
                envLightKitOrder.Add(source);

            envLightKits[source] = new EnvLightKitClaim(normalizedState.AssetID, normalizedState);
            ReevaluateActiveLightKitLocked();
        }
    }

    public void RemoveEnvironmentLightKit(object source)
    {
        if (source == null)
            return;

        lock (syncLock)
        {
            if (!envLightKits.Remove(source))
                return;

            envLightKitOrder.Remove(source);
            ReevaluateActiveLightKitLocked();
        }
    }

    public void ClearActiveLightKit()
    {
        lock (syncLock)
            _activeLightKitState = null;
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

        for (int i = 0; i < envLightKitOrder.Count; i++)
        {
            object source = envLightKitOrder[i];
            EnvLightKitClaim claim = envLightKits[source];
            if (claim.TargetAssetId == assetId && claim.FallbackState != null)
                envLightKits[source] = new EnvLightKitClaim(claim.TargetAssetId, null);
        }

        ReevaluateActiveLightKitLocked();
    }

    private bool TryFindLightKitStateLocked(uint assetId, out SceneLightKitState state)
    {
        for (int i = lightKitStates.Count - 1; i >= 0; i--)
        {
            if (lightKitStates[i].AssetID == assetId)
            {
                state = lightKitStates[i];
                return true;
            }
        }

        state = null;
        return false;
    }

    private void ReevaluateActiveLightKitLocked()
    {
        if (envLightKitOrder.Count > 0)
        {
            EnvLightKitClaim activeClaim = envLightKits[envLightKitOrder[^1]];
            if (activeClaim.TargetAssetId == 0)
            {
                _activeLightKitState = null;
                return;
            }

            if (TryFindLightKitStateLocked(activeClaim.TargetAssetId, out SceneLightKitState registeredState))
            {
                _activeLightKitState = registeredState;
                return;
            }

            _activeLightKitState = activeClaim.FallbackState;
            return;
        }

        _activeLightKitState = lightKitStates.Count > 0 ? lightKitStates[^1] : null;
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
}
