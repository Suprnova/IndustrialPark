using IndustrialPark;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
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
    public void LightKitSceneStore_ManagesStateAndEnvironmentPrecedence()
    {
        var store = new LightKitSceneStore();

        Assert.Null(store.ActiveLightKitState);

        var kit1 = new SceneLightKitState(0x1001u, Array.Empty<SceneLightEntry>());
        store.AddLightKit(kit1);
        Assert.NotNull(store.ActiveLightKitState);
        Assert.Equal(0x1001u, store.ActiveLightKitState.AssetID);

        // Second (EvilHop) light kit normalizes light directions and becomes active.
        var evilState = new SceneLightKitState(
            0x1002u,
            [
                new SceneLightEntry(2, 1f, 0.5f, 0.25f, 1f, new Vector3(3f, 4f, 0f)),
                new SceneLightEntry(2, 1f, 1f, 1f, 1f, new Vector3(float.NaN, 0f, 0f)),
            ]);
        store.AddLightKit(evilState);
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

        // Removing 0x1002 falls back to kit1.
        store.RemoveLightKit(0x1002u);
        Assert.Equal(0x1001u, store.ActiveLightKitState.AssetID);

        // ClearActiveLightKit clears active references.
        store.ClearActiveLightKit();
        Assert.Null(store.ActiveLightKitState);

        // Null guards do not throw.
        store.AddLightKit(null);
        store.RemoveEnvironmentLightKit(null);
    }

    [Fact]
    public void LightKitSceneStore_AddLightKitAfterEnvironmentClaim_PreservesEnvironmentPrecedenceAndResolvesLive()
    {
        var store = new LightKitSceneStore();
        var envSource = new object();

        var envKit = new SceneLightKitState(
            0x2101u,
            [new SceneLightEntry(1, 0.25f, 0.5f, 0.75f, 1f, Vector3.Zero)]);
        var unrelatedKit = new SceneLightKitState(0x2102u, Array.Empty<SceneLightEntry>());
        var unrelatedStateKit = new SceneLightKitState(
            0x2103u,
            [new SceneLightEntry(1, 0.9f, 0.8f, 0.7f, 1f, Vector3.Zero)]);

        // Register ID-based ENV claim before target LKIT is loaded (late-loaded target LKIT).
        store.SetEnvironmentLightKit(envSource, envKit.AssetID);
        Assert.Null(store.ActiveLightKitState);

        // Adding unrelated light kits after ENV claim does not override ENV precedence.
        store.AddLightKit(unrelatedKit);
        Assert.Null(store.ActiveLightKitState);

        store.AddLightKit(unrelatedStateKit);
        Assert.Null(store.ActiveLightKitState);

        // Late-loading the target LKIT activates ENV lighting automatically.
        store.AddLightKit(envKit);
        Assert.NotNull(store.ActiveLightKitState);
        Assert.Equal(envKit.AssetID, store.ActiveLightKitState.AssetID);

        // Adding additional unrelated light kits after target LKIT is active keeps ENV in control.
        var anotherKit = new SceneLightKitState(0x2104u, Array.Empty<SceneLightEntry>());
        var anotherStateKit = new SceneLightKitState(0x2105u, Array.Empty<SceneLightEntry>());
        store.AddLightKit(anotherKit);
        store.AddLightKit(anotherStateKit);
        Assert.Equal(envKit.AssetID, store.ActiveLightKitState.AssetID);

        // Updating the target ID with a new SceneLightKitState updates active lighting live while keeping ENV precedence.
        var updatedTargetState = new SceneLightKitState(
            envKit.AssetID,
            [new SceneLightEntry(2, 0.4f, 0.6f, 0.8f, 1f, new Vector3(0f, 3f, 4f))]);
        store.AddLightKit(updatedTargetState);
        Assert.Equal(envKit.AssetID, store.ActiveLightKitState.AssetID);
        Assert.Equal(new Vector3(0f, 0.6f, 0.8f), store.ActiveLightKitState.Lights[0].Direction);

        // Removing the target LKIT clears active lighting, but preserves the ID claim.
        store.RemoveLightKit(envKit.AssetID);
        Assert.Null(store.ActiveLightKitState);

        // Re-adding the target LKIT automatically restores ENV lighting.
        store.AddLightKit(envKit);
        Assert.Equal(envKit.AssetID, store.ActiveLightKitState.AssetID);

        // Removing ENV falls back to the standalone stack (envKit was most recently added).
        store.RemoveEnvironmentLightKit(envSource);
        Assert.Equal(envKit.AssetID, store.ActiveLightKitState.AssetID);

        // Removing envKit falls back to the previous standalone light kit (anotherStateKit).
        store.RemoveLightKit(envKit.AssetID);
        Assert.Equal(anotherStateKit.AssetID, store.ActiveLightKitState.AssetID);
    }

    [Fact]
    public void LightKitSceneStore_ZeroEnvironmentIdSuppressesLightingAcrossSubsequentAdds_AndDirectStateFallbackWorks()
    {
        var store = new LightKitSceneStore();
        var envDirectSource = new object();
        var envZeroSource = new object();

        // Direct-state SetEnvironmentLightKit retains fallback snapshot when not registered in lightKitStates.
        var directKit = new SceneLightKitState(
            0x2201u,
            [new SceneLightEntry(1, 0.1f, 0.2f, 0.3f, 1f, Vector3.Zero)]);
        store.SetEnvironmentLightKit(envDirectSource, directKit);
        Assert.Equal(directKit.AssetID, store.ActiveLightKitState.AssetID);

        // Unrelated AddLightKit calls do not override direct-state ENV claim.
        var standaloneKit = new SceneLightKitState(0x2202u, Array.Empty<SceneLightEntry>());
        var standaloneState = new SceneLightKitState(0x2203u, Array.Empty<SceneLightEntry>());
        store.AddLightKit(standaloneKit);
        store.AddLightKit(standaloneState);
        Assert.Equal(directKit.AssetID, store.ActiveLightKitState.AssetID);

        // An ENV claim with target ID 0 suppresses lighting even when new light kits are added afterward.
        store.SetEnvironmentLightKit(envZeroSource, 0u);
        Assert.Null(store.ActiveLightKitState);

        var laterKit = new SceneLightKitState(0x2204u, Array.Empty<SceneLightEntry>());
        var laterState = new SceneLightKitState(0x2205u, Array.Empty<SceneLightEntry>());
        store.AddLightKit(laterKit);
        store.AddLightKit(laterState);
        Assert.Null(store.ActiveLightKitState);

        // Removing the zero-ID ENV restores the previous direct-state ENV claim.
        store.RemoveEnvironmentLightKit(envZeroSource);
        Assert.Equal(directKit.AssetID, store.ActiveLightKitState.AssetID);

        // Removing the direct-state ENV falls back to standalone stack.
        store.RemoveEnvironmentLightKit(envDirectSource);
        Assert.Equal(laterState.AssetID, store.ActiveLightKitState.AssetID);
    }

    [Fact]
    public void LightKitSceneStore_HandlesNullLightsArrayAndCompactedEvilHopLightKitStates()
    {
        var store = new LightKitSceneStore();
        var envSource = new object();

        // Direct SceneLightKitState with null Lights normalizes safely to empty array
        var nullLightsState = new SceneLightKitState(0x2301u, null);
        store.AddLightKit(nullLightsState);
        Assert.NotNull(store.ActiveLightKitState);
        Assert.Equal(0x2301u, store.ActiveLightKitState.AssetID);
        Assert.Empty(store.ActiveLightKitState.Lights);

        // Environment light kit update with compacted EvilHop state (null entries at start, middle, end)
        var mixedLkit = new EvilHop.Assets.LightKitAsset
        {
            Id = new EvilHop.Common.AssetId(0x2302u),
            Name = "ENV_MIXED_NULL_LKIT"
        };
        mixedLkit.Lights.Add(null);
        mixedLkit.Lights.Add(new EvilHop.Assets.LightKitAsset.Light
        {
            Type = EvilHop.Assets.LightKitAsset.Light.Shape.Ambient,
            Color = new EvilHop.Primitives.Rgba(0.1f, 0.2f, 0.3f, 1f),
            At = System.Numerics.Vector3.Zero
        });
        mixedLkit.Lights.Add(null);
        mixedLkit.Lights.Add(new EvilHop.Assets.LightKitAsset.Light
        {
            Type = EvilHop.Assets.LightKitAsset.Light.Shape.Directional,
            Color = new EvilHop.Primitives.Rgba(0.9f, 0.8f, 0.7f, 1f),
            At = new System.Numerics.Vector3(3f, 4f, 0f)
        });
        mixedLkit.Lights.Add(null);

        SceneLightKitState envState = EvilHopLkitSceneDescriptor.CreateState(0x2302u, mixedLkit);
        store.SetEnvironmentLightKit(envSource, envState);

        Assert.NotNull(store.ActiveLightKitState);
        Assert.Equal(0x2302u, store.ActiveLightKitState.AssetID);
        Assert.Equal(2, store.ActiveLightKitState.Lights.Length);
        Assert.Equal(1, store.ActiveLightKitState.Lights[0].Type);
        Assert.Equal(2, store.ActiveLightKitState.Lights[1].Type);
        Assert.Equal(new Vector3(0.6f, 0.8f, 0f), store.ActiveLightKitState.Lights[1].Direction);

        // Updating environment light kit with an all-null EvilHop light kit compacts to empty safely
        var allNullLkit = new EvilHop.Assets.LightKitAsset
        {
            Id = new EvilHop.Common.AssetId(0x2303u),
            Name = "ENV_ALL_NULL_LKIT"
        };
        allNullLkit.Lights.Add(null);
        allNullLkit.Lights.Add(null);

        store.SetEnvironmentLightKit(envSource, EvilHopLkitSceneDescriptor.CreateState(0x2303u, allNullLkit));
        Assert.NotNull(store.ActiveLightKitState);
        Assert.Equal(0x2303u, store.ActiveLightKitState.AssetID);
        Assert.Empty(store.ActiveLightKitState.Lights);

        store.RemoveEnvironmentLightKit(envSource);
        Assert.Equal(0x2301u, store.ActiveLightKitState.AssetID);
    }

    [Fact]
    public void FogSceneStore_ManagesSceneFogStateStack()
    {
        var store = new FogSceneStore();

        Assert.Null(store.ActiveFogState);

        var firstFog = new SceneFogState(0x3001u, Vector4.Zero, Vector4.Zero, 10f, 100f);
        store.AddFog(firstFog);

        Assert.True(store.ActiveFogState.HasValue);
        Assert.Equal(firstFog, store.ActiveFogState.Value);
        Assert.Equal(0x3001u, store.ActiveFogState.Value.AssetID);
        Assert.Equal(10f, store.ActiveFogState.Value.StartDistance);
        Assert.Equal(100f, store.ActiveFogState.Value.EndDistance);

        // Second fog becomes active.
        var evilFog = new SceneFogState(0x3002u, new Vector4(0.1f, 0.2f, 0.3f, 1f), Vector4.One, 25f, 250f);
        store.AddFog(evilFog);

        Assert.Equal(evilFog, store.ActiveFogState);

        // Removing top fog restores firstFog.
        store.RemoveFog(0x3002u);
        Assert.Equal(firstFog, store.ActiveFogState);

        // Setting ActiveFogState to null clears active fog.
        store.ActiveFogState = null;
        Assert.Null(store.ActiveFogState);

        // Removing remaining fog leaves store empty.
        store.RemoveFog(firstFog.AssetID);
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

    private sealed class StubFogRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
        public SceneFogState? ActiveFogState { get; set; }

        public SharpMesh Cone { get; set; }
        public SharpMesh Pyramid { get; set; }
        public SharpMesh Torus { get; set; }
        public SharpMesh Cube { get; set; }
        public List<Vector3> ConeVertices { get; set; }
        public List<Triangle> ConeTriangles { get; set; }
        public List<Vector3> PyramidVertices { get; set; }
        public List<Triangle> PyramidTriangles { get; set; }
        public List<Vector3> TorusVertices { get; set; }
        public List<Triangle> TorusTriangles { get; set; }
        public List<Vector3> CubeVertices { get; set; }
        public List<Triangle> CubeTriangles { get; set; }

        public void CalculateTransformation(IRenderableAsset asset) { }
        public void SetupAsset(ISetupableAsset asset) { }
    }

    [Fact]
    public void FogSceneStore_ActiveFogStateReplacement_UpdatesAndClearsActiveState()
    {
        var store = new FogSceneStore();
        var initial = new SceneFogState(0x3101u, Vector4.Zero, Vector4.Zero, 15f, 150f);

        store.ActiveFogState = initial;
        Assert.Equal(initial, store.ActiveFogState);

        var sameIdUpdated = new SceneFogState(
            0x3101u,
            new Vector4(0.2f, 0.3f, 0.4f, 1f),
            new Vector4(0.5f, 0.6f, 0.7f, 1f),
            30f,
            300f);
        store.ActiveFogState = sameIdUpdated;
        Assert.Equal(sameIdUpdated, store.ActiveFogState);

        var differentIdState = new SceneFogState(
            0x3102u,
            new Vector4(0.8f, 0.1f, 0.2f, 1f),
            new Vector4(0.1f, 0.2f, 0.9f, 1f),
            50f,
            500f);
        store.ActiveFogState = differentIdState;
        Assert.Equal(differentIdState, store.ActiveFogState);

        store.ActiveFogState = null;
        Assert.Null(store.ActiveFogState);
    }

    [Fact]
    public void LightKitSceneStore_ActiveLightKitStateReplacement_UpdatesAndClearsState()
    {
        var store = new LightKitSceneStore();
        var initial = new SceneLightKitState(
            0x2301u,
            [new SceneLightEntry(1, 0.2f, 0.4f, 0.6f, 1f, Vector3.Zero)]);

        store.ActiveLightKitState = initial;
        Assert.Same(initial, store.ActiveLightKitState);
        Assert.Equal(0x2301u, store.ActiveLightKitState.AssetID);

        var sameIdUpdated = new SceneLightKitState(
            0x2301u,
            [new SceneLightEntry(2, 0.9f, 0.8f, 0.7f, 1f, new Vector3(0f, 1f, 0f))]);
        store.ActiveLightKitState = sameIdUpdated;
        Assert.Same(sameIdUpdated, store.ActiveLightKitState);

        var differentIdState = new SceneLightKitState(
            0x2302u,
            [new SceneLightEntry(1, 0.3f, 0.3f, 0.3f, 1f, Vector3.Zero)]);
        store.ActiveLightKitState = differentIdState;
        Assert.Same(differentIdState, store.ActiveLightKitState);

        store.ActiveLightKitState = null;
        Assert.Null(store.ActiveLightKitState);
    }

    [Fact]
    public void AssetRenderer_SyncRenderContextFog_PropagatesActiveFogStateAndPreviewTransitions()
    {
        var renderContext = new StubFogRenderContext();
        using var renderer = new AssetRenderer(renderContext);

        var initialFog = new SceneFogState(0x3201u, Vector4.Zero, Vector4.Zero, 10f, 100f);

        renderer.AddToRenderableFOGs(initialFog);
        Assert.Equal(initialFog, renderContext.ActiveFogState);

        var sameIdState = new SceneFogState(
            0x3201u,
            new Vector4(0.1f, 0.2f, 0.3f, 1f),
            new Vector4(0.4f, 0.5f, 0.6f, 1f),
            20f,
            200f);
        renderer.SceneState.ActiveFogState = sameIdState;

        var previewFog = new SceneFogState(
            0x32FFu,
            new Vector4(1f, 0f, 0f, 1f),
            new Vector4(0f, 1f, 0f, 1f),
            1f,
            2f);
        renderContext.ActiveFogState = previewFog;
        renderer.ClearPreviewedFog(previewFog.AssetID);

        Assert.Equal(sameIdState, renderContext.ActiveFogState);

        var replacementFog = new SceneFogState(
            0x3202u,
            new Vector4(0.5f, 0.4f, 0.3f, 1f),
            new Vector4(0.2f, 0.1f, 0.0f, 1f),
            40f,
            400f);
        renderer.SceneState.ActiveFogState = replacementFog;

        renderContext.ActiveFogState = previewFog;
        renderer.ClearPreviewedFog(previewFog.AssetID);

        Assert.Equal(replacementFog, renderContext.ActiveFogState);

        renderer.SceneState.ActiveFogState = null;
        renderContext.ActiveFogState = previewFog;
        renderer.ClearPreviewedFog(previewFog.AssetID);

        Assert.Null(renderContext.ActiveFogState);
    }

    [Fact]
    public async Task FogSceneStore_ConcurrentReadsAndWrites_PreserveValidStateInvariants()
    {
        var service = new SceneStateService();

        var stateA = new SceneFogState(0x4101u, Vector4.Zero, Vector4.Zero, 11f, 111f);
        var stateB = new SceneFogState(0x4102u, Vector4.Zero, Vector4.Zero, 22f, 222f);
        var stateC = new SceneFogState(
            0x4103u,
            new Vector4(0.11f, 0.22f, 0.33f, 1f),
            new Vector4(0.44f, 0.55f, 0.66f, 1f),
            33f,
            333f);
        var stateD = new SceneFogState(
            0x4104u,
            new Vector4(0.77f, 0.88f, 0.99f, 1f),
            new Vector4(0.12f, 0.34f, 0.56f, 1f),
            44f,
            444f);

        var validStates = new HashSet<SceneFogState> { stateA, stateB, stateC, stateD };

        using var cts = new CancellationTokenSource();
        CancellationToken testToken = TestContext.Current.CancellationToken;
        const int writerIterations = 5000;

        Task writer1 = Task.Run(() =>
        {
            for (int i = 0; i < writerIterations; i++)
            {
                service.AddFog(stateA);
                service.ActiveFogState = stateC;
                service.AddFog(stateD);
                service.RemoveFog(stateD.AssetID);
            }
        }, testToken);

        Task writer2 = Task.Run(() =>
        {
            for (int i = 0; i < writerIterations; i++)
            {
                service.ActiveFogState = stateB;
                service.ActiveFogState = stateD;
                service.ActiveFogState = null;
                service.RemoveFog(stateA.AssetID);
            }
        }, testToken);

        Task[] readers = new Task[2];
        for (int r = 0; r < readers.Length; r++)
        {
            readers[r] = Task.Run(() =>
            {
                while (!cts.IsCancellationRequested && !testToken.IsCancellationRequested)
                {
                    SceneFogState? directState = service.ActiveFogState;
                    if (directState.HasValue)
                        Assert.Contains(directState.Value, validStates);
                }
            }, testToken);
        }

        await Task.WhenAll(writer1, writer2);
        cts.Cancel();
        await Task.WhenAll(readers);
    }

    [Fact]
    public async Task LightKitSceneStore_ConcurrentReadsAndWrites_RemainConsistent()
    {
        var store = new LightKitSceneStore();
        var envSource = new object();

        var stateA = new SceneLightKitState(
            0x4201u,
            [new SceneLightEntry(1, 0.25f, 0.5f, 0.75f, 1f, Vector3.Zero)]);
        var stateB = new SceneLightKitState(
            0x4202u,
            [new SceneLightEntry(2, 0.5f, 0.25f, 0.1f, 1f, Vector3.Zero)]);
        var stateC = new SceneLightKitState(
            0x4203u,
            [new SceneLightEntry(2, 0.9f, 0.8f, 0.7f, 1f, new Vector3(0f, 1f, 0f))]);
        var stateD = new SceneLightKitState(
            0x4204u,
            [new SceneLightEntry(1, 0.4f, 0.5f, 0.6f, 1f, Vector3.Zero)]);

        var validIds = new HashSet<uint> { 0x4201u, 0x4202u, 0x4203u, 0x4204u };

        using var cts = new CancellationTokenSource();
        CancellationToken testToken = TestContext.Current.CancellationToken;
        const int writerIterations = 3000;

        Task writer1 = Task.Run(() =>
        {
            for (int i = 0; i < writerIterations; i++)
            {
                store.AddLightKit(stateA);
                store.ActiveLightKitState = stateC;
                store.SetEnvironmentLightKit(envSource, stateD);
                store.RemoveEnvironmentLightKit(envSource);
            }
        }, testToken);

        Task writer2 = Task.Run(() =>
        {
            for (int i = 0; i < writerIterations; i++)
            {
                store.ActiveLightKitState = stateB;
                store.ActiveLightKitState = stateD;
                store.ActiveLightKitState = null;
                store.ClearActiveLightKit();
                store.RemoveLightKit(stateA.AssetID);
            }
        }, testToken);

        Task[] readers = new Task[2];
        for (int r = 0; r < readers.Length; r++)
        {
            readers[r] = Task.Run(() =>
            {
                while (!cts.IsCancellationRequested && !testToken.IsCancellationRequested)
                {
                    SceneLightKitState state = store.ActiveLightKitState;
                    if (state != null)
                    {
                        Assert.Contains(state.AssetID, validIds);
                        Assert.NotNull(state.Lights);
                    }
                }
            }, testToken);
        }

        await Task.WhenAll(writer1, writer2);
        cts.Cancel();
        await Task.WhenAll(readers);
    }
}
