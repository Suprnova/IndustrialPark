using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using Xunit;
using EvilAssetId = EvilHop.Common.AssetId;
using EvilCollisionTableAsset = EvilHop.Assets.CollisionTableAsset;
using EvilMovePointAsset = EvilHop.Assets.MovePointAsset;
using EvilSimpleObjectAsset = EvilHop.Assets.SimpleObjectAsset;
using EvilTriggerAsset = EvilHop.Assets.TriggerAsset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.Assets;

public class EvilHopScaleHandlerTests
{
    private static Archive CreateHeadlessArchive()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static EvilHopScaleContext CreateContext(Vector3 factor) =>
        new(
            Factor: factor,
            NumFactor: new NumVector3(factor.X, factor.Y, factor.Z),
            SingleFactor: (factor.X + factor.Y + factor.Z) / 3f,
            BakeEntityUnproportionalScales: false,
            BakeNpcsVilScales: false,
            Host: HeadlessArchiveHost.Instance);

    [Fact]
    public void EvilHopSpatialScaleHandler_ScalesMovePointPosition()
    {
        var archive = CreateHeadlessArchive();
        var movePoint = new EvilMovePointAsset
        {
            Id = new EvilAssetId(0x01010101u),
            Name = "SCALE_MVPT",
            Position = new NumVector3(2f, 4f, 6f)
        };

        var mpHost = archive.AddNewAssetHost(AssetHost.FromEvilHop(movePoint, GameVersion.BFBB, Platform.GameCube), 0);

        var handler = new EvilHopSpatialScaleHandler();
        var context = CreateContext(new Vector3(2f, 3f, 4f));

        Assert.True(handler.CanScale(archive, mpHost));
        Assert.True(handler.TryApplyScale(mpHost, context));

        Assert.Equal(new NumVector3(4f, 12f, 24f), movePoint.Position);
    }

    [Fact]
    public void EvilHopEntityScaleHandler_ScalesSimpleObjectPositionAndUniformScale()
    {
        var archive = CreateHeadlessArchive();
        var simp = new EvilSimpleObjectAsset
        {
            Id = new EvilAssetId(0x03030303u),
            Name = "SCALE_SIMP",
            Position = new NumVector3(1f, 2f, 3f),
            Scale = new NumVector3(1f, 1f, 1f)
        };
        var host = archive.AddNewAssetHost(AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube), 0);

        var handler = new EvilHopEntityScaleHandler();
        var uniformContext = CreateContext(new Vector3(2f, 2f, 2f));

        Assert.True(handler.CanScale(archive, host));
        Assert.True(handler.TryApplyScale(host, uniformContext));
        Assert.Equal(new NumVector3(2f, 4f, 6f), simp.Position);
        Assert.Equal(new NumVector3(2f, 2f, 2f), simp.Scale);

        var nonUniformContext = CreateContext(new Vector3(2f, 3f, 4f));
        Assert.True(handler.TryApplyScale(host, nonUniformContext));
        Assert.Equal(new NumVector3(4f, 12f, 24f), simp.Position);
        Assert.Equal(new NumVector3(2f, 2f, 2f), simp.Scale);
    }

    [Fact]
    public void EvilHopEffectScaleHandler_ScalesEffectLightCenterAndRadius()
    {
        var archive = CreateHeadlessArchive();
        var effectLight = new EffectLightDynamicAsset
        {
            Id = new EvilAssetId(0x04040404u),
            Name = "SCALE_ELIGHT"
        };
        effectLight.Physical.Center = new NumVector3(1f, 2f, 3f);
        effectLight.Physical.Radius = 10f;
        var host = archive.AddNewAssetHost(AssetHost.FromEvilHop(effectLight, GameVersion.BFBB, Platform.GameCube), 0);

        var handler = new EvilHopEffectScaleHandler();
        var context = CreateContext(new Vector3(2f, 2f, 2f));

        Assert.True(handler.CanScale(archive, host));
        Assert.True(handler.TryApplyScale(host, context));
        Assert.Equal(new NumVector3(2f, 4f, 6f), effectLight.Physical.Center);
        Assert.Equal(20f, effectLight.Physical.Radius);
    }

    [Fact]
    public void EvilHopScaleDispatcher_DispatchesInOrderAndSkipsUnsupportedAssets()
    {
        var archive = CreateHeadlessArchive();
        var trigger = new EvilTriggerAsset
        {
            Id = new EvilAssetId(0x05050505u),
            Name = "DISP_TRIG",
            Position = new NumVector3(1f, 2f, 3f)
        };
        var collisionTable = new EvilCollisionTableAsset { Id = new EvilAssetId(0x06060606u), Name = "DISP_COLT" };

        var trigHost = archive.AddNewAssetHost(AssetHost.FromEvilHop(trigger, GameVersion.BFBB, Platform.GameCube), 0);
        var coltHost = archive.AddNewAssetHost(AssetHost.FromEvilHop(collisionTable, GameVersion.BFBB, Platform.GameCube), 0);

        var dispatcher = EvilHopScaleDispatcher.Default;
        var context = CreateContext(new Vector3(2f, 2f, 2f));

        Assert.True(dispatcher.IsScalable(archive, trigHost));
        Assert.False(dispatcher.IsScalable(archive, coltHost));
        Assert.True(dispatcher.TryApplyScale(trigHost, context));
        Assert.Equal(new NumVector3(2f, 4f, 6f), trigger.Position);
    }

    [Fact]
    public void ArchiveScaleSnapshotService_CapturesPreparesAndAppliesScaleToEvilHopAssets()
    {
        var archive = CreateHeadlessArchive();
        var movePoint = new EvilMovePointAsset
        {
            Id = new EvilAssetId(0x07070707u),
            Name = "SNAP_MVPT",
            Position = new NumVector3(3f, 6f, 9f)
        };
        archive.AddNewAssetHost(AssetHost.FromEvilHop(movePoint, GameVersion.BFBB, Platform.GameCube), 0);

        var service = ArchiveScaleSnapshotService.Default;
        var snapshot = service.CaptureApplyScaleSnapshot(
            archive,
            new Vector3(2f, 2f, 2f),
            [AssetType.MovePoint]);

        var prepared = ArchiveScaleSnapshotService.PrepareApplyScale(snapshot);
        var modified = service.ApplyPreparedScale(archive, prepared);

        Assert.Single(modified);
        Assert.Equal(new NumVector3(6f, 12f, 18f), movePoint.Position);
    }

    [Fact]
    public void EvilHopSpatialScaleHandler_ScalesSoundGroupRadii_AndScalableAssetTypesIncludesSoundGroup()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.Incredibles,
            DateTime.UnixEpoch,
            "TEST_SGRP",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        try
        {
            archive.AddLayer(LayerType.Default);
            var sgrpHost = LogicAssetHostTestFixtures.CreateSoundGroupHost(
                "SCALE_SGRP",
                innerRadius: 4f,
                outerRadius: 16f,
                game: GameVersion.Incredibles,
                platform: Platform.GameCube);
            archive.AddNewAssetHost(sgrpHost, 0);

            var scalableTypes = ArchiveModelTransformer.ScalableAssetTypesOnArchive(archive);
            Assert.Contains(AssetType.SoundGroup, scalableTypes);

            ArchiveModelTransformer.ApplyScale(archive, new Vector3(2f, 2f, 2f));

            var sgrp = Assert.IsType<SoundGroupAsset>(archive.GetHost(sgrpHost.AssetID).EvilHopAsset);
            Assert.Equal(8f, sgrp.InnerRadius);
            Assert.Equal(32f, sgrp.OuterRadius);
        }
        finally
        {
            archive.Dispose();
        }
    }
}
