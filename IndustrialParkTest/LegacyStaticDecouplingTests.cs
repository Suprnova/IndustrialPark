using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

[Collection("SceneStateDefault")]
public class LegacyStaticDecouplingTests
{
    [Fact]
    public void SceneStateService_PickupTypeEntries_SupportsMultiSourceReplacementRemovalAndUnscopedMutation()
    {
        var service = new SceneStateService();
        var sourceA = new object();
        var sourceB = new object();

        var entryA1 = new PickupTypeRenderEntry(0x1001u, 0x2001u, 0x3001u, 1f, 0.5f, 0.25f);
        var entrySharedA = new PickupTypeRenderEntry(0x1002u, 0x2002u, 0x3002u, 0.1f, 0.2f, 0.3f);
        var entrySharedB = new PickupTypeRenderEntry(0x1002u, 0x4002u, 0x5002u, 0.9f, 0.8f, 0.7f);
        var entryB2 = new PickupTypeRenderEntry(0x1003u, 0x4003u, 0u, 0f, 1f, 0f);

        Assert.False(service.TryGetPickupType(0x1001u, out _));
        Assert.False(service.ContainsPickupTypeEntry(0x1001u));

        // Register sourceA
        service.RegisterPickupTypeEntries(sourceA, [entryA1, entrySharedA]);
        Assert.True(service.TryGetPickupType(0x1001u, out var resolvedA1));
        Assert.Equal(entryA1, resolvedA1);
        Assert.True(service.TryGetPickupType(0x1002u, out var resolvedShared));
        Assert.Equal(entrySharedA, resolvedShared);

        // Register sourceB overriding shared hash 0x1002
        service.RegisterPickupTypeEntries(sourceB, [entrySharedB, entryB2]);
        Assert.True(service.TryGetPickupType(0x1002u, out resolvedShared));
        Assert.Equal(entrySharedB, resolvedShared);
        Assert.True(service.TryGetPickupType(0x1003u, out var resolvedB2));
        Assert.Equal(entryB2, resolvedB2);

        // Replacing sourceB with a different set removes old sourceB hashes and restores sourceA for 0x1002
        var entryB3 = new PickupTypeRenderEntry(0x1004u, 0x4004u, 0u, 0f, 0f, 1f);
        service.RegisterPickupTypeEntries(sourceB, [entryB3]);
        Assert.False(service.ContainsPickupTypeEntry(0x1003u));
        Assert.True(service.TryGetPickupType(0x1004u, out var resolvedB3));
        Assert.Equal(entryB3, resolvedB3);
        Assert.True(service.TryGetPickupType(0x1002u, out resolvedShared));
        Assert.Equal(entrySharedA, resolvedShared);

        // Removing sourceA removes its entries without disturbing sourceB
        service.UnregisterPickupTypeEntries(sourceA);
        Assert.False(service.ContainsPickupTypeEntry(0x1001u));
        Assert.False(service.ContainsPickupTypeEntry(0x1002u));
        Assert.True(service.ContainsPickupTypeEntry(0x1004u));

        // Unscoped SetPickupTypeEntry and UnregisterPickupTypeEntries
        var unscopedEntry = new PickupTypeRenderEntry(0x1005u, 0x6005u, 0x7005u, 0.25f, 0.5f, 0.75f);
        service.SetPickupTypeEntry(unscopedEntry);
        Assert.True(service.TryGetPickupType(0x1005u, out var resolvedUnscoped));
        Assert.Equal(unscopedEntry, resolvedUnscoped);

        service.UnregisterPickupTypeEntries([unscopedEntry]);
        Assert.False(service.ContainsPickupTypeEntry(0x1005u));

        // ClearPickupTypeEntries clears both scoped and unscoped entries
        service.SetPickupTypeEntry(unscopedEntry);
        service.ClearPickupTypeEntries();
        Assert.False(service.ContainsPickupTypeEntry(0x1004u));
        Assert.False(service.ContainsPickupTypeEntry(0x1005u));

        // Null guards
        Assert.Throws<ArgumentNullException>(() => service.RegisterPickupTypeEntries((object)null, [entryA1]));
        service.UnregisterPickupTypeEntries((object)null);
        service.UnregisterPickupTypeEntries((IEnumerable<PickupTypeRenderEntry>)null);
    }

    [Fact]
    public void ArchiveSubscriber_EvilHopPickupTypesAsset_UpdatesSceneStateRenderAdapterAndDisplayMetadataWithoutTouchingLegacyStatic()
    {
        const uint initialHash = 0x7E010001u;
        const uint initialModel = 0x7E020001u;
        const uint initialPulse = 0x7E030001u;
        const uint updatedHash = 0x7E010002u;
        const uint updatedModel = 0x7E020002u;
        const uint updatedPulse = 0x7E030002u;

        var archive = new Archive(
            Platform.GameCube,
            GameVersion.Incredibles,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: true,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);

        var tpik = new PickupTypesAsset
        {
            Id = new AssetId(0x7E000010u),
            Name = "TEST_EVILHOP_TPIK"
        };
        tpik.Entries.Add(new PickupTypesAsset.Entry
        {
            TypeHash = new AssetId(initialHash),
            ModelId = new AssetId(initialModel),
            PulseModelId = new AssetId(initialPulse)
        });
        var tpikHost = AssetHost.FromEvilHop(tpik, GameVersion.Incredibles, Platform.GameCube);

        var inPickup = new INPickupDynamicAsset
        {
            Id = new AssetId(0x7E000011u),
            Name = "TEST_IN_PICKUP"
        };
        inPickup.Physical.TypeHash = initialHash;
        var inPickupHost = AssetHost.FromEvilHop(inPickup, GameVersion.Incredibles, Platform.GameCube);
        var renderAdapter = new EvilHopInPickupDynaRenderAdapter(inPickupHost, inPickup);

        static string FormatId(uint id) => $"[0x{id:X8}]";

        try
        {
            archive.AddNewAssetHost(tpikHost, 0);

            // Registered in SceneStateService.Default without writing AssetTPIK.tpikEntries
            Assert.True(SceneStateService.Default.TryGetPickupType(initialHash, out var entry));
            Assert.Equal(initialModel, entry.ModelAssetId);
            Assert.Equal(initialPulse, entry.PulseModelAssetId);
            Assert.False(AssetTPIK.tpikEntries.ContainsKey(initialHash));

            // Render adapter and display metadata both resolve through SceneStateService.Default
            var referencedModels = new List<uint>();
            renderAdapter.CollectReferencedModelIds(null, referencedModels);
            Assert.Equal([initialModel, initialPulse], referencedModels);
            Assert.Equal($"game_object:IN_pickup [0x{initialModel:X8}]", AssetHostDisplayMetadata.FormatInfo(inPickupHost, FormatId));

            // Editing PickupTypesAsset replaces entries in SceneStateService.Default
            tpik.Entries.Clear();
            tpik.Entries.Add(new PickupTypesAsset.Entry
            {
                TypeHash = new AssetId(updatedHash),
                ModelId = new AssetId(updatedModel),
                PulseModelId = new AssetId(updatedPulse)
            });
            tpikHost.NotifyAssetChanged(hard: false);

            Assert.False(SceneStateService.Default.TryGetPickupType(initialHash, out _));
            Assert.True(SceneStateService.Default.TryGetPickupType(updatedHash, out var updatedEntry));
            Assert.Equal(updatedModel, updatedEntry.ModelAssetId);
            Assert.Equal(updatedPulse, updatedEntry.PulseModelAssetId);
            Assert.False(AssetTPIK.tpikEntries.ContainsKey(updatedHash));

            // Fallback when initialHash was removed, resolved when TypeHash switches to updatedHash
            Assert.Equal($"game_object:IN_pickup [0x{initialHash:X8}]", AssetHostDisplayMetadata.FormatInfo(inPickupHost, FormatId));
            inPickup.Physical.TypeHash = updatedHash;
            Assert.Equal($"game_object:IN_pickup [0x{updatedModel:X8}]", AssetHostDisplayMetadata.FormatInfo(inPickupHost, FormatId));

            referencedModels.Clear();
            renderAdapter.CollectReferencedModelIds(null, referencedModels);
            Assert.Equal([updatedModel, updatedPulse], referencedModels);
        }
        finally
        {
            archive.RemoveAsset(tpikHost.AssetID);
        }

        // Unregistered on removal
        Assert.False(SceneStateService.Default.TryGetPickupType(initialHash, out _));
        Assert.False(SceneStateService.Default.TryGetPickupType(updatedHash, out _));
        Assert.Equal($"game_object:IN_pickup [0x{updatedHash:X8}]", AssetHostDisplayMetadata.FormatInfo(inPickupHost, FormatId));
    }

    [Fact]
    public void DrawMovePointsAsPoints_ControlsEvilHopMovePointRenderAndTransformAdapters_AndForwardsLegacyProperty()
    {
        bool previous = SceneStateService.Default.DrawMovePointsAsPoints;
        try
        {
            var mvpt = new MovePointAsset
            {
                Id = new AssetId(0x7E100001u),
                Name = "TEST_MVPT",
                ArenaRadius = 5f
            };
            var host = AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube);
            var renderAdapter = new EvilHopMvptRenderAdapter(host, mvpt);
            var transformAdapter = new EvilHopMovePointTransformAdapter(host, mvpt);

            SceneStateService.Default.DrawMovePointsAsPoints = false;
            Assert.False(AssetMVPT.DrawAllAsPoints);
            Assert.True(renderAdapter.IsWidget);
            Assert.True(transformAdapter.CanScale);
            Assert.Equal(new Vector3(5f), transformAdapter.Scale);

            SceneStateService.Default.DrawMovePointsAsPoints = true;
            Assert.True(AssetMVPT.DrawAllAsPoints);
            Assert.False(renderAdapter.IsWidget);
            Assert.False(transformAdapter.CanScale);
            Assert.Equal(Vector3.One, transformAdapter.Scale);

            // Legacy forwarding shim writes through to SceneStateService.Default
            AssetMVPT.DrawAllAsPoints = false;
            Assert.False(SceneStateService.Default.DrawMovePointsAsPoints);
            Assert.True(renderAdapter.IsWidget);
            Assert.True(transformAdapter.CanScale);
        }
        finally
        {
            SceneStateService.Default.DrawMovePointsAsPoints = previous;
        }
    }

    [Theory]
    [InlineData(GameVersion.BFBB, AssetTemplate.Shiny_Red)]
    [InlineData(GameVersion.BFBB, AssetTemplate.Shiny_Purple)]
    [InlineData(GameVersion.TSSM, AssetTemplate.Manliness_Red)]
    [InlineData(GameVersion.TSSM, AssetTemplate.Manliness_Blue)]
    [InlineData(GameVersion.N100F, AssetTemplate.Scooby_Snack)]
    [InlineData(GameVersion.N100F, AssetTemplate.Snack_Box)]
    public void AssetFactory_PersistentShinies_ControlsPickupTemplatePersistence_AndForwardsLegacyProperty(
        GameVersion game,
        AssetTemplate template)
    {
        bool previous = AssetFactory.PersistentShinies;
        try
        {
            AssetFactory.PersistentShinies = true;
            Assert.True(AssetPKUP.persistentShinies);

            List<AssetHost> persistentHosts = AssetFactory.GenerateTemplateHosts(
                game,
                Platform.GameCube,
                _ => false,
                template,
                position: Vector3.Zero);
            var persistentPickup = Assert.IsType<PickupAsset>(persistentHosts.Single().EvilHopAsset);
            Assert.True(persistentPickup.Physical.BaseFlags.HasFlag(BaseAssetFlags.Persistent));

            AssetFactory.PersistentShinies = false;
            Assert.False(AssetPKUP.persistentShinies);

            List<AssetHost> nonPersistentHosts = AssetFactory.GenerateTemplateHosts(
                game,
                Platform.GameCube,
                _ => false,
                template,
                position: Vector3.Zero);
            var nonPersistentPickup = Assert.IsType<PickupAsset>(nonPersistentHosts.Single().EvilHopAsset);
            Assert.False(nonPersistentPickup.Physical.BaseFlags.HasFlag(BaseAssetFlags.Persistent));

            // Legacy forwarding shim writes through to AssetFactory.PersistentShinies
            AssetPKUP.persistentShinies = true;
            Assert.True(AssetFactory.PersistentShinies);
        }
        finally
        {
            AssetFactory.PersistentShinies = previous;
        }
    }

    [Fact]
    public void LegacyAssetTPIK_RegisterGlobalEntriesAndDispose_SyncSceneStateServiceDefault()
    {
        const uint legacyHash = 0x7E200001u;
        const uint legacyModel = 0x7E200002u;
        const uint legacyPulse = 0x7E200003u;

        var legacyTpik = new AssetTPIK("LEGACY_TPIK")
        {
            Entries =
            [
                new EntryTPIK
                {
                    PickupHash = legacyHash,
                    Model = legacyModel,
                    PulseModel = legacyPulse,
                    ColorRed = 0.2f,
                    ColorGreen = 0.4f,
                    ColorBlue = 0.6f
                }
            ]
        };

        try
        {
            legacyTpik.RegisterGlobalEntries();

            Assert.True(SceneStateService.Default.TryGetPickupType(legacyHash, out var entry));
            Assert.Equal(legacyModel, entry.ModelAssetId);
            Assert.Equal(legacyPulse, entry.PulseModelAssetId);
            Assert.Equal(0.2f, entry.ColorRed);
            Assert.Equal(0.4f, entry.ColorGreen);
            Assert.Equal(0.6f, entry.ColorBlue);
            Assert.True(AssetTPIK.tpikEntries.ContainsKey(legacyHash));
        }
        finally
        {
            legacyTpik.Dispose();
        }

        Assert.False(SceneStateService.Default.TryGetPickupType(legacyHash, out _));
        Assert.False(AssetTPIK.tpikEntries.ContainsKey(legacyHash));
    }
}
