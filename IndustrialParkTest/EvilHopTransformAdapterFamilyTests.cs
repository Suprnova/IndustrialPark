using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

public class EvilHopTransformAdapterFamilyTests
{
    private static AssetHost CreateEvilHopHost(EvilHop.Assets.Asset asset, GameVersion game = GameVersion.BFBB) =>
        AssetHost.FromEvilHop(asset, game, Platform.GameCube);

    [Fact]
    public void TeleportAdapter_IdleGizmoFrames_ExecuteZeroMarkerPositionAndZeroExtraMarkerHostLookups()
    {
        const uint markerId = 0x71000001u;
        const uint teleportId = 0x71000002u;

        var marker = new MarkerAsset
        {
            Id = new AssetId(markerId),
            Name = "IDLE_CACHE_MRKR",
            Position = new NumVector3(12f, 4f, -6f)
        };
        var markerHost = CreateEvilHopHost(marker);

        var teleport = new TeleportDynamicAsset
        {
            Id = new AssetId(teleportId),
            Name = "IDLE_CACHE_TELE",
            MarkerId = new AssetId(markerId)
        };
        var teleportHost = CreateEvilHopHost(teleport);

        int markerHostLookupCalls = 0;
        int markerPositionLookupCalls = 0;

        EvilHopHostLookups.SetMarkerHostLookup(teleportHost, id =>
        {
            markerHostLookupCalls++;
            return id == markerId ? markerHost : null;
        });
        EvilHopHostLookups.SetMarkerPositionLookup(teleportHost, id =>
        {
            markerPositionLookupCalls++;
            return id == markerId ? marker.Position : null;
        });

        try
        {
            var calculator = new GizmoPlacementCalculator();
            var camPos = new Vector3(12f, 4f, -20f);

            calculator.RefreshSelectedHosts([teleportHost]);
            Assert.Single(calculator.SelectedMovableTargets);
            Assert.Equal(1, markerHostLookupCalls);
            Assert.Equal(0, markerPositionLookupCalls);

            var posGizmos = calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _);
            Assert.NotNull(posGizmos);
            Assert.Equal(new Vector3(12f, 4f, -6f), new Vector3(posGizmos[1].Position.X, posGizmos[0].Position.Y, posGizmos[0].Position.Z));

            for (int i = 0; i < 6; i++)
                Assert.Same(posGizmos, calculator.UpdateActiveGizmos(GizmoMode.Position, camPos, out _));

            var localGizmos = calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _);
            Assert.NotNull(localGizmos);
            Assert.Equal(new Vector3(12f, 4f, -6f), new Vector3(localGizmos[1].Position.X, localGizmos[0].Position.Y, localGizmos[0].Position.Z));

            for (int i = 0; i < 6; i++)
                Assert.Same(localGizmos, calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, camPos, out _));

            Assert.Equal(1, markerHostLookupCalls);
            Assert.Equal(0, markerPositionLookupCalls);
        }
        finally
        {
            EvilHopHostLookups.Clear(teleportHost);
        }
    }

    [Fact]
    public void TeleportAdapter_PositionWrite_UsesCachedEvilHopAndLegacyMarkerHostsWithoutExtraLookups()
    {
        // 1. EvilHop MarkerAsset
        const uint evilMarkerId = 0x71000011u;
        var evilMarker = new MarkerAsset
        {
            Id = new AssetId(evilMarkerId),
            Name = "CACHED_WRITE_EVIL_MRKR",
            Position = new NumVector3(1f, 2f, 3f)
        };
        var evilMarkerHost = CreateEvilHopHost(evilMarker);

        var evilTeleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x71000012u),
            Name = "CACHED_WRITE_EVIL_TELE",
            MarkerId = new AssetId(evilMarkerId)
        };
        var evilTeleportHost = CreateEvilHopHost(evilTeleport);

        int evilHostLookups = 0;
        int evilPosLookups = 0;
        int evilPosWrites = 0;

        EvilHopHostLookups.SetMarkerHostLookup(evilTeleportHost, id =>
        {
            evilHostLookups++;
            return id == evilMarkerId ? evilMarkerHost : null;
        });
        EvilHopHostLookups.SetMarkerPositionLookup(evilTeleportHost, _ =>
        {
            evilPosLookups++;
            return evilMarker.Position;
        });
        EvilHopHostLookups.SetMarkerPositionWriter(evilTeleportHost, (_, _) =>
        {
            evilPosWrites++;
            return true;
        });

        // 2. Legacy AssetMRKR
        const uint legacyMarkerId = 0x71000021u;
        var legacyMarker = new AssetMRKR("CACHED_WRITE_LEGACY_MRKR", new Vector3(4f, 5f, 6f))
        {
            assetID = legacyMarkerId
        };
        var legacyMarkerHost = AssetHost.FromLegacy(legacyMarker, Platform.GameCube);

        var legacyTeleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x71000022u),
            Name = "CACHED_WRITE_LEGACY_TELE",
            MarkerId = new AssetId(legacyMarkerId)
        };
        var legacyTeleportHost = CreateEvilHopHost(legacyTeleport);

        int legacyHostLookups = 0;
        int legacyPosLookups = 0;
        int legacyPosWrites = 0;

        EvilHopHostLookups.SetMarkerHostLookup(legacyTeleportHost, id =>
        {
            legacyHostLookups++;
            return id == legacyMarkerId ? legacyMarkerHost : null;
        });
        EvilHopHostLookups.SetMarkerPositionLookup(legacyTeleportHost, _ =>
        {
            legacyPosLookups++;
            return new NumVector3(legacyMarker.PositionX, legacyMarker.PositionY, legacyMarker.PositionZ);
        });
        EvilHopHostLookups.SetMarkerPositionWriter(legacyTeleportHost, (_, _) =>
        {
            legacyPosWrites++;
            return true;
        });

        try
        {
            var evilAdapter = EvilHopAssetTransformAdapter.Create(evilTeleportHost);
            Assert.NotNull(evilAdapter);
            Assert.Equal(new Vector3(1f, 2f, 3f), evilAdapter.Position);
            Assert.False(evilMarkerHost.IsInvisible);

            evilAdapter.Position = new Vector3(10f, 20f, 30f);
            Assert.Equal(new NumVector3(10f, 20f, 30f), evilMarker.Position);
            Assert.Equal(new Vector3(10f, 20f, 30f), evilAdapter.Position);
            Assert.True(evilMarkerHost.IsInvisible);
            Assert.Equal(1, evilHostLookups);
            Assert.Equal(0, evilPosLookups);
            Assert.Equal(0, evilPosWrites);

            var legacyAdapter = EvilHopAssetTransformAdapter.Create(legacyTeleportHost);
            Assert.NotNull(legacyAdapter);
            Assert.Equal(new Vector3(4f, 5f, 6f), legacyAdapter.Position);
            Assert.False(legacyMarkerHost.IsInvisible);
            Assert.False(legacyMarker.isInvisible);

            legacyAdapter.Position = new Vector3(40f, 50f, 60f);
            Assert.Equal(40f, (float)legacyMarker.PositionX, 4);
            Assert.Equal(50f, (float)legacyMarker.PositionY, 4);
            Assert.Equal(60f, (float)legacyMarker.PositionZ, 4);
            Assert.Equal(new Vector3(40f, 50f, 60f), legacyAdapter.Position);
            Assert.True(legacyMarkerHost.IsInvisible);
            Assert.True(legacyMarker.isInvisible);
            Assert.Equal(1, legacyHostLookups);
            Assert.Equal(0, legacyPosLookups);
            Assert.Equal(0, legacyPosWrites);
        }
        finally
        {
            EvilHopHostLookups.Clear(evilTeleportHost);
            EvilHopHostLookups.Clear(legacyTeleportHost);
        }
    }

    [Fact]
    public void TeleportAdapter_PositionWrite_FallsBackToMarkerPositionWriterWhenNoCachedMarkerHost()
    {
        const uint markerId = 0x71000031u;
        var teleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x71000032u),
            Name = "FALLBACK_WRITE_TELE",
            MarkerId = new AssetId(markerId)
        };
        var teleportHost = CreateEvilHopHost(teleport);

        uint? writtenId = null;
        NumVector3? writtenPos = null;
        int writerCalls = 0;

        EvilHopHostLookups.SetMarkerHostLookup(teleportHost, _ => null);
        EvilHopHostLookups.SetMarkerPositionWriter(teleportHost, (id, pos) =>
        {
            writerCalls++;
            writtenId = id;
            writtenPos = pos;
            return true;
        });

        try
        {
            var adapter = EvilHopAssetTransformAdapter.Create(teleportHost);
            Assert.NotNull(adapter);
            Assert.False(adapter.CanMove);
            Assert.Equal(Vector3.Zero, adapter.Position);

            adapter.Position = new Vector3(7f, 8f, 9f);
            Assert.Equal(1, writerCalls);
            Assert.Equal(markerId, writtenId);
            Assert.Equal(new NumVector3(7f, 8f, 9f), writtenPos);
        }
        finally
        {
            EvilHopHostLookups.Clear(teleportHost);
        }
    }

    [Fact]
    public void TeleportAdapter_CacheInvalidates_OnMarkerIdChangeAndRefreshAttachmentState()
    {
        const uint markerAId = 0x71000041u;
        const uint markerBId = 0x71000042u;

        var markerA = new MarkerAsset { Id = new AssetId(markerAId), Name = "INV_MRKR_A", Position = new NumVector3(1f, 2f, 3f) };
        var markerAHost = CreateEvilHopHost(markerA);

        var markerB1 = new MarkerAsset { Id = new AssetId(markerBId), Name = "INV_MRKR_B1", Position = new NumVector3(10f, 20f, 30f) };
        var markerB1Host = CreateEvilHopHost(markerB1);

        var markerB2 = new MarkerAsset { Id = new AssetId(markerBId), Name = "INV_MRKR_B2", Position = new NumVector3(100f, 200f, 300f) };
        var markerB2Host = CreateEvilHopHost(markerB2);

        var teleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x71000043u),
            Name = "INV_TELE",
            MarkerId = new AssetId(markerAId)
        };
        var teleportHost = CreateEvilHopHost(teleport);

        bool useReplacementB = false;
        int hostLookups = 0;
        int posLookups = 0;

        EvilHopHostLookups.SetMarkerHostLookup(teleportHost, id =>
        {
            hostLookups++;
            if (id == markerAId)
                return markerAHost;
            if (id == markerBId)
                return useReplacementB ? markerB2Host : markerB1Host;
            return null;
        });
        EvilHopHostLookups.SetMarkerPositionLookup(teleportHost, _ =>
        {
            posLookups++;
            return NumVector3.Zero;
        });

        try
        {
            var adapter = EvilHopAssetTransformAdapter.Create(teleportHost);
            Assert.NotNull(adapter);

            Assert.Equal(new Vector3(1f, 2f, 3f), adapter.Position);
            Assert.Equal(new Vector3(1f, 2f, 3f), adapter.Position);
            Assert.Equal(1, hostLookups);

            // Change MarkerId -> automatic invalidation and re-resolution
            teleport.MarkerId = new AssetId(markerBId);
            Assert.Equal(new Vector3(10f, 20f, 30f), adapter.Position);
            Assert.Equal(new Vector3(10f, 20f, 30f), adapter.Position);
            Assert.Equal(2, hostLookups);

            // Explicit RefreshAttachmentState -> re-resolves same MarkerId
            useReplacementB = true;
            adapter.RefreshAttachmentState();
            Assert.Equal(new Vector3(100f, 200f, 300f), adapter.Position);
            Assert.Equal(3, hostLookups);
            Assert.Equal(0, posLookups);
        }
        finally
        {
            EvilHopHostLookups.Clear(teleportHost);
        }
    }

    [Fact]
    public void VolumeAdapter_CylinderFallbackBoundingBox_MatchesWorldExtentsIncludingNegativeDimensions()
    {
        var volu = new VolumeAsset
        {
            Id = new AssetId(0x72000001u),
            Name = "CYL_VOLU",
            Shape = new VolumeAsset.Bound.Cylinder
            {
                Center = new NumVector3(5f, -2f, 8f),
                Radius = 4f,
                Height = 10f
            }
        };
        var voluHost = CreateEvilHopHost(volu);
        var adapter = EvilHopAssetTransformAdapter.Create(voluHost);
        Assert.NotNull(adapter);

        var box = adapter.GetFallbackBoundingBox();
        Assert.Equal(new Vector3(1f, -12f, 4f), box.Minimum);
        Assert.Equal(new Vector3(9f, 8f, 12f), box.Maximum);

        // Verify parity with EvilHopVoluRenderAdapter's world scaling of the unit cylinder (radius 0.5, height 1.0)
        Matrix renderWorld = Matrix.Scaling(4f * 2f, 10f * 2f, 4f * 2f) * Matrix.Translation(5f, -2f, 8f);
        Vector3 minCorner = Vector3.TransformCoordinate(new Vector3(-0.5f, -0.5f, -0.5f), renderWorld);
        Vector3 maxCorner = Vector3.TransformCoordinate(new Vector3(0.5f, 0.5f, 0.5f), renderWorld);
        Assert.Equal(minCorner, box.Minimum);
        Assert.Equal(maxCorner, box.Maximum);

        // Negative Radius/Height still produces valid min <= max bounds via MathF.Abs
        volu.Shape = new VolumeAsset.Bound.Cylinder
        {
            Center = new NumVector3(1f, 2f, 3f),
            Radius = -3f,
            Height = -6f
        };
        var absBox = adapter.GetFallbackBoundingBox();
        Assert.Equal(new Vector3(-2f, -4f, 0f), absBox.Minimum);
        Assert.Equal(new Vector3(4f, 8f, 6f), absBox.Maximum);
    }

    [Fact]
    public void VolumeAdapter_CylinderFallbackBoundingBox_UsedByMultiSelectionGizmoAndSharpCameraFraming()
    {
        var cylVolu = new VolumeAsset
        {
            Id = new AssetId(0x72000011u),
            Name = "MULTI_CYL_VOLU",
            Shape = new VolumeAsset.Bound.Cylinder
            {
                Center = new NumVector3(10f, 0f, 0f),
                Radius = 6f,
                Height = 4f
            }
        };
        var cylHost = CreateEvilHopHost(cylVolu);

        var marker = new MarkerAsset
        {
            Id = new AssetId(0x72000012u),
            Name = "MULTI_MRKR",
            Position = new NumVector3(-2f, 0f, 0f)
        };
        var markerHost = CreateEvilHopHost(marker);

        // Multi-selection gizmo placement merges cylinder bounds [4..16, -4..4, -6..6] with marker [-2.5..-1.5, -0.5..0.5, -0.5..0.5]
        // Merged X is [-2.5, 16] -> center X = 6.75 (old 1x1x1 fallback would center at X = 4.0)
        var calculator = new GizmoPlacementCalculator();
        calculator.RefreshSelectedHosts([cylHost, markerHost]);
        var gizmos = calculator.UpdateActiveGizmos(GizmoMode.Position, new Vector3(6.75f, 0f, -30f), out _);
        Assert.NotNull(gizmos);
        Assert.Equal(6.75f, gizmos[1].Position.X, 3);

        // SharpCamera.ShowAssetOnViewport uses the cylinder fallback bounding box when no renderer box is registered
        var camCylinder = new SharpCamera();
        camCylinder.ShowAssetOnViewport(cylHost, assetRenderer: null);

        var unitBoxVolu = new VolumeAsset
        {
            Id = new AssetId(0x72000013u),
            Name = "UNIT_BOX_VOLU",
            Shape = new VolumeAsset.Bound.Box
            {
                Lower = new NumVector3(9.5f, -0.5f, -0.5f),
                Upper = new NumVector3(10.5f, 0.5f, 0.5f)
            }
        };
        var camUnitBox = new SharpCamera();
        camUnitBox.ShowAssetOnViewport(CreateEvilHopHost(unitBoxVolu), assetRenderer: null);

        var expectedBoxVolu = new VolumeAsset
        {
            Id = new AssetId(0x72000014u),
            Name = "EXPECTED_BOX_VOLU",
            Shape = new VolumeAsset.Bound.Box
            {
                Lower = new NumVector3(4f, -4f, -6f),
                Upper = new NumVector3(16f, 4f, 6f)
            }
        };
        var camExpected = new SharpCamera();
        camExpected.ShowAssetOnViewport(CreateEvilHopHost(expectedBoxVolu), assetRenderer: null);

        Assert.Equal(camExpected.Position, camCylinder.Position);
        Assert.NotEqual(camUnitBox.Position, camCylinder.Position);
    }

    [Fact]
    public void VolumeAdapter_BoxPositionWrite_RecomputesCenterIncludingInvertedBounds()
    {
        var box = new VolumeAsset.Bound.Box
        {
            Lower = new NumVector3(-2f, 4f, -6f),
            Upper = new NumVector3(6f, 12f, 2f),
            Center = new NumVector3(999f, -999f, 42f)
        };
        var volu = new VolumeAsset
        {
            Id = new AssetId(0x72000021u),
            Name = "BOX_MOVE_VOLU",
            Shape = box
        };

        var adapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(volu));
        Assert.NotNull(adapter);

        adapter.Position = new Vector3(10f, -5f, 3f);

        Assert.Equal(new NumVector3(6f, -9f, -1f), box.Lower);
        Assert.Equal(new NumVector3(14f, -1f, 7f), box.Upper);
        Assert.Equal((box.Lower + box.Upper) * 0.5f, box.Center);
        Assert.Equal(new NumVector3(10f, -5f, 3f), box.Center);

        // Inverted initial bounds (Lower > Upper) still shift and recompute exact midpoint
        var invertedBox = new VolumeAsset.Bound.Box
        {
            Lower = new NumVector3(8f, 10f, 12f),
            Upper = new NumVector3(2f, 4f, 6f),
            Center = new NumVector3(-100f, -200f, -300f)
        };
        volu.Shape = invertedBox;

        adapter.Position = new Vector3(-3f, 2f, 15f);

        Assert.Equal(new NumVector3(0f, 5f, 18f), invertedBox.Lower);
        Assert.Equal(new NumVector3(-6f, -1f, 12f), invertedBox.Upper);
        Assert.Equal((invertedBox.Lower + invertedBox.Upper) * 0.5f, invertedBox.Center);
        Assert.Equal(new NumVector3(-3f, 2f, 15f), invertedBox.Center);
    }

    [Fact]
    public void VolumeAdapter_BoxSetBoxAxisBounds_RecomputesCenterAcrossAxesDegenerateAndInvertedBounds()
    {
        var box = new VolumeAsset.Bound.Box
        {
            Lower = new NumVector3(-4f, -2f, 0f),
            Upper = new NumVector3(4f, 6f, 10f),
            Center = new NumVector3(123f, 456f, 789f)
        };
        var volu = new VolumeAsset
        {
            Id = new AssetId(0x72000022u),
            Name = "BOX_RESIZE_VOLU",
            Shape = box
        };

        var adapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(volu));
        Assert.NotNull(adapter);

        // Resize X axis
        adapter.SetBoxAxisBounds(GizmoType.ScaleX, 2f, 14f);
        Assert.Equal(new NumVector3(2f, -2f, 0f), box.Lower);
        Assert.Equal(new NumVector3(14f, 6f, 10f), box.Upper);
        Assert.Equal((box.Lower + box.Upper) * 0.5f, box.Center);
        Assert.Equal(new NumVector3(8f, 2f, 5f), box.Center);

        // Resize Y axis with inverted arguments (boundA > boundB)
        adapter.SetBoxAxisBounds(GizmoType.ScaleY, 18f, -6f);
        Assert.Equal(new NumVector3(2f, -6f, 0f), box.Lower);
        Assert.Equal(new NumVector3(14f, 18f, 10f), box.Upper);
        Assert.Equal((box.Lower + box.Upper) * 0.5f, box.Center);
        Assert.Equal(new NumVector3(8f, 6f, 5f), box.Center);

        // Resize Z axis with degenerate zero-width bounds (boundA == boundB)
        adapter.SetBoxAxisBounds(GizmoType.ScaleZ, 7.5f, 7.5f);
        Assert.Equal(new NumVector3(2f, -6f, 7.5f), box.Lower);
        Assert.Equal(new NumVector3(14f, 18f, 7.5f), box.Upper);
        Assert.Equal((box.Lower + box.Upper) * 0.5f, box.Center);
        Assert.Equal(new NumVector3(8f, 6f, 7.5f), box.Center);

        // Inverted initial bounds on unedited axes still yield exact midpoint on all axes
        var invertedBox = new VolumeAsset.Bound.Box
        {
            Lower = new NumVector3(10f, 20f, 30f),
            Upper = new NumVector3(2f, 4f, 6f),
            Center = new NumVector3(-50f, -60f, -70f)
        };
        volu.Shape = invertedBox;

        adapter.SetBoxAxisBounds(GizmoType.X, -4f, 8f);
        Assert.Equal(new NumVector3(-4f, 20f, 30f), invertedBox.Lower);
        Assert.Equal(new NumVector3(8f, 4f, 6f), invertedBox.Upper);
        Assert.Equal((invertedBox.Lower + invertedBox.Upper) * 0.5f, invertedBox.Center);
        Assert.Equal(new NumVector3(2f, 12f, 18f), invertedBox.Center);
    }

    [Fact]
    public void EvilHopAssetTransformAdapter_Create_SupportsAll17TypesAndReturnsNullForUnsupported()
    {
        // Unsupported and non-EvilHop hosts return null
        Assert.Null(EvilHopAssetTransformAdapter.Create(null));
        Assert.Null(EvilHopAssetTransformAdapter.Create(AssetHost.FromLegacy(new AssetMRKR("LEGACY", Vector3.Zero), Platform.GameCube)));
        Assert.Null(EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(new SoundGroupAsset { Id = new AssetId(0x73000099u), Name = "UNSUPPORTED_SGRP" })));

        // 1. EntityAsset (SimpleObjectAsset) + UIAsset + UIFontAsset + TriggerAsset
        var simp = new SimpleObjectAsset { Id = new AssetId(0x73000001u), Name = "SIMP" };
        var simpAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(simp));
        Assert.NotNull(simpAdapter);
        AssertCapabilities(simpAdapter, canMove: true, canRotate: true, canScale: true);
        simpAdapter.Position = new Vector3(1f, 2f, 3f);
        simpAdapter.RotationEulerDegrees = new Vector3(90f, 0f, 0f);
        simpAdapter.Scale = new Vector3(2f, 3f, 4f);
        Assert.Equal(new Vector3(1f, 2f, 3f), simpAdapter.Position);
        Assert.Equal(90f, simpAdapter.RotationEulerDegrees.X, 3);
        Assert.Equal(new Vector3(2f, 3f, 4f), simpAdapter.Scale);

        var uiAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(new UIAsset { Id = new AssetId(0x73000002u), Name = "UI" }));
        Assert.NotNull(uiAdapter);
        AssertCapabilities(uiAdapter, canMove: true, canRotate: true, canScale: true, isUi: true);

        var uiftAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(new UIFontAsset { Id = new AssetId(0x73000003u), Name = "UIFT" }));
        Assert.NotNull(uiftAdapter);
        AssertCapabilities(uiftAdapter, canMove: true, canRotate: true, canScale: true, isUi: true);

        var trig = new TriggerAsset { Id = new AssetId(0x73000004u), Name = "TRIG", Kind = TriggerAsset.Shape.Box };
        var trigAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(trig));
        Assert.NotNull(trigAdapter);
        AssertCapabilities(trigAdapter, canMove: true, canRotate: true, canScale: true, hasBoxBounds: true);
        trig.Kind = TriggerAsset.Shape.Sphere;
        AssertCapabilities(trigAdapter, canMove: true, canRotate: true, canScale: true, syncTriggerMin: true);

        // 2. CameraAsset
        var cam = EvilHopCodecParityFixtures.CreateAsset(AssetType.Camera, GameVersion.BFBB, Platform.GameCube);
        cam.Id = new AssetId(0x73000005u);
        cam.Name = "CAM";
        var camAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(cam));
        Assert.NotNull(camAdapter);
        AssertCapabilities(camAdapter, canMove: true, isCamera: true);

        // 3. VolumeAsset
        var volu = new VolumeAsset { Id = new AssetId(0x73000006u), Name = "VOLU", Shape = new VolumeAsset.Bound.Box() };
        var voluAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(volu));
        Assert.NotNull(voluAdapter);
        AssertCapabilities(voluAdapter, canMove: true, hasBoxBounds: true);

        // 4. SoundFXAsset
        var sfx = new SoundFXAsset { Id = new AssetId(0x73000007u), Name = "SFX", Positional = true, PlayFromEntity = false };
        var sfxAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(sfx));
        Assert.NotNull(sfxAdapter);
        AssertCapabilities(sfxAdapter, canMove: true, canScale: true);

        // 5. MovePointAsset
        var mvpt = new MovePointAsset { Id = new AssetId(0x73000008u), Name = "MVPT", ArenaRadius = 0f };
        var mvptAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(mvpt));
        Assert.NotNull(mvptAdapter);
        AssertCapabilities(mvptAdapter, canMove: true, canScale: false);

        // 6. MarkerAsset
        var mrkr = new MarkerAsset { Id = new AssetId(0x73000009u), Name = "MRKR" };
        var mrkrAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(mrkr));
        Assert.NotNull(mrkrAdapter);
        AssertCapabilities(mrkrAdapter, canMove: true, isMarker: true);

        // 7. LightAsset
        var lite = new LightAsset { Id = new AssetId(0x7300000Au), Name = "LITE" };
        var liteAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(lite));
        Assert.NotNull(liteAdapter);
        AssertCapabilities(liteAdapter, canMove: true);
        liteAdapter.Position = new Vector3(3f, 4f, 5f);
        Assert.Equal(new Vector3(3f, 4f, 5f), liteAdapter.Position);

        // 8. SoundEffectAsset
        var sdfx = new SoundEffectAsset { Id = new AssetId(0x7300000Bu), Name = "SDFX" };
        var sdfxAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(sdfx));
        Assert.NotNull(sdfxAdapter);
        AssertCapabilities(sdfxAdapter, canMove: true);
        sdfxAdapter.Position = new Vector3(6f, 7f, 8f);
        Assert.Equal(new Vector3(6f, 7f, 8f), sdfxAdapter.Position);

        // 9. ZipLineAsset
        var zlin = new ZipLineAsset { Id = new AssetId(0x7300000Cu), Name = "ZLIN" };
        var zlinAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(zlin, GameVersion.Incredibles));
        Assert.NotNull(zlinAdapter);
        AssertCapabilities(zlinAdapter, canMove: true);
        zlinAdapter.Position = new Vector3(9f, 10f, 11f);
        Assert.Equal(new Vector3(9f, 10f, 11f), zlinAdapter.Position);

        // 10. DuplicatorAsset
        var dupc = new DuplicatorAsset { Id = new AssetId(0x7300000Du), Name = "DUPC", Template = new DuplicatorAsset.Villain() };
        var dupcAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(dupc));
        Assert.NotNull(dupcAdapter);
        AssertCapabilities(dupcAdapter, canMove: true, canRotate: true, canScale: true);

        // 11. EnemySBDynamicAsset
        var enemy = new EnemySBStandardDynamicAsset { Id = new AssetId(0x7300000Eu), Name = "ENEMYSB" };
        var enemyAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(enemy));
        Assert.NotNull(enemyAdapter);
        AssertCapabilities(enemyAdapter, canMove: true, canRotate: true, canScale: true);
        enemyAdapter.Position = new Vector3(1f, 3f, 5f);
        enemyAdapter.RotationEulerDegrees = new Vector3(45f, 0f, 0f);
        enemyAdapter.Scale = new Vector3(2f, 2f, 2f);
        Assert.Equal(new Vector3(1f, 3f, 5f), enemyAdapter.Position);
        Assert.Equal(45f, enemyAdapter.RotationEulerDegrees.X, 3);
        Assert.Equal(new Vector3(2f, 2f, 2f), enemyAdapter.Scale);

        // 12. PointerDynamicAsset
        var pointer = new PointerDynamicAsset { Id = new AssetId(0x7300000Fu), Name = "POINTER" };
        var pointerAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(pointer));
        Assert.NotNull(pointerAdapter);
        AssertCapabilities(pointerAdapter, canMove: true, canRotate: true);
        pointerAdapter.Position = new Vector3(2f, 4f, 6f);
        pointerAdapter.RotationEulerDegrees = new Vector3(15f, 30f, 45f);
        Assert.Equal(new Vector3(2f, 4f, 6f), pointerAdapter.Position);
        Assert.Equal(new Vector3(15f, 30f, 45f), pointerAdapter.RotationEulerDegrees);

        // 13. RingDynamicAsset
        var ring = new RingDynamicAsset { Id = new AssetId(0x73000010u), Name = "RING" };
        var ringAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(ring));
        Assert.NotNull(ringAdapter);
        AssertCapabilities(ringAdapter, canMove: true, canRotate: true, canScale: true);
        ringAdapter.Position = new Vector3(7f, 8f, 9f);
        ringAdapter.RotationEulerDegrees = new Vector3(10f, 20f, 30f);
        ringAdapter.Scale = new Vector3(3f, 3f, 3f);
        Assert.Equal(new Vector3(7f, 8f, 9f), ringAdapter.Position);
        Assert.Equal(10f, ringAdapter.RotationEulerDegrees.X, precision: 4);
        Assert.Equal(20f, ringAdapter.RotationEulerDegrees.Y, precision: 4);
        Assert.Equal(30f, ringAdapter.RotationEulerDegrees.Z, precision: 4);
        Assert.Equal(MathUtil.DegreesToRadians(10f), ring.Physical.Direction.X, precision: 5);
        Assert.Equal(MathUtil.DegreesToRadians(20f), ring.Physical.Direction.Y, precision: 5);
        Assert.Equal(MathUtil.DegreesToRadians(30f), ring.Physical.Direction.Z, precision: 5);
        Assert.Equal(new Vector3(3f, 3f, 3f), ringAdapter.Scale);

        // 14. TeleportDynamicAsset
        var tele = new TeleportDynamicAsset { Id = new AssetId(0x73000011u), Name = "TELE", MarkerId = new AssetId(0u) };
        var teleAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(tele));
        Assert.NotNull(teleAdapter);
        AssertCapabilities(teleAdapter, canMove: false);

        // 15. DashTrackAsset
        var dtrk = new DashTrackAsset { Id = new AssetId(0x73000012u), Name = "DTRK" };
        var dtrkAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(dtrk, GameVersion.Incredibles));
        Assert.NotNull(dtrkAdapter);
        AssertCapabilities(dtrkAdapter, canMove: false);

        // 16. GrassMeshAsset
        var grsm = new GrassMeshAsset { Id = new AssetId(0x73000013u), Name = "GRSM" };
        var grsmAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(grsm, GameVersion.Incredibles));
        Assert.NotNull(grsmAdapter);
        AssertCapabilities(grsmAdapter, canMove: false);

        // 17. NavigationMeshAsset
        var navm = new NavigationMeshAsset { Id = new AssetId(0x73000014u), Name = "NAVM" };
        var navmAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(navm, GameVersion.Incredibles));
        Assert.NotNull(navmAdapter);
        AssertCapabilities(navmAdapter, canMove: false);
    }

    [Fact]
    public void EvilHopTransformAdapters_OnlySoundAndTeleportHoldAttachmentOrMarkerCacheFields()
    {
        var nonCachingAssets = new EvilHop.Assets.Asset[]
        {
            new SimpleObjectAsset(),
            new TriggerAsset(),
            new UIAsset(),
            new UIFontAsset(),
            EvilHopCodecParityFixtures.CreateAsset(AssetType.Camera, GameVersion.BFBB, Platform.GameCube),
            new VolumeAsset(),
            new MovePointAsset(),
            new MarkerAsset(),
            new LightAsset(),
            new SoundEffectAsset(),
            new ZipLineAsset(),
            new DuplicatorAsset(),
            new EnemySBStandardDynamicAsset(),
            new PointerDynamicAsset(),
            new RingDynamicAsset(),
            new DashTrackAsset(),
            new GrassMeshAsset(),
            new NavigationMeshAsset()
        };

        foreach (var asset in nonCachingAssets)
        {
            var adapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(asset));
            Assert.NotNull(adapter);
            var fields = GetAllInstanceFields(adapter.GetType());
            Assert.DoesNotContain(fields, f =>
                f.Name.Contains("cache", StringComparison.OrdinalIgnoreCase) ||
                f.Name.Contains("attach", StringComparison.OrdinalIgnoreCase) ||
                f.Name.Contains("marker", StringComparison.OrdinalIgnoreCase) && f.FieldType == typeof(AssetHost));
        }

        var soundAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(new SoundFXAsset()));
        var teleportAdapter = EvilHopAssetTransformAdapter.Create(CreateEvilHopHost(new TeleportDynamicAsset()));
        Assert.NotNull(soundAdapter);
        Assert.NotNull(teleportAdapter);

        Assert.Contains(GetAllInstanceFields(soundAdapter.GetType()), f => f.Name.Contains("cachedAttach", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(GetAllInstanceFields(teleportAdapter.GetType()), f => f.Name.Contains("cachedMarker", StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<FieldInfo> GetAllInstanceFields(Type type)
    {
        for (Type current = type; current != null; current = current.BaseType)
        {
            foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                yield return field;
        }
    }

    private static void AssertCapabilities(
        IAssetTransformAdapter adapter,
        bool canMove,
        bool canRotate = false,
        bool canScale = false,
        bool hasBoxBounds = false,
        bool isCamera = false,
        bool isUi = false,
        bool isMarker = false,
        bool syncTriggerMin = false)
    {
        Assert.True(adapter.IsPositionable);
        Assert.Equal(canMove, adapter.CanMove);
        Assert.Equal(canRotate, adapter.CanRotate);
        Assert.Equal(canScale, adapter.CanScale);
        Assert.Equal(hasBoxBounds, adapter.HasBoxBounds);
        Assert.Equal(isCamera, adapter.IsCamera);
        Assert.Equal(isUi, adapter.IsUiAsset);
        Assert.Equal(isMarker, adapter.IsMarker);
        Assert.Equal(syncTriggerMin, adapter.SyncTriggerMinimumWithPosition);
    }
}
