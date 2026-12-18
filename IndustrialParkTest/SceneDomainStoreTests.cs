using IndustrialPark;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

public class SceneDomainStoreTests
{
    private static T Uninitialized<T>(uint assetId) where T : Asset
    {
        var asset = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        asset.assetID = assetId;
        asset.assetName = $"TEST_{assetId:X8}";
        return asset;
    }

    private static PipeInfo CreatePipeInfo(uint modelId, BlendFactorType srcBlend, BlendFactorType dstBlend)
    {
        PipeInfo info = PipeInfo.Create(GameVersion.BFBB);
        info.Model = modelId;
        info.SourceBlend = srcBlend;
        info.DestinationBlend = dstBlend;
        return info;
    }

    [Fact]
    public void LightKitSceneStore_ManagesLegacyEvilHopAndEnvironmentPrecedence()
    {
        var store = new LightKitSceneStore();

        Assert.Null(store.SceneLightKit);
        Assert.Null(store.ActiveLightKitState);

        var legacyKit = Uninitialized<AssetLKIT>(0x1001u);
        store.AddLightKit(legacyKit);
        Assert.Same(legacyKit, store.SceneLightKit);
        Assert.NotNull(store.ActiveLightKitState);
        Assert.Equal(0x1001u, store.ActiveLightKitState.AssetID);

        // State-only (EvilHop) light kit normalizes light directions and becomes active.
        var evilState = new SceneLightKitState(
            0x1002u,
            [
                new SceneLightEntry(2, 1f, 0.5f, 0.25f, 1f, new Vector3(3f, 4f, 0f)),
                new SceneLightEntry(2, 1f, 1f, 1f, 1f, new Vector3(float.NaN, 0f, 0f)),
            ]);
        store.AddLightKit(evilState);
        Assert.Null(store.SceneLightKit);
        Assert.NotNull(store.ActiveLightKitState);
        Assert.Equal(0x1002u, store.ActiveLightKitState.AssetID);
        Assert.Equal(new Vector3(0.6f, 0.8f, 0f), store.ActiveLightKitState.Lights[0].Direction);
        Assert.Equal(Vector3.Zero, store.ActiveLightKitState.Lights[1].Direction);

        // Environment light kit claims take precedence over registered light kits.
        var envSourceA = new object();
        var envSourceB = new object();
        var envStateA = new SceneLightKitState(0x2001u, Array.Empty<SceneLightEntry>());
        var envStateB = new SceneLightKitState(0x2002u, Array.Empty<SceneLightEntry>());

        store.SetEnvironmentLightKit(envSourceA, envStateA);
        Assert.Equal(0x2001u, store.ActiveLightKitState.AssetID);

        store.SetEnvironmentLightKit(envSourceB, envStateB);
        Assert.Equal(0x2002u, store.ActiveLightKitState.AssetID);

        // Removing envSourceB falls back to envSourceA; removing envSourceA falls back to lightKitStates.
        store.RemoveEnvironmentLightKit(envSourceB);
        Assert.Equal(0x2001u, store.ActiveLightKitState.AssetID);

        store.RemoveEnvironmentLightKit(envSourceA);
        Assert.Equal(0x1002u, store.ActiveLightKitState.AssetID);

        // Removing 0x1002 falls back to legacyKit.
        store.RemoveLightKit(0x1002u);
        Assert.Same(legacyKit, store.SceneLightKit);
        Assert.Equal(0x1001u, store.ActiveLightKitState.AssetID);

        // ClearActiveLightKit clears active references.
        store.ClearActiveLightKit();
        Assert.Null(store.SceneLightKit);
        Assert.Null(store.ActiveLightKitState);

        // Null guards do not throw.
        store.AddLightKit((AssetLKIT)null);
        store.AddLightKit((SceneLightKitState)null);
        store.RemoveLightKit((AssetLKIT)null);
        store.RemoveEnvironmentLightKit(null);
        Assert.Empty(store.GetNormalizedLights(null));
    }

    [Fact]
    public void LightKitSceneStore_AddLightKitAfterEnvironmentClaim_PreservesEnvironmentPrecedenceAndResolvesLive()
    {
        var store = new LightKitSceneStore();
        var envSource = new object();

        var envLegacyKit = Uninitialized<AssetLKIT>(0x2101u);
        envLegacyKit.Lights =
        [
            new LightKitLight { Type = 1, ColorRed = 0.25f, ColorGreen = 0.5f, ColorBlue = 0.75f, ColorAlpha = 1f }
        ];
        var unrelatedLegacyKit = Uninitialized<AssetLKIT>(0x2102u);
        var unrelatedStateKit = new SceneLightKitState(
            0x2103u,
            [new SceneLightEntry(1, 0.9f, 0.8f, 0.7f, 1f, Vector3.Zero)]);

        // Register ID-based ENV claim before target LKIT is loaded (late-loaded target LKIT).
        store.SetEnvironmentLightKit(envSource, envLegacyKit.assetID);
        Assert.Null(store.ActiveLightKitState);
        Assert.Null(store.SceneLightKit);

        // Adding unrelated legacy and state-only light kits after ENV claim does not override ENV precedence.
        store.AddLightKit(unrelatedLegacyKit);
        Assert.Null(store.ActiveLightKitState);
        Assert.Null(store.SceneLightKit);

        store.AddLightKit(unrelatedStateKit);
        Assert.Null(store.ActiveLightKitState);
        Assert.Null(store.SceneLightKit);

        // Late-loading the target LKIT activates ENV lighting automatically.
        store.AddLightKit(envLegacyKit);
        Assert.Same(envLegacyKit, store.SceneLightKit);
        Assert.NotNull(store.ActiveLightKitState);
        Assert.Equal(envLegacyKit.assetID, store.ActiveLightKitState.AssetID);
        Assert.Single(store.GetNormalizedLights(envLegacyKit));

        // Adding additional unrelated light kits (both overloads) after target LKIT is active keeps ENV in control.
        var anotherLegacyKit = Uninitialized<AssetLKIT>(0x2104u);
        var anotherStateKit = new SceneLightKitState(0x2105u, Array.Empty<SceneLightEntry>());
        store.AddLightKit(anotherLegacyKit);
        store.AddLightKit(anotherStateKit);
        Assert.Same(envLegacyKit, store.SceneLightKit);
        Assert.Equal(envLegacyKit.assetID, store.ActiveLightKitState.AssetID);

        // Updating the target ID with a new SceneLightKitState updates active lighting live while keeping ENV precedence.
        var updatedTargetState = new SceneLightKitState(
            envLegacyKit.assetID,
            [new SceneLightEntry(2, 0.4f, 0.6f, 0.8f, 1f, new Vector3(0f, 3f, 4f))]);
        store.AddLightKit(updatedTargetState);
        Assert.Equal(envLegacyKit.assetID, store.ActiveLightKitState.AssetID);
        Assert.Equal(new Vector3(0f, 0.6f, 0.8f), store.ActiveLightKitState.Lights[0].Direction);

        // Removing the target LKIT clears active lighting and cleans up normalizedLightKits, but preserves the ID claim.
        store.RemoveLightKit(envLegacyKit);
        Assert.Null(store.ActiveLightKitState);
        Assert.Null(store.SceneLightKit);
        Assert.Empty(store.GetNormalizedLights(envLegacyKit));

        // Re-adding the target LKIT automatically restores ENV lighting.
        store.AddLightKit(envLegacyKit);
        Assert.Same(envLegacyKit, store.SceneLightKit);
        Assert.Equal(envLegacyKit.assetID, store.ActiveLightKitState.AssetID);

        // Removing ENV falls back to the standalone stack (envLegacyKit was most recently added).
        store.RemoveEnvironmentLightKit(envSource);
        Assert.Same(envLegacyKit, store.SceneLightKit);
        Assert.Equal(envLegacyKit.assetID, store.ActiveLightKitState.AssetID);

        // Removing envLegacyKit falls back to the previous standalone light kit (anotherStateKit).
        store.RemoveLightKit(envLegacyKit);
        Assert.Equal(anotherStateKit.AssetID, store.ActiveLightKitState.AssetID);
        Assert.Null(store.SceneLightKit);
    }

    [Fact]
    public void LightKitSceneStore_ZeroEnvironmentIdSuppressesLightingAcrossSubsequentAdds_AndDirectStateFallbackWorks()
    {
        var store = new LightKitSceneStore();
        var envDirectSource = new object();
        var envZeroSource = new object();

        // Direct-state SetEnvironmentLightKit(AssetLKIT) retains fallback snapshot when not registered in lightKitStates.
        var directLegacyKit = Uninitialized<AssetLKIT>(0x2201u);
        directLegacyKit.Lights =
        [
            new LightKitLight { Type = 1, ColorRed = 0.1f, ColorGreen = 0.2f, ColorBlue = 0.3f, ColorAlpha = 1f }
        ];
        store.SetEnvironmentLightKit(envDirectSource, directLegacyKit);
        Assert.Same(directLegacyKit, store.SceneLightKit);
        Assert.Equal(directLegacyKit.assetID, store.ActiveLightKitState.AssetID);
        Assert.Single(store.GetNormalizedLights(directLegacyKit));

        // Unrelated AddLightKit calls do not override direct-state ENV claim.
        var standaloneLegacy = Uninitialized<AssetLKIT>(0x2202u);
        var standaloneState = new SceneLightKitState(0x2203u, Array.Empty<SceneLightEntry>());
        store.AddLightKit(standaloneLegacy);
        store.AddLightKit(standaloneState);
        Assert.Same(directLegacyKit, store.SceneLightKit);
        Assert.Equal(directLegacyKit.assetID, store.ActiveLightKitState.AssetID);

        // An ENV claim with target ID 0 suppresses lighting even when new light kits are added afterward.
        store.SetEnvironmentLightKit(envZeroSource, 0u);
        Assert.Null(store.ActiveLightKitState);
        Assert.Null(store.SceneLightKit);

        var laterLegacy = Uninitialized<AssetLKIT>(0x2204u);
        var laterState = new SceneLightKitState(0x2205u, Array.Empty<SceneLightEntry>());
        store.AddLightKit(laterLegacy);
        store.AddLightKit(laterState);
        Assert.Null(store.ActiveLightKitState);
        Assert.Null(store.SceneLightKit);

        // Removing the zero-ID ENV restores the previous direct-state ENV claim.
        store.RemoveEnvironmentLightKit(envZeroSource);
        Assert.Same(directLegacyKit, store.SceneLightKit);
        Assert.Equal(directLegacyKit.assetID, store.ActiveLightKitState.AssetID);

        // Removing the direct-state ENV cleans up its normalized light entry and falls back to standalone stack.
        store.RemoveEnvironmentLightKit(envDirectSource);
        Assert.Empty(store.GetNormalizedLights(directLegacyKit));
        Assert.Equal(laterState.AssetID, store.ActiveLightKitState.AssetID);
    }

    [Fact]
    public void FogSceneStore_ManagesLegacyAndStateFogStack()
    {
        var store = new FogSceneStore();

        Assert.Null(store.ActiveFog);
        Assert.Null(store.ActiveFogState);

        var legacyFog = Uninitialized<AssetFOG>(0x3001u);
        legacyFog.StartDistance = 10f;
        legacyFog.EndDistance = 100f;
        store.AddFog(legacyFog);

        Assert.Same(legacyFog, store.ActiveFog);
        Assert.True(store.ActiveFogState.HasValue);
        Assert.Equal(0x3001u, store.ActiveFogState.Value.AssetID);
        Assert.Equal(10f, store.ActiveFogState.Value.StartDistance);
        Assert.Equal(100f, store.ActiveFogState.Value.EndDistance);

        // State-only (EvilHop) fog becomes active and clears legacy ActiveFog.
        var evilFog = new SceneFogState(0x3002u, new Vector4(0.1f, 0.2f, 0.3f, 1f), Vector4.One, 25f, 250f);
        store.AddFog(evilFog);

        Assert.Null(store.ActiveFog);
        Assert.Equal(evilFog, store.ActiveFogState);

        // Removing top fog restores legacyFog.
        store.RemoveFog(0x3002u);
        Assert.Same(legacyFog, store.ActiveFog);
        Assert.Equal(0x3001u, store.ActiveFogState.Value.AssetID);

        // Setting ActiveFogState to null clears ActiveFog too.
        store.ActiveFogState = null;
        Assert.Null(store.ActiveFog);
        Assert.Null(store.ActiveFogState);

        // Removing remaining fog leaves store empty.
        store.RemoveFog(legacyFog);
        Assert.Null(store.ActiveFog);
        Assert.Null(store.ActiveFogState);
    }

    [Fact]
    public void PickupTableSceneStore_HandlesUnscopedAndScopedSourcePrecedence()
    {
        var store = new PickupTableSceneStore();
        var sourceA = new object();
        var sourceB = new object();

        store.RegisterPickEntries([new PickupTableEntry(0x10u, 0x100u), new PickupTableEntry(0x20u, 0x200u)], clearExisting: true);
        Assert.True(store.ContainsPickupEntry(0x10u));
        Assert.True(store.TryGetPickupModel(0x10u, out uint model));
        Assert.Equal(0x100u, model);
        Assert.Equal(0x100u, store.PickEntriesBacking[0x10u]);

        // Scoped sources override unscoped entries and later sources override earlier sources.
        store.RegisterPickEntries(sourceA, [new PickupTableEntry(0x10u, 0xA100u), new PickupTableEntry(0x30u, 0xA300u)]);
        store.RegisterPickEntries(sourceB, [new PickupTableEntry(0x10u, 0xB100u)]);

        Assert.True(store.TryGetPickupModel(0x10u, out model));
        Assert.Equal(0xB100u, model);
        Assert.True(store.TryGetPickupModel(0x30u, out model));
        Assert.Equal(0xA300u, model);

        // Unregistering sourceB restores sourceA's value for 0x10.
        store.UnregisterPickEntries(sourceB);
        Assert.True(store.TryGetPickupModel(0x10u, out model));
        Assert.Equal(0xA100u, model);

        // Unregistering sourceA restores unscoped value for 0x10 and removes 0x30.
        store.UnregisterPickEntries(sourceA);
        Assert.True(store.TryGetPickupModel(0x10u, out model));
        Assert.Equal(0x100u, model);
        Assert.False(store.ContainsPickupEntry(0x30u));

        // SetPickEntry and ClearPickEntries update backing dictionary.
        store.SetPickEntry(0x40u, 0x400u);
        Assert.Equal(0x400u, store.PickEntriesBacking[0x40u]);

        store.ClearPickEntries();
        Assert.Empty(store.PickEntriesBacking);
        Assert.False(store.ContainsPickupEntry(0x10u));
    }

    [Fact]
    public void PickupTableSceneStore_IncrementsVersionOnMutationsAndRemainsStableOnReads()
    {
        var store = new PickupTableSceneStore();
        var sourceA = new object();

        int ver0 = store.PickupTableVersion;

        // Reads do not increment version.
        Assert.False(store.TryGetPickupModel(0x10u, out _));
        Assert.False(store.ContainsPickupEntry(0x10u));
        Assert.Equal(ver0, store.PickupTableVersion);

        // RegisterPickEntries (unscoped) bumps version and updates lock-free read snapshot.
        store.RegisterPickEntries([new PickupTableEntry(0x10u, 0x100u)], clearExisting: true);
        int ver1 = store.PickupTableVersion;
        Assert.True(ver1 > ver0);
        Assert.True(store.TryGetPickupModel(0x10u, out uint model));
        Assert.Equal(0x100u, model);
        Assert.Equal(ver1, store.PickupTableVersion);

        // RegisterPickEntries (scoped) bumps version.
        store.RegisterPickEntries(sourceA, [new PickupTableEntry(0x10u, 0x200u)]);
        int ver2 = store.PickupTableVersion;
        Assert.True(ver2 > ver1);
        Assert.True(store.TryGetPickupModel(0x10u, out model));
        Assert.Equal(0x200u, model);

        // UnregisterPickEntries (scoped) bumps version and restores unscoped entry.
        store.UnregisterPickEntries(sourceA);
        int ver3 = store.PickupTableVersion;
        Assert.True(ver3 > ver2);
        Assert.True(store.TryGetPickupModel(0x10u, out model));
        Assert.Equal(0x100u, model);

        // SetPickEntry bumps version.
        store.SetPickEntry(0x20u, 0x300u);
        int ver4 = store.PickupTableVersion;
        Assert.True(ver4 > ver3);
        Assert.True(store.TryGetPickupModel(0x20u, out model));
        Assert.Equal(0x300u, model);

        // UnregisterPickEntries (unscoped) bumps version.
        store.UnregisterPickEntries([new PickupTableEntry(0x10u, 0x100u)]);
        int ver5 = store.PickupTableVersion;
        Assert.True(ver5 > ver4);
        Assert.False(store.TryGetPickupModel(0x10u, out _));

        // ClearPickEntries bumps version and empties read snapshot.
        store.ClearPickEntries();
        int ver6 = store.PickupTableVersion;
        Assert.True(ver6 > ver5);
        Assert.False(store.TryGetPickupModel(0x20u, out _));

        // SceneStateService implements IPickupTableLookup and delegates version + reads.
        IPickupTableLookup lookup = new SceneStateService();
        int svcVer0 = lookup.PickupTableVersion;
        Assert.False(lookup.TryGetPickupModel(0x30u, out _));
        Assert.Equal(svcVer0, lookup.PickupTableVersion);
        ((SceneStateService)lookup).SetPickEntry(0x30u, 0x400u);
        Assert.True(lookup.PickupTableVersion > svcVer0);
        Assert.True(lookup.TryGetPickupModel(0x30u, out model));
        Assert.Equal(0x400u, model);
    }

    [Fact]
    public void LodTableSceneStore_HandlesUnscopedAndScopedPrecedenceAndExactUnregister()
    {
        var store = new LodTableSceneStore();
        var sourceA = new object();
        var sourceB = new object();

        Assert.Equal(SharpRenderer.DefaultLODTDistance, store.GetMaxDistance(0x5001u));

        store.SetLodMaxDistance(0x5001u, 150f);
        Assert.Equal(150f, store.GetMaxDistance(0x5001u));

        // Unregistering unscoped entry with a different distance leaves it intact.
        store.UnregisterLodEntries([new LodTableEntry(0x5001u, 999f)]);
        Assert.Equal(150f, store.GetMaxDistance(0x5001u));

        // Scoped sources override unscoped entries in registration order.
        store.RegisterLodEntries(sourceA, [new LodTableEntry(0x5001u, 250f), new LodTableEntry(0x5002u, 300f)]);
        store.RegisterLodEntries(sourceB, [new LodTableEntry(0x5001u, 400f)]);

        Assert.Equal(400f, store.GetMaxDistance(0x5001u));
        Assert.Equal(300f, store.GetMaxDistance(0x5002u));

        store.UnregisterLodEntries(sourceB);
        Assert.Equal(250f, store.GetMaxDistance(0x5001u));

        store.UnregisterLodEntries(sourceA);
        Assert.Equal(150f, store.GetMaxDistance(0x5001u));
        Assert.Equal(SharpRenderer.DefaultLODTDistance, store.GetMaxDistance(0x5002u));

        // Unregistering unscoped entry with matching distance removes it.
        store.UnregisterLodEntries([new LodTableEntry(0x5001u, 150f)]);
        Assert.Equal(SharpRenderer.DefaultLODTDistance, store.GetMaxDistance(0x5001u));

        store.SetLodMaxDistance(0x5003u, 50f);
        store.ClearLodEntries();
        Assert.Equal(SharpRenderer.DefaultLODTDistance, store.GetMaxDistance(0x5003u));
    }

    [Fact]
    public void PiptDiffSceneStore_ComputesApplyAndResetDiffsAcrossSources()
    {
        var store = new PiptDiffSceneStore();
        var sourceA = new object();
        var sourceB = new object();

        PiptStateDiff diffA = store.RegisterPiptEntries(
            sourceA,
            new Dictionary<uint, List<PipeInfo>>
            {
                [0x6001u] = [CreatePipeInfo(0x6001u, BlendFactorType.SourceAlpha, BlendFactorType.InverseSourceAlpha)],
                [0x6002u] = [CreatePipeInfo(0x6002u, BlendFactorType.One, BlendFactorType.One)],
            });

        Assert.Equal(2, diffA.ApplyModelEntries.Count);
        Assert.Empty(diffA.ResetModelIds);

        // Source B overrides model 0x6002.
        PiptStateDiff diffB = store.RegisterPiptEntries(
            sourceB,
            new Dictionary<uint, List<PipeInfo>>
            {
                [0x6002u] = [CreatePipeInfo(0x6002u, BlendFactorType.DestinationColor, BlendFactorType.Zero)],
            });

        Assert.Single(diffB.ApplyModelEntries);
        Assert.Equal(BlendFactorType.DestinationColor, Assert.Single(diffB.ApplyModelEntries[0x6002u]).SourceBlend);
        Assert.Empty(diffB.ResetModelIds);

        // Updating source A to drop 0x6001 resets 0x6001 while keeping source B's override for 0x6002.
        PiptStateDiff diffAUpdate = store.RegisterPiptEntries(
            sourceA,
            new Dictionary<uint, List<PipeInfo>>
            {
                [0x6002u] = [CreatePipeInfo(0x6002u, BlendFactorType.One, BlendFactorType.One)],
            });

        Assert.Equal([0x6001u], diffAUpdate.ResetModelIds);
        Assert.Equal(BlendFactorType.DestinationColor, Assert.Single(diffAUpdate.ApplyModelEntries[0x6002u]).SourceBlend);
        Assert.False(store.TryGetEffectivePiptEntries(0x6001u, out _));

        // Unregistering source B restores source A's entry for 0x6002.
        PiptStateDiff diffBUnregister = store.UnregisterPiptEntries(sourceB);
        Assert.Empty(diffBUnregister.ResetModelIds);
        Assert.Equal(BlendFactorType.One, Assert.Single(diffBUnregister.ApplyModelEntries[0x6002u]).SourceBlend);

        Assert.True(store.TryGetEffectivePiptEntries(0x6002u, out IReadOnlyList<PipeInfo> effective));
        Assert.Equal(BlendFactorType.One, Assert.Single(effective).SourceBlend);

        // Unregistering source A resets 0x6002 completely.
        PiptStateDiff diffAUnregister = store.UnregisterPiptEntries(sourceA);
        Assert.Empty(diffAUnregister.ApplyModelEntries);
        Assert.Equal([0x6002u], diffAUnregister.ResetModelIds);
        Assert.False(store.TryGetEffectivePiptEntries(0x6002u, out _));

        // Null/unknown source unregistration returns Empty diff.
        Assert.Equal(PiptStateDiff.Empty, store.UnregisterPiptEntries(null));
        Assert.Equal(PiptStateDiff.Empty, store.UnregisterPiptEntries(new object()));
    }
}
