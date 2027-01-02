using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Gizmos;

public class GizmoTransformHelperTests
{
    [Fact]
    public void ComputeScaleAllFactor_HandlesZeroNaNAndClamping()
    {
        Assert.Equal(1f, GizmoScaleTransformHelper.ComputeScaleAllFactor(0f), 4);
        Assert.Equal(1f, GizmoScaleTransformHelper.ComputeScaleAllFactor(float.NaN), 4);
        Assert.Equal(MathF.Exp(1f), GizmoScaleTransformHelper.ComputeScaleAllFactor(10f), 4);
        Assert.Equal(MathF.Exp(-1f), GizmoScaleTransformHelper.ComputeScaleAllFactor(-10f), 4);

        float maxExpected = MathF.Exp(GizmoTransformEngine.MaxScaleAllExponent);
        float minExpected = MathF.Exp(-GizmoTransformEngine.MaxScaleAllExponent);
        Assert.Equal(maxExpected, GizmoScaleTransformHelper.ComputeScaleAllFactor(10000f), 2);
        Assert.Equal(minExpected, GizmoScaleTransformHelper.ComputeScaleAllFactor(-10000f), 6);
    }

    [Fact]
    public void ExtractEulerDegrees_RecoversIdentityAndSingleAxisRotations()
    {
        Vector3 identity = GizmoRotationTransformHelper.ExtractEulerDegrees(Matrix.Identity);
        Assert.Equal(0f, identity.X, 3);
        Assert.Equal(0f, identity.Y, 3);
        Assert.Equal(0f, identity.Z, 3);

        Matrix yawMat = Matrix.RotationYawPitchRoll(MathUtil.DegreesToRadians(45f), 0f, 0f);
        Vector3 yaw = GizmoRotationTransformHelper.ExtractEulerDegrees(yawMat);
        Assert.Equal(45f, yaw.X, 2);
        Assert.Equal(0f, yaw.Y, 2);
        Assert.Equal(0f, yaw.Z, 2);

        Matrix pitchMat = Matrix.RotationYawPitchRoll(0f, MathUtil.DegreesToRadians(30f), 0f);
        Vector3 pitch = GizmoRotationTransformHelper.ExtractEulerDegrees(pitchMat);
        Assert.Equal(0f, pitch.X, 2);
        Assert.Equal(30f, pitch.Y, 2);
        Assert.Equal(0f, pitch.Z, 2);

        Matrix rollMat = Matrix.RotationYawPitchRoll(0f, 0f, MathUtil.DegreesToRadians(-60f));
        Vector3 roll = GizmoRotationTransformHelper.ExtractEulerDegrees(rollMat);
        Assert.Equal(0f, roll.X, 2);
        Assert.Equal(0f, roll.Y, 2);
        Assert.Equal(-60f, roll.Z, 2);
    }

    [Fact]
    public void ExtractEulerDegrees_HandlesGimbalLockAtNinetyDegreesPitch()
    {
        Matrix gimbal = Matrix.RotationYawPitchRoll(MathUtil.DegreesToRadians(25f), MathUtil.DegreesToRadians(90f), 0f);
        Vector3 euler = GizmoRotationTransformHelper.ExtractEulerDegrees(gimbal);

        Assert.Equal(90f, euler.Y, 2);
        Assert.Equal(0f, euler.Z, 2);
        Assert.True(float.IsFinite(euler.X));
    }

    [Fact]
    public void TextureReplacementBatch_ResolvesByNameHandlesOverwritesNullsAndClear()
    {
        var batch = new TextureReplacementBatch<object>();
        var texA = new object();
        var texB = new object();
        var texC = new object();
        var texUnmapped = new object();

        Assert.False(batch.HasPendingNames);
        Assert.Same(texUnmapped, batch.Resolve("missing", texUnmapped));

        batch.Record("tex1", texB);
        batch.Record("tex2", texC);

        Assert.True(batch.HasPendingNames);
        Assert.True(batch.ContainsPendingName("tex1"));
        Assert.True(batch.ContainsPendingName("tex2"));
        Assert.False(batch.ContainsPendingName("tex3"));
        Assert.False(batch.ContainsPendingName(null));

        Assert.Same(texB, batch.Resolve("tex1", texA));
        Assert.Same(texC, batch.Resolve("tex2", texB));
        Assert.Same(texA, batch.Resolve("unmapped", texA));

        // Overwrite existing name
        batch.Record("tex1", texC);
        Assert.Same(texC, batch.Resolve("tex1", texA));

        // Null replacement
        var texD = new object();
        batch.Record("tex4", null);
        Assert.Null(batch.Resolve("tex4", texD));

        // Clear resets state
        batch.Clear();
        Assert.False(batch.HasPendingNames);
        Assert.Same(texA, batch.Resolve("tex1", texA));
    }

    [Fact]
    public void CollectReferencedTransformHosts_BatchesEvilHopAndLegacyDependentsInSinglePass()
    {
        const uint movedAssetA = 0x51000001u;
        const uint movedAssetB = 0x51000002u;
        const uint movedMarkerA = 0x51000003u;
        const uint unmovedMarker = 0x51000004u;

        // EvilHop SoundFX attached to movedAssetA
        var evilSfxAttached = new SoundFXAsset
        {
            Id = new AssetId(0x51000010u),
            Name = "EVIL_SFX_ATTACHED",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(movedAssetA),
        };
        var evilSfxAttachedHost = AssetHost.FromEvilHop(evilSfxAttached, GameVersion.BFBB, Platform.GameCube);

        // EvilHop SoundFX with PlayFromEntity = false (must not match)
        var evilSfxDetached = new SoundFXAsset
        {
            Id = new AssetId(0x51000011u),
            Name = "EVIL_SFX_DETACHED",
            Positional = true,
            PlayFromEntity = false,
            AttachId = new AssetId(movedAssetA),
        };
        var evilSfxDetachedHost = AssetHost.FromEvilHop(evilSfxDetached, GameVersion.BFBB, Platform.GameCube);

        // EvilHop TeleportDynamicAsset referencing movedMarkerA
        var evilTeleport = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        evilTeleport.Id = new AssetId(0x51000012u);
        evilTeleport.Name = "EVIL_TELEPORT_MATCH";
        evilTeleport.MarkerId = new AssetId(movedMarkerA);
        var evilTeleportHost = AssetHost.FromEvilHop(evilTeleport, GameVersion.BFBB, Platform.GameCube);

        // EvilHop TeleportDynamicAsset referencing unmovedMarker (must not match)
        var evilTeleportOther = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        evilTeleportOther.Id = new AssetId(0x51000013u);
        evilTeleportOther.Name = "EVIL_TELEPORT_OTHER";
        evilTeleportOther.MarkerId = new AssetId(unmovedMarker);
        var evilTeleportOtherHost = AssetHost.FromEvilHop(evilTeleportOther, GameVersion.BFBB, Platform.GameCube);

        // Second EvilHop SoundFXAsset attached to movedAssetB
        var legacySfxAttachedHost = AssetHost.FromEvilHop(new SoundFXAsset
        {
            Id = new AssetId(0x51000014u),
            Name = "EVIL_SFX_ATTACHED_B",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(movedAssetB),
        }, GameVersion.BFBB, Platform.GameCube);

        // Second EvilHop SoundFXAsset with PlayFromEntity = false (must not match)
        var legacySfxDetachedHost = AssetHost.FromEvilHop(new SoundFXAsset
        {
            Id = new AssetId(0x51000015u),
            Name = "EVIL_SFX_DETACHED_B",
            Positional = true,
            PlayFromEntity = false,
            AttachId = new AssetId(movedAssetB),
        }, GameVersion.BFBB, Platform.GameCube);

        // Second EvilHop TeleportDynamicAsset referencing movedMarkerA
        var secondTeleport = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        secondTeleport.Id = new AssetId(0x51000016u);
        secondTeleport.Name = "EVIL_TELEPORT_MATCH_B";
        secondTeleport.MarkerId = new AssetId(movedMarkerA);
        var legacyTeleportHost = AssetHost.FromEvilHop(secondTeleport, GameVersion.BFBB, Platform.GameCube);

        var allHosts = new[]
        {
            evilSfxAttachedHost,
            evilSfxDetachedHost,
            evilTeleportHost,
            evilTeleportOtherHost,
            legacySfxAttachedHost,
            legacySfxDetachedHost,
            legacyTeleportHost,
        };

        var dependents = new List<AssetHost>();
        GizmoTransformMath.CollectReferencedTransformHosts(
            allHosts,
            new HashSet<uint> { movedAssetA, movedAssetB, movedMarkerA },
            new HashSet<uint> { movedMarkerA },
            dependents);

        Assert.Equal(4, dependents.Count);
        Assert.Contains(evilSfxAttachedHost, dependents);
        Assert.Contains(evilTeleportHost, dependents);
        Assert.Contains(legacySfxAttachedHost, dependents);
        Assert.Contains(legacyTeleportHost, dependents);
        Assert.DoesNotContain(evilSfxDetachedHost, dependents);
        Assert.DoesNotContain(evilTeleportOtherHost, dependents);
        Assert.DoesNotContain(legacySfxDetachedHost, dependents);
    }

    [Fact]
    public void CollectReferencedTransformHosts_DeduplicatesPreExistingAndDuplicateHostsWhilePreservingOrder()
    {
        const uint movedAssetA = 0x52000001u;
        const uint movedMarkerA = 0x52000002u;

        var evilSfx = new SoundFXAsset
        {
            Id = new AssetId(0x52000010u),
            Name = "DEDUP_EVIL_SFX",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(movedAssetA),
        };
        var evilSfxHost = AssetHost.FromEvilHop(evilSfx, GameVersion.BFBB, Platform.GameCube);

        var evilTeleport = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        evilTeleport.Id = new AssetId(0x52000011u);
        evilTeleport.Name = "DEDUP_EVIL_TELEPORT";
        evilTeleport.MarkerId = new AssetId(movedMarkerA);
        var evilTeleportHost = AssetHost.FromEvilHop(evilTeleport, GameVersion.BFBB, Platform.GameCube);

        var evilSfx2 = new SoundFXAsset
        {
            Id = new AssetId(0x52000012u),
            Name = "DEDUP_EVIL_SFX_2",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(movedAssetA),
        };
        var legacySfxHost = AssetHost.FromEvilHop(evilSfx2, GameVersion.BFBB, Platform.GameCube);

        var evilTeleport2 = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        evilTeleport2.Id = new AssetId(0x52000013u);
        evilTeleport2.Name = "DEDUP_EVIL_TELEPORT_2";
        evilTeleport2.MarkerId = new AssetId(movedMarkerA);
        var legacyTeleportHost = AssetHost.FromEvilHop(evilTeleport2, GameVersion.BFBB, Platform.GameCube);

        var hostsWithDuplicates = new AssetHost[]
        {
            null,
            evilSfxHost,
            evilTeleportHost,
            evilTeleportHost,
            legacyTeleportHost,
            legacySfxHost,
            legacySfxHost,
            evilSfxHost,
        };

        var movedAssetIDs = new HashSet<uint> { movedAssetA, movedMarkerA };
        var movedMarkerIDs = new HashSet<uint> { movedMarkerA };

        // List<AssetHost> destination with pre-existing entries preserves order and deduplicates
        var listDestination = new List<AssetHost> { evilSfxHost, legacyTeleportHost };
        GizmoTransformMath.CollectReferencedTransformHosts(
            hostsWithDuplicates,
            movedAssetIDs,
            movedMarkerIDs,
            listDestination);

        Assert.Equal([evilSfxHost, legacyTeleportHost, evilTeleportHost, legacySfxHost], listDestination);

        // ISet<AssetHost> destination also deduplicates cleanly without error
        var setDestination = new HashSet<AssetHost>(ReferenceEqualityComparer.Instance) { evilSfxHost };
        GizmoTransformMath.CollectReferencedTransformHosts(
            hostsWithDuplicates,
            movedAssetIDs,
            movedMarkerIDs,
            setDestination);

        Assert.Equal(4, setDestination.Count);
        Assert.Contains(evilSfxHost, setDestination);
        Assert.Contains(evilTeleportHost, setDestination);
        Assert.Contains(legacySfxHost, setDestination);
        Assert.Contains(legacyTeleportHost, setDestination);
    }

    private sealed class TestDeduplicatingCollection : IDeduplicatingAssetHostCollection
    {
        private readonly List<AssetHost> list = [];
        private readonly HashSet<AssetHost> set = new(ReferenceEqualityComparer.Instance);

        public int Count => list.Count;
        public bool IsReadOnly => false;
        public IReadOnlyList<AssetHost> Items => list;

        public void Add(AssetHost item)
        {
            if (item != null && set.Add(item))
                list.Add(item);
        }

        public void Clear()
        {
            list.Clear();
            set.Clear();
        }

        public bool Contains(AssetHost item) => item != null && set.Contains(item);
        public void CopyTo(AssetHost[] array, int arrayIndex) => list.CopyTo(array, arrayIndex);

        public bool Remove(AssetHost item)
        {
            if (item == null || !set.Remove(item))
                return false;
            return list.Remove(item);
        }

        public IEnumerator<AssetHost> GetEnumerator() => list.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => list.GetEnumerator();
    }

    [Fact]
    public void ReferencedTransformIndex_MatchesFullScanAcrossAllEvilHopAndLegacyRules()
    {
        const uint movedAssetA = 0x61000001u;
        const uint movedAssetB = 0x61000002u;
        const uint movedMarkerA = 0x61000003u;
        const uint unmovedMarker = 0x61000004u;

        var evilSfxMatch = AssetHost.FromEvilHop(new SoundFXAsset
        {
            Id = new AssetId(0x61000010u),
            Name = "IDX_EVIL_SFX_MATCH",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(movedAssetA),
        }, GameVersion.BFBB, Platform.GameCube);

        var evilSfxNonPositional = AssetHost.FromEvilHop(new SoundFXAsset
        {
            Id = new AssetId(0x61000011u),
            Name = "IDX_EVIL_SFX_NONPOS",
            Positional = false,
            PlayFromEntity = true,
            AttachId = new AssetId(movedAssetA),
        }, GameVersion.BFBB, Platform.GameCube);

        var evilSfxNoPlayFromEntity = AssetHost.FromEvilHop(new SoundFXAsset
        {
            Id = new AssetId(0x61000012u),
            Name = "IDX_EVIL_SFX_NOPLAY",
            Positional = true,
            PlayFromEntity = false,
            AttachId = new AssetId(movedAssetA),
        }, GameVersion.BFBB, Platform.GameCube);

        var evilTeleport = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        evilTeleport.Id = new AssetId(0x61000013u);
        evilTeleport.Name = "IDX_EVIL_TELEPORT";
        evilTeleport.MarkerId = new AssetId(movedMarkerA);
        var evilTeleportHost = AssetHost.FromEvilHop(evilTeleport, GameVersion.BFBB, Platform.GameCube);

        var evilTeleportUnmoved = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        evilTeleportUnmoved.Id = new AssetId(0x61000014u);
        evilTeleportUnmoved.Name = "IDX_EVIL_TELEPORT_UNMOVED";
        evilTeleportUnmoved.MarkerId = new AssetId(unmovedMarker);
        var evilTeleportUnmovedHost = AssetHost.FromEvilHop(evilTeleportUnmoved, GameVersion.BFBB, Platform.GameCube);

        var legacySfxMatch = AssetHost.FromEvilHop(new SoundFXAsset
        {
            Id = new AssetId(0x61000015u),
            Name = "IDX_EVIL_SFX_MATCH_B",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(movedAssetB),
        }, GameVersion.BFBB, Platform.GameCube);

        var legacySfxDetached = AssetHost.FromEvilHop(new SoundFXAsset
        {
            Id = new AssetId(0x61000016u),
            Name = "IDX_EVIL_SFX_DETACHED_B",
            Positional = true,
            PlayFromEntity = false,
            AttachId = new AssetId(movedAssetB),
        }, GameVersion.BFBB, Platform.GameCube);

        var evilTeleport2 = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        evilTeleport2.Id = new AssetId(0x61000017u);
        evilTeleport2.Name = "IDX_EVIL_TELEPORT_2";
        evilTeleport2.MarkerId = new AssetId(movedMarkerA);
        var legacyTeleportHost = AssetHost.FromEvilHop(evilTeleport2, GameVersion.BFBB, Platform.GameCube);

        var allHosts = new[]
        {
            evilSfxMatch,
            evilSfxNonPositional,
            evilSfxNoPlayFromEntity,
            evilTeleportHost,
            evilTeleportUnmovedHost,
            legacySfxMatch,
            legacySfxDetached,
            legacyTeleportHost,
        };

        var index = new ReferencedTransformIndex();
        index.Reset(allHosts);

        // Case 1: Both moved assets and moved markers
        var movedAssets = new HashSet<uint> { movedAssetA, movedAssetB, movedMarkerA };
        var movedMarkers = new HashSet<uint> { movedMarkerA };
        var expected = new List<AssetHost>();
        var actual = new List<AssetHost>();
        GizmoTransformMath.CollectReferencedTransformHosts(allHosts, movedAssets, movedMarkers, expected);
        index.CollectReferencedTransformHosts(movedAssets, movedMarkers, actual);

        Assert.Equal(expected.Count, actual.Count);
        Assert.Equal(new HashSet<AssetHost>(expected, ReferenceEqualityComparer.Instance), new HashSet<AssetHost>(actual, ReferenceEqualityComparer.Instance));

        // Case 2: Marker ID in movedAssets, but movedMarkers is empty (hasMovedMarkers gating)
        expected.Clear();
        actual.Clear();
        GizmoTransformMath.CollectReferencedTransformHosts(allHosts, new HashSet<uint> { movedMarkerA }, new HashSet<uint>(), expected);
        index.CollectReferencedTransformHosts(new HashSet<uint> { movedMarkerA }, new HashSet<uint>(), actual);
        Assert.Empty(expected);
        Assert.Empty(actual);

        // Case 3: Empty movedAssets with non-empty movedMarkers matches fallback early return
        expected.Clear();
        actual.Clear();
        GizmoTransformMath.CollectReferencedTransformHosts(allHosts, new HashSet<uint>(), movedMarkers, expected);
        index.CollectReferencedTransformHosts(new HashSet<uint>(), movedMarkers, actual);
        Assert.Empty(expected);
        Assert.Empty(actual);
    }

    [Fact]
    public void ReferencedTransformIndex_DeduplicatesForPrePopulatedListsSetsAndDeduplicatingCollections()
    {
        (ReferencedTransformIndex index, AssetHost evilSfxHost, AssetHost legacyTeleportHost, HashSet<uint> movedAssets, HashSet<uint> movedMarkers) =
            BuildDeduplicationIndexFixture();

        // Pre-populated List<AssetHost> deduplicates pre-existing entries while preserving order
        var prePopulatedList = new List<AssetHost> { evilSfxHost };
        index.CollectReferencedTransformHosts(movedAssets, movedMarkers, prePopulatedList);
        Assert.Equal([evilSfxHost, legacyTeleportHost], prePopulatedList);

        var setDest = new HashSet<AssetHost>(4, ReferenceEqualityComparer.Instance);
        var dedupDest = new TestDeduplicatingCollection();
        var emptyListDest = new List<AssetHost>(4);

        index.CollectReferencedTransformHosts(movedAssets, movedMarkers, setDest);
        index.CollectReferencedTransformHosts(movedAssets, movedMarkers, dedupDest);
        index.CollectReferencedTransformHosts(movedAssets, movedMarkers, emptyListDest);
        Assert.Equal(2, setDest.Count);
        Assert.Equal(2, dedupDest.Count);
        Assert.Equal(2, emptyListDest.Count);

        int refreshedCount = 0;
        ReferencedTransformRefreshCoordinator.RefreshReferencedTransformMatrices(index, movedAssets, movedMarkers, _ => refreshedCount++);
        Assert.Equal(2, refreshedCount);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ReferencedTransformIndex_DeduplicatesWithoutAllocatingHashSetForSetsDeduplicatingAndEmptyLists()
    {
        (ReferencedTransformIndex index, _, _, HashSet<uint> movedAssets, HashSet<uint> movedMarkers) =
            BuildDeduplicationIndexFixture();

        // Warm up zero-allocation paths
        var setDest = new HashSet<AssetHost>(4, ReferenceEqualityComparer.Instance);
        var dedupDest = new TestDeduplicatingCollection();
        var emptyListDest = new List<AssetHost>(4);

        index.CollectReferencedTransformHosts(movedAssets, movedMarkers, setDest);
        index.CollectReferencedTransformHosts(movedAssets, movedMarkers, dedupDest);
        index.CollectReferencedTransformHosts(movedAssets, movedMarkers, emptyListDest);
        int refreshedCount = 0;
        Action<uint> recalc = _ => refreshedCount++;
        ReferencedTransformRefreshCoordinator.RefreshReferencedTransformMatrices(index, movedAssets, movedMarkers, recalc);

        // Verify zero heap allocation for ISet, IDeduplicatingAssetHostCollection, empty List, and direct refresh
        setDest.Clear();
        long beforeSet = GC.GetAllocatedBytesForCurrentThread();
        index.CollectReferencedTransformHosts(movedAssets, movedMarkers, setDest);
        long allocSet = GC.GetAllocatedBytesForCurrentThread() - beforeSet;
        Assert.Equal(2, setDest.Count);
        Assert.Equal(0, allocSet);

        dedupDest.Clear();
        long beforeDedup = GC.GetAllocatedBytesForCurrentThread();
        index.CollectReferencedTransformHosts(movedAssets, movedMarkers, dedupDest);
        long allocDedup = GC.GetAllocatedBytesForCurrentThread() - beforeDedup;
        Assert.Equal(2, dedupDest.Count);
        Assert.Equal(0, allocDedup);

        emptyListDest.Clear();
        long beforeEmptyList = GC.GetAllocatedBytesForCurrentThread();
        index.CollectReferencedTransformHosts(movedAssets, movedMarkers, emptyListDest);
        long allocEmptyList = GC.GetAllocatedBytesForCurrentThread() - beforeEmptyList;
        Assert.Equal(2, emptyListDest.Count);
        Assert.Equal(0, allocEmptyList);

        refreshedCount = 0;
        long beforeRefresh = GC.GetAllocatedBytesForCurrentThread();
        ReferencedTransformRefreshCoordinator.RefreshReferencedTransformMatrices(index, movedAssets, movedMarkers, recalc);
        long allocRefresh = GC.GetAllocatedBytesForCurrentThread() - beforeRefresh;
        Assert.Equal(2, refreshedCount);
        Assert.Equal(0, allocRefresh);
    }

    private static (ReferencedTransformIndex Index, AssetHost EvilSfxHost, AssetHost LegacyTeleportHost, HashSet<uint> MovedAssets, HashSet<uint> MovedMarkers)
        BuildDeduplicationIndexFixture()
    {
        const uint movedAssetA = 0x62000001u;
        const uint movedMarkerA = 0x62000002u;

        var evilSfxHost = AssetHost.FromEvilHop(new SoundFXAsset
        {
            Id = new AssetId(0x62000010u),
            Name = "ALLOC_EVIL_SFX",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(movedAssetA),
        }, GameVersion.BFBB, Platform.GameCube);

        var evilTeleportAlloc = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        evilTeleportAlloc.Id = new AssetId(0x62000011u);
        evilTeleportAlloc.Name = "ALLOC_EVIL_TELEPORT";
        evilTeleportAlloc.MarkerId = new AssetId(movedMarkerA);
        var legacyTeleportHost = AssetHost.FromEvilHop(evilTeleportAlloc, GameVersion.BFBB, Platform.GameCube);

        var index = new ReferencedTransformIndex();
        index.Reset([evilSfxHost, legacyTeleportHost]);

        var movedAssets = new HashSet<uint> { movedAssetA, movedMarkerA };
        var movedMarkers = new HashSet<uint> { movedMarkerA };
        return (index, evilSfxHost, legacyTeleportHost, movedAssets, movedMarkers);
    }

    [Fact]
    public void ReferencedTransformIndex_InspectsOnlyIndexedEntriesForMovedIdInFiveThousandHostArchive()
    {
        const uint hotTargetAssetId = 0x70000001u;
        const uint unreferencedAssetId = 0x7FFFFFFFu;
        const int dependentCount = 50;

        (List<AssetHost> hosts, ReferencedTransformIndex index) = BuildFiveThousandHostArchiveFixture(
            totalHosts: 5000,
            dependentCount: dependentCount,
            hotTargetAssetId: hotTargetAssetId,
            hotTargetMarkerId: 0x70000002u);

        Assert.Equal(dependentCount, index.IndexedHostCount);

        var movedSingleAsset = new HashSet<uint> { hotTargetAssetId };
        var noMovedMarkers = new HashSet<uint>();
        var movedUnreferenced = new HashSet<uint> { unreferencedAssetId };
        var dedupCollector = new TestDeduplicatingCollection();

        // O(M) lookup invariant: 1 moved asset inspects only 1 bucket and its 2 indexed entries (not 5,000 hosts)
        index.CollectReferencedTransformHosts(movedSingleAsset, noMovedMarkers, dedupCollector);
        Assert.Equal(2, dedupCollector.Count);
        Assert.Equal(1, index.LastLookupBucketProbes);
        Assert.Equal(2, index.LastLookupInspectedHostCount);

        // Unreferenced ID inspects 1 bucket and 0 hosts
        dedupCollector.Clear();
        index.CollectReferencedTransformHosts(movedUnreferenced, noMovedMarkers, dedupCollector);
        Assert.Empty(dedupCollector);
        Assert.Equal(1, index.LastLookupBucketProbes);
        Assert.Equal(0, index.LastLookupInspectedHostCount);

        // Parity check against full scan
        var baselineDependents = new List<AssetHost>();
        GizmoTransformMath.CollectReferencedTransformHosts(hosts, movedSingleAsset, noMovedMarkers, baselineDependents);
        dedupCollector.Clear();
        index.CollectReferencedTransformHosts(movedSingleAsset, noMovedMarkers, dedupCollector);
        Assert.Equal(baselineDependents.Count, dedupCollector.Count);
        Assert.Equal(
            new HashSet<AssetHost>(baselineDependents, ReferenceEqualityComparer.Instance),
            new HashSet<AssetHost>(dedupCollector.Items, ReferenceEqualityComparer.Instance));
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void ReferencedTransformIndex_FiveThousandHostArchive_OneThousandMoves_Microbenchmark()
    {
        const int moveEvents = 1000;
        const uint hotTargetAssetId = 0x70000001u;

        (List<AssetHost> hosts, ReferencedTransformIndex index) = BuildFiveThousandHostArchiveFixture(
            totalHosts: 5000,
            dependentCount: 50,
            hotTargetAssetId: hotTargetAssetId,
            hotTargetMarkerId: 0x70000002u);

        var movedSingleAsset = new HashSet<uint> { hotTargetAssetId };
        var noMovedMarkers = new HashSet<uint>();

        // Headless microbenchmark across 1,000 move events (asserts allocation & count invariants, not brittle wall-clock)
        int baselineHits = 0;
        int indexedHits = 0;
        Action<uint> countHit = _ => indexedHits++;

        // Warmup
        var warmupList = new List<AssetHost>();
        GizmoTransformMath.CollectReferencedTransformHosts(hosts, movedSingleAsset, noMovedMarkers, warmupList);
        ReferencedTransformRefreshCoordinator.RefreshReferencedTransformMatrices(index, movedSingleAsset, noMovedMarkers, countHit);
        indexedHits = 0;

        long beforeBaselineAlloc = GC.GetAllocatedBytesForCurrentThread();
        long baselineStart = Stopwatch.GetTimestamp();
        for (int i = 0; i < moveEvents; i++)
        {
            var dependents = new List<AssetHost>();
            GizmoTransformMath.CollectReferencedTransformHosts(hosts, movedSingleAsset, noMovedMarkers, dependents);
            baselineHits += dependents.Count;
        }
        TimeSpan baselineElapsed = Stopwatch.GetElapsedTime(baselineStart);
        long baselineAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeBaselineAlloc;

        long beforeIndexedAlloc = GC.GetAllocatedBytesForCurrentThread();
        long indexedStart = Stopwatch.GetTimestamp();
        for (int i = 0; i < moveEvents; i++)
        {
            ReferencedTransformRefreshCoordinator.RefreshReferencedTransformMatrices(index, movedSingleAsset, noMovedMarkers, countHit);
        }
        TimeSpan indexedElapsed = Stopwatch.GetElapsedTime(indexedStart);
        long indexedAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeIndexedAlloc;

        Assert.Equal(moveEvents * 2, baselineHits);
        Assert.Equal(baselineHits, indexedHits);
        Assert.Equal(0, indexedAlloc);
        Assert.True(baselineAlloc > 0);
        Assert.Equal(1, index.LastLookupBucketProbes);
        Assert.Equal(2, index.LastLookupInspectedHostCount);

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"5000 hosts / 50 dependents / 1000 moves -> Baseline: {baselineElapsed.TotalMilliseconds:F3} ms ({baselineAlloc} B), Indexed: {indexedElapsed.TotalMilliseconds:F3} ms ({indexedAlloc} B)");
    }

    private static (List<AssetHost> Hosts, ReferencedTransformIndex Index) BuildFiveThousandHostArchiveFixture(
        int totalHosts,
        int dependentCount,
        uint hotTargetAssetId,
        uint hotTargetMarkerId)
    {
        var hosts = new List<AssetHost>(totalHosts);

        // 2 dependents on hotTargetAssetId (1 EvilHop SFX + 1 Legacy SFX)
        var hotEvilSfx = AssetHost.FromEvilHop(new SoundFXAsset
        {
            Id = new AssetId(0x71000001u),
            Name = "BENCH_HOT_EVIL_SFX",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(hotTargetAssetId),
        }, GameVersion.BFBB, Platform.GameCube);
        hosts.Add(hotEvilSfx);

        var hotLegacySfx = AssetHost.FromEvilHop(new SoundFXAsset
        {
            Id = new AssetId(0x71000002u),
            Name = "BENCH_HOT_EVIL_SFX_2",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(hotTargetAssetId),
        }, GameVersion.BFBB, Platform.GameCube);
        hosts.Add(hotLegacySfx);

        // 2 dependents on hotTargetMarkerId
        var hotEvilTeleport = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        hotEvilTeleport.Id = new AssetId(0x71000003u);
        hotEvilTeleport.Name = "BENCH_HOT_EVIL_TELEPORT";
        hotEvilTeleport.MarkerId = new AssetId(hotTargetMarkerId);
        hosts.Add(AssetHost.FromEvilHop(hotEvilTeleport, GameVersion.BFBB, Platform.GameCube));

        var hotEvilTeleport2 = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        hotEvilTeleport2.Id = new AssetId(0x71000004u);
        hotEvilTeleport2.Name = "BENCH_HOT_EVIL_TELEPORT_2";
        hotEvilTeleport2.MarkerId = new AssetId(hotTargetMarkerId);
        hosts.Add(AssetHost.FromEvilHop(hotEvilTeleport2, GameVersion.BFBB, Platform.GameCube));

        // Remaining 46 dependent assets pointing to other targets
        for (int i = 4; i < dependentCount; i++)
        {
            uint targetId = 0x72000000u + (uint)i;
            if ((i & 1) == 0)
            {
                hosts.Add(AssetHost.FromEvilHop(new SoundFXAsset
                {
                    Id = new AssetId(0x71000000u + (uint)i),
                    Name = $"BENCH_SFX_{i}",
                    Positional = true,
                    PlayFromEntity = true,
                    AttachId = new AssetId(targetId),
                }, GameVersion.BFBB, Platform.GameCube));
            }
            else
            {
                var tp = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
                    DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
                tp.Id = new AssetId(0x71000000u + (uint)i);
                tp.Name = $"BENCH_TELEPORT_{i}";
                tp.MarkerId = new AssetId(targetId);
                hosts.Add(AssetHost.FromEvilHop(tp, GameVersion.BFBB, Platform.GameCube));
            }
        }

        // Fill remaining 4,950 hosts with non-dependent marker hosts
        for (int i = dependentCount; i < totalHosts; i++)
        {
            hosts.Add(AssetHost.FromEvilHop(new MarkerAsset
            {
                Id = new AssetId(0x73000000u + (uint)i),
                Name = $"BENCH_HOST_{i}",
            }, GameVersion.BFBB, Platform.GameCube));
        }

        var index = new ReferencedTransformIndex();
        index.Reset(hosts);
        return (hosts, index);
    }
}
