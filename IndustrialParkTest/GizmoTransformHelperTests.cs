using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest;

public class GizmoTransformHelperTests
{
    private sealed class StubVolumeAsset : IVolumeAsset
    {
        public AssetSingle MinimumX { get; set; }
        public AssetSingle MinimumY { get; set; }
        public AssetSingle MinimumZ { get; set; }
        public AssetSingle MaximumX { get; set; }
        public AssetSingle MaximumY { get; set; }
        public AssetSingle MaximumZ { get; set; }

        public void ApplyScale(Vector3 scale, float singleFactor) { }
        public BoundingBox GetBoundingBox() => new BoundingBox(
            new Vector3(MinimumX, MinimumY, MinimumZ),
            new Vector3(MaximumX, MaximumY, MaximumZ));
    }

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
    public void SetNormalizedAxisBounds_NormalizesOrderAcrossAllAxes()
    {
        var box = new StubVolumeAsset
        {
            MinimumX = 0f, MaximumX = 2f,
            MinimumY = 0f, MaximumY = 2f,
            MinimumZ = 0f, MaximumZ = 2f,
        };

        GizmoScaleTransformHelper.SetNormalizedAxisBounds(box, GizmoType.ScaleX, 10f, 5f);
        Assert.Equal(5f, (float)box.MinimumX, 4);
        Assert.Equal(10f, (float)box.MaximumX, 4);

        GizmoScaleTransformHelper.SetNormalizedAxisBounds(box, GizmoType.Y, -3f, -8f);
        Assert.Equal(-8f, (float)box.MinimumY, 4);
        Assert.Equal(-3f, (float)box.MaximumY, 4);

        GizmoScaleTransformHelper.SetNormalizedAxisBounds(box, GizmoType.MinZ, 4f, 1f);
        Assert.Equal(1f, (float)box.MinimumZ, 4);
        Assert.Equal(4f, (float)box.MaximumZ, 4);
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
    public void TextureReplacementBatch_ResolvesChainsCyclesNullsAndClear()
    {
        var batch = new TextureReplacementBatch<object>();
        var texA = new object();
        var texB = new object();
        var texC = new object();
        var texUnmapped = new object();

        Assert.False(batch.HasPendingNames);
        Assert.Same(texUnmapped, batch.Resolve(texUnmapped));

        batch.Record("tex1", texA, texB);
        batch.Record("tex2", texB, texC);

        Assert.True(batch.HasPendingNames);
        Assert.True(batch.ContainsPendingName("tex1"));
        Assert.True(batch.ContainsPendingName("tex2"));
        Assert.False(batch.ContainsPendingName("tex3"));
        Assert.False(batch.ContainsPendingName(null));

        Assert.Same(texC, batch.Resolve(texA, out bool cycle1));
        Assert.False(cycle1);
        Assert.Same(texC, batch.Resolve(texB, out bool cycle2));
        Assert.False(cycle2);

        // Introduce a cycle: C -> A
        batch.Record("tex3", texC, texA);
        var resolved = batch.Resolve(texA, out bool cycleDetected);
        Assert.True(cycleDetected);
        Assert.NotNull(resolved);

        // Null replacement
        var texD = new object();
        batch.Record("tex4", texD, null);
        Assert.Null(batch.Resolve(texD));

        // Clear resets state
        batch.Clear();
        Assert.False(batch.HasPendingNames);
        Assert.Same(texA, batch.Resolve(texA));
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

        // Legacy AssetSFX attached to movedAssetB
        var legacySfxAttached = new AssetSFX("LEGACY_SFX_ATTACHED", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null)
        {
            UseAttach = true,
            Attach = movedAssetB,
        };
        var legacySfxAttachedHost = AssetHost.FromLegacy(legacySfxAttached, Platform.GameCube, 0);

        // Legacy AssetSFX with UseAttach = false (must not match)
        var legacySfxDetached = new AssetSFX("LEGACY_SFX_DETACHED", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null)
        {
            UseAttach = false,
            Attach = movedAssetB,
        };
        var legacySfxDetachedHost = AssetHost.FromLegacy(legacySfxDetached, Platform.GameCube, 0);

        // Legacy DynaGObjectTeleport referencing movedMarkerA
        var legacyTeleport = new DynaGObjectTeleport("LEGACY_TELEPORT_MATCH", movedMarkerA);
        var legacyTeleportHost = AssetHost.FromLegacy(legacyTeleport, Platform.GameCube, 0);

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

        var legacySfx = new AssetSFX("DEDUP_LEGACY_SFX", Vector3.Zero, GameVersion.BFBB, AssetTemplate.Null)
        {
            UseAttach = true,
            Attach = movedAssetA,
        };
        var legacySfxHost = AssetHost.FromLegacy(legacySfx, Platform.GameCube, 0);

        var legacyTeleport = new DynaGObjectTeleport("DEDUP_LEGACY_TELEPORT", movedMarkerA);
        var legacyTeleportHost = AssetHost.FromLegacy(legacyTeleport, Platform.GameCube, 0);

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
}
