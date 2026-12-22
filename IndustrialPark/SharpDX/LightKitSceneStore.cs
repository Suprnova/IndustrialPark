using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

internal sealed class LightKitSceneStore
{
    private readonly record struct EnvLightKitClaim(uint TargetAssetId, SceneLightKitState FallbackState, AssetLKIT FallbackLegacy);

    private readonly object syncLock = new();
    private readonly List<SceneLightKitState> lightKitStates = new();
    private readonly Dictionary<uint, AssetLKIT> legacyLightKits = new();
    private readonly Dictionary<AssetLKIT, LightKitLight[]> normalizedLightKits = new();
    private readonly List<object> envLightKitOrder = new();
    private readonly Dictionary<object, EnvLightKitClaim> envLightKits = new();

    private AssetLKIT _sceneLightKit;
    private SceneLightKitState _activeLightKitState;

    public AssetLKIT SceneLightKit
    {
        get
        {
            lock (syncLock)
                return _sceneLightKit;
        }
        set
        {
            SceneLightKitState state = value != null ? SceneLightKitState.FromLegacy(value) : null;
            lock (syncLock)
            {
                _sceneLightKit = value;
                _activeLightKitState = state;
            }
        }
    }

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
            {
                _activeLightKitState = value;
                if (value == null || (_sceneLightKit != null && _sceneLightKit.assetID != value.AssetID))
                    _sceneLightKit = null;
            }
        }
    }

    public void AddLightKit(AssetLKIT lkit)
    {
        if (lkit == null)
            return;

        LightKitLight[] normalizedLights = AssetRenderer.NormalizeLightKitLights(lkit.Lights);
        SceneLightKitState state = SceneLightKitState.FromLegacy(lkit);
        lock (syncLock)
        {
            legacyLightKits.TryGetValue(lkit.assetID, out AssetLKIT previousLegacy);
            RemoveLightKitStateLocked(lkit.assetID);
            lightKitStates.Add(state);
            legacyLightKits[lkit.assetID] = lkit;
            normalizedLightKits[lkit] = normalizedLights;

            if (previousLegacy != null && !ReferenceEquals(previousLegacy, lkit))
                RemoveUnusedNormalizedLightKitLocked(previousLegacy);

            ReevaluateActiveLightKitLocked();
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

    public void RemoveLightKit(AssetLKIT lkit)
    {
        if (lkit == null)
            return;

        lock (syncLock)
        {
            RemoveLightKitLocked(lkit.assetID, lkit);
        }
    }

    public void RemoveLightKit(uint assetId)
    {
        lock (syncLock)
            RemoveLightKitLocked(assetId, null);
    }

    public void SetEnvironmentLightKit(object source, uint lightKitAssetId)
    {
        ArgumentNullException.ThrowIfNull(source);

        lock (syncLock)
        {
            envLightKits.TryGetValue(source, out EnvLightKitClaim previousClaim);
            if (!envLightKits.ContainsKey(source))
                envLightKitOrder.Add(source);

            envLightKits[source] = new EnvLightKitClaim(lightKitAssetId, null, null);

            if (previousClaim.FallbackLegacy != null)
                RemoveUnusedNormalizedLightKitLocked(previousClaim.FallbackLegacy);

            ReevaluateActiveLightKitLocked();
        }
    }

    public void SetEnvironmentLightKit(object source, AssetLKIT lkit)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (lkit == null)
        {
            SetEnvironmentLightKit(source, 0u);
            return;
        }

        LightKitLight[] normalizedLights = AssetRenderer.NormalizeLightKitLights(lkit.Lights);
        SceneLightKitState state = SceneLightKitState.FromLegacy(lkit);
        lock (syncLock)
        {
            envLightKits.TryGetValue(source, out EnvLightKitClaim previousClaim);
            if (!envLightKits.ContainsKey(source))
                envLightKitOrder.Add(source);

            normalizedLightKits[lkit] = normalizedLights;
            envLightKits[source] = new EnvLightKitClaim(lkit.assetID, state, lkit);

            if (previousClaim.FallbackLegacy != null && !ReferenceEquals(previousClaim.FallbackLegacy, lkit))
                RemoveUnusedNormalizedLightKitLocked(previousClaim.FallbackLegacy);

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
            envLightKits.TryGetValue(source, out EnvLightKitClaim previousClaim);
            if (!envLightKits.ContainsKey(source))
                envLightKitOrder.Add(source);

            envLightKits[source] = new EnvLightKitClaim(normalizedState.AssetID, normalizedState, null);

            if (previousClaim.FallbackLegacy != null)
                RemoveUnusedNormalizedLightKitLocked(previousClaim.FallbackLegacy);

            ReevaluateActiveLightKitLocked();
        }
    }

    public void RemoveEnvironmentLightKit(object source)
    {
        if (source == null)
            return;

        lock (syncLock)
        {
            if (!envLightKits.Remove(source, out EnvLightKitClaim removedClaim))
                return;

            envLightKitOrder.Remove(source);
            if (removedClaim.FallbackLegacy != null)
                RemoveUnusedNormalizedLightKitLocked(removedClaim.FallbackLegacy);

            ReevaluateActiveLightKitLocked();
        }
    }

    public IReadOnlyList<LightKitLight> GetNormalizedLights(AssetLKIT lkit)
    {
        if (lkit == null)
            return Array.Empty<LightKitLight>();

        lock (syncLock)
            return normalizedLightKits.TryGetValue(lkit, out LightKitLight[] lights)
                ? lights
                : Array.Empty<LightKitLight>();
    }

    public void ClearActiveLightKit()
    {
        lock (syncLock)
        {
            _sceneLightKit = null;
            _activeLightKitState = null;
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
            bool matchesAssetId = claim.TargetAssetId == assetId;
            bool matchesExplicitLegacy = explicitLegacy != null && ReferenceEquals(claim.FallbackLegacy, explicitLegacy);
            if ((matchesAssetId || matchesExplicitLegacy) && (claim.FallbackState != null || claim.FallbackLegacy != null))
            {
                if (claim.FallbackLegacy != null)
                {
                    clearedEnvLegacies ??= new List<AssetLKIT>();
                    clearedEnvLegacies.Add(claim.FallbackLegacy);
                }
                envLightKits[source] = new EnvLightKitClaim(claim.TargetAssetId, null, null);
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
            if (ReferenceEquals(claim.FallbackLegacy, lkit))
                return;
        }

        normalizedLightKits.Remove(lkit);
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
                _sceneLightKit = null;
                return;
            }

            if (TryFindLightKitStateLocked(activeClaim.TargetAssetId, out SceneLightKitState registeredState))
            {
                _activeLightKitState = registeredState;
                _sceneLightKit = legacyLightKits.TryGetValue(activeClaim.TargetAssetId, out AssetLKIT registeredLegacy) ? registeredLegacy : null;
                return;
            }

            _activeLightKitState = activeClaim.FallbackState;
            _sceneLightKit = activeClaim.FallbackLegacy ?? (activeClaim.FallbackState != null && legacyLightKits.TryGetValue(activeClaim.TargetAssetId, out AssetLKIT envLegacy) ? envLegacy : null);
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
}
