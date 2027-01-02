using EvilHop.Assets;
using EvilHop.Primitives;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Gizmos;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.Rendering;
using EvilArchive = EvilHop.Archive;
using NumVector3 = System.Numerics.Vector3;
using SharpVector3 = SharpDX.Vector3;

namespace IndustrialParkTest.Assets;

public class EvilHopPolymorphicSubtypeConverterTests
{
    private static void AssertZeroDiagnosticsRoundTrip(AssetRecord record, GameVersion game, Platform platform)
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc), "poly");
        var container = new ArchiveContainer(
            game,
            platform,
            package,
            [record],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [record.AssetID], DebugValue = -1 }],
            hipb: new ArchiveHipbMetadata());

        byte[] archiveBytes = adapter.SaveToBytes(container, includeHipb: false);
        using var stream = new MemoryStream(archiveBytes);
        var reloadedArchive = EvilArchive.Load(stream, Serializer.Create(game, platform));
        var view = reloadedArchive.ReadAssets();

        Assert.Empty(view.Diagnostics);
        var reloadedAsset = Assert.Single(view.Layers.SelectMany(l => l.Assets), a => a.Id.Value == record.AssetID);
        Assert.Equal(SupportState.Typed, reloadedAsset.Support);
    }

    [Fact]
    public void Converters_ReportExclusiveStandardValues_ExactOptionCounts_AndMetadataRules()
    {
        AssetMetadataRegistration.EnsureRegistered();
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(typeof(PlatformAsset));
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(typeof(ParticleEmitterAsset));
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(typeof(VolumeAsset));
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(typeof(ButtonAsset));
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(typeof(PendulumAsset));

        var platMotionProp = TypeDescriptor.GetProperties(typeof(PlatformAsset))[nameof(PlatformAsset.Motion)];
        var pareShapeProp = TypeDescriptor.GetProperties(typeof(ParticleEmitterAsset))[nameof(ParticleEmitterAsset.Shape)];
        var pareKindProp = TypeDescriptor.GetProperties(typeof(ParticleEmitterAsset))[nameof(ParticleEmitterAsset.Kind)];
        var voluShapeProp = TypeDescriptor.GetProperties(typeof(VolumeAsset))[nameof(VolumeAsset.Shape)];

        Assert.NotNull(platMotionProp);
        Assert.NotNull(pareShapeProp);
        Assert.NotNull(pareKindProp);
        Assert.NotNull(voluShapeProp);

        Assert.IsType<EvilHopPlatformMotionConverter>(platMotionProp.Converter);
        Assert.IsType<EvilHopParticleEmitterShapeConverter>(pareShapeProp.Converter);
        Assert.IsType<EvilHopVolumeBoundConverter>(voluShapeProp.Converter);

        foreach (var prop in new[] { platMotionProp, pareShapeProp, pareKindProp, voluShapeProp })
        {
            var refreshAttr = prop.Attributes[typeof(RefreshPropertiesAttribute)] as RefreshPropertiesAttribute;
            Assert.NotNull(refreshAttr);
            Assert.Equal(RefreshProperties.All, refreshAttr.RefreshProperties);
        }

        foreach (var (prop, expectedCount) in new (PropertyDescriptor Prop, int Count)[]
        {
            (platMotionProp, 14),
            (pareShapeProp, 10),
            (voluShapeProp, 3)
        })
        {
            Assert.True(prop.Converter.GetStandardValuesSupported());
            Assert.True(prop.Converter.GetStandardValuesExclusive());
            Assert.True(prop.Converter.CanConvertFrom(typeof(string)));
            Assert.True(prop.Converter.CanConvertTo(typeof(string)));
            Assert.Equal(expectedCount, prop.Converter.GetStandardValues().Count);
            Assert.Equal("(None)", prop.Converter.ConvertToInvariantString(null));
            Assert.Empty(prop.Converter.GetProperties(null));
            Assert.Throws<FormatException>((Action)(() => prop.Converter.ConvertFromInvariantString("NotARealSubtype")));
        }

        // IPlatformAsset.PlatformType is hidden from browsable PlatformAsset.Physical child properties
        var plat = new PlatformAsset();
        var platPhysicalProp = TypeDescriptor.GetProperties(plat)["Physical"];
        Assert.NotNull(platPhysicalProp);
        var physicalChildren = platPhysicalProp.Converter.GetProperties(
            context: null,
            plat.Physical,
            [BrowsableAttribute.Yes]);
        Assert.Null(physicalChildren[nameof(EvilHop.Assets.Physical.IPlatformAsset.PlatformType)]);

        // Concrete motion properties on ButtonAsset and PendulumAsset must NOT receive EvilHopPlatformMotionConverter
        var buttonMotionProp = TypeDescriptor.GetProperties(typeof(ButtonAsset))[nameof(ButtonAsset.Motion)];
        var pendulumMotionProp = TypeDescriptor.GetProperties(typeof(PendulumAsset))[nameof(PendulumAsset.Motion)];
        Assert.NotNull(buttonMotionProp);
        Assert.NotNull(pendulumMotionProp);
        Assert.IsNotType<EvilHopPlatformMotionConverter>(buttonMotionProp.Converter);
        Assert.IsNotType<EvilHopPlatformMotionConverter>(pendulumMotionProp.Converter);
        Assert.False(buttonMotionProp.Converter.GetStandardValuesSupported());
        Assert.False(pendulumMotionProp.Converter.GetStandardValuesSupported());
    }

    [Fact]
    public void PlatformAsset_All14MotionSubtypes_SwitchSyncDisplayMetadataAndRoundTripInBFBB()
    {
        AssetMetadataRegistration.EnsureRegistered();
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(typeof(PlatformAsset));

        var plat = new PlatformAsset
        {
            Id = new AssetId(0x61000001u),
            Name = "PLAT_POLY_TEST"
        };
        plat.Physical.ModelId = new AssetId(0x12345678u);
        var host = AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);

        var motionProp = TypeDescriptor.GetProperties(plat)[nameof(PlatformAsset.Motion)];
        Assert.NotNull(motionProp);

        (string Name, Type ExpectedType, PlatformType ExpectedPlatformType, string ExpectedDisplaySubtype)[] cases =
        [
            ("ExtendRetract", typeof(EntityMotion.ExtendRetract), PlatformType.ExtendRetract, "ExtendRetract"),
            ("Orbit", typeof(EntityMotion.Orbit), PlatformType.Orbit, "Orbit"),
            ("Spline", typeof(EntityMotion.Spline), PlatformType.Spline, "Spline"),
            ("MovePoint", typeof(EntityMotion.MovePoint), PlatformType.MovePoint, "MovePoint"),
            ("Mechanism", typeof(EntityMotion.Mechanism), PlatformType.Mechanism, "Mechanism"),
            ("Pendulum", typeof(EntityMotion.Pendulum), PlatformType.Pendulum, "Pendulum"),
            ("ConveyorBelt", typeof(PlatformMotion.ConveyorBelt), PlatformType.ConveyorBelt, "ConveyorBelt"),
            ("Falling", typeof(PlatformMotion.Falling), PlatformType.Falling, "FallingPlatform"),
            ("ForwardReturn", typeof(PlatformMotion.ForwardReturn), PlatformType.ForwardReturn, "FR"),
            ("Breakaway", typeof(PlatformMotion.Breakaway), PlatformType.Breakaway, "BreakawayPlatform"),
            ("Springboard", typeof(PlatformMotion.Springboard), PlatformType.Springboard, "Springboard"),
            ("TeeterTotter", typeof(PlatformMotion.TeeterTotter), PlatformType.TeeterTotter, "TeeterTotter"),
            ("Paddle", typeof(PlatformMotion.Paddle), PlatformType.Paddle, "Paddle"),
            ("FullyManipulable", typeof(PlatformMotion.FullyManipulable), PlatformType.FullyManipulable, "FullyManipulable")
        ];

        static string FormatId(uint id) => $"ID_{id:X8}";

        foreach (var (name, expectedType, expectedPlatformType, expectedDisplaySubtype) in cases)
        {
            object converted = motionProp.Converter.ConvertFromInvariantString(name);
            Assert.IsType(expectedType, converted);
            Assert.Equal(name, motionProp.Converter.ConvertToInvariantString(converted));

            motionProp.SetValue(plat, converted);
            Assert.IsType(expectedType, plat.Motion);
            Assert.Equal(expectedPlatformType, plat.Physical.PlatformType);
            Assert.Equal(expectedDisplaySubtype, AssetHostDisplayMetadata.GetIconSubtype(host));
            Assert.Equal($"{expectedDisplaySubtype} ID_12345678", AssetHostDisplayMetadata.FormatInfo(host, FormatId));

            AssetRecord record = host.ToAssetRecord(GameVersion.BFBB, Platform.GameCube);
            AssertZeroDiagnosticsRoundTrip(record, GameVersion.BFBB, Platform.GameCube);

            AssetHost reloadedHost = AssetHost.FromRecord(record, preferEvilHop: true);
            var reloadedPlat = Assert.IsType<PlatformAsset>(reloadedHost.EvilHopAsset);
            Assert.Equal(expectedPlatformType, reloadedPlat.Physical.PlatformType);
            Assert.IsType(expectedType, reloadedPlat.Motion);
        }
    }

    [Fact]
    public void ParticleEmitterAsset_All10ShapesAnd17Kinds_SyncBidirectionallyPreserveCompatibleAndRoundTripInBFBB()
    {
        AssetMetadataRegistration.EnsureRegistered();
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(typeof(ParticleEmitterAsset));

        var emitter = new ParticleEmitterAsset
        {
            Id = new AssetId(0x62000001u),
            Name = "PARE_POLY_TEST"
        };
        var props = TypeDescriptor.GetProperties(emitter);
        var shapeProp = props[nameof(ParticleEmitterAsset.Shape)];
        var kindProp = props[nameof(ParticleEmitterAsset.Kind)];
        Assert.NotNull(shapeProp);
        Assert.NotNull(kindProp);

        // 1. Switching Shape directly sets default Kind when incompatible
        (string Name, Type ExpectedShapeType, ParticleEmitterAsset.ShapeKind DefaultKind)[] shapeCases =
        [
            ("Point", typeof(ParticleEmitterShape.Point), ParticleEmitterAsset.ShapeKind.Point),
            ("Circle", typeof(ParticleEmitterShape.Circle), ParticleEmitterAsset.ShapeKind.Circle),
            ("Rectangle", typeof(ParticleEmitterShape.Rectangle), ParticleEmitterAsset.ShapeKind.Rect),
            ("Line", typeof(ParticleEmitterShape.Line), ParticleEmitterAsset.ShapeKind.Line),
            ("Volume", typeof(ParticleEmitterShape.Volume), ParticleEmitterAsset.ShapeKind.Volume),
            ("Sphere", typeof(ParticleEmitterShape.Sphere), ParticleEmitterAsset.ShapeKind.Sphere),
            ("OffsetPoint", typeof(ParticleEmitterShape.OffsetPoint), ParticleEmitterAsset.ShapeKind.OffsetPoint),
            ("Cylinder", typeof(ParticleEmitterShape.Cylinder), ParticleEmitterAsset.ShapeKind.VCylEdge),
            ("EntityBone", typeof(ParticleEmitterShape.EntityBone), ParticleEmitterAsset.ShapeKind.EntityBone),
            ("EntityBound", typeof(ParticleEmitterShape.EntityBound), ParticleEmitterAsset.ShapeKind.EntityBound)
        ];

        foreach (var (name, expectedShapeType, defaultKind) in shapeCases)
        {
            object converted = shapeProp.Converter.ConvertFromInvariantString(name);
            Assert.IsType(expectedShapeType, converted);
            Assert.Equal(name, shapeProp.Converter.ConvertToInvariantString(converted));

            shapeProp.SetValue(emitter, converted);
            Assert.IsType(expectedShapeType, emitter.Shape);
            Assert.Equal(defaultKind, emitter.Kind);
        }

        // 2. Switching Kind through all 17 values syncs Shape and round-trips in BFBB with zero diagnostics
        (ParticleEmitterAsset.ShapeKind Kind, Type ExpectedShapeType)[] all17Kinds =
        [
            (ParticleEmitterAsset.ShapeKind.Point, typeof(ParticleEmitterShape.Point)),
            (ParticleEmitterAsset.ShapeKind.CircleEdge, typeof(ParticleEmitterShape.Circle)),
            (ParticleEmitterAsset.ShapeKind.Circle, typeof(ParticleEmitterShape.Circle)),
            (ParticleEmitterAsset.ShapeKind.RectEdge, typeof(ParticleEmitterShape.Rectangle)),
            (ParticleEmitterAsset.ShapeKind.Rect, typeof(ParticleEmitterShape.Rectangle)),
            (ParticleEmitterAsset.ShapeKind.Line, typeof(ParticleEmitterShape.Line)),
            (ParticleEmitterAsset.ShapeKind.Volume, typeof(ParticleEmitterShape.Volume)),
            (ParticleEmitterAsset.ShapeKind.SphereEdge1, typeof(ParticleEmitterShape.Sphere)),
            (ParticleEmitterAsset.ShapeKind.Sphere, typeof(ParticleEmitterShape.Sphere)),
            (ParticleEmitterAsset.ShapeKind.OffsetPoint, typeof(ParticleEmitterShape.OffsetPoint)),
            (ParticleEmitterAsset.ShapeKind.SphereEdge2, typeof(ParticleEmitterShape.Sphere)),
            (ParticleEmitterAsset.ShapeKind.SphereEdge3, typeof(ParticleEmitterShape.Sphere)),
            (ParticleEmitterAsset.ShapeKind.VCylEdge, typeof(ParticleEmitterShape.Cylinder)),
            (ParticleEmitterAsset.ShapeKind.OCircleEdge, typeof(ParticleEmitterShape.Circle)),
            (ParticleEmitterAsset.ShapeKind.OCircle, typeof(ParticleEmitterShape.Circle)),
            (ParticleEmitterAsset.ShapeKind.EntityBone, typeof(ParticleEmitterShape.EntityBone)),
            (ParticleEmitterAsset.ShapeKind.EntityBound, typeof(ParticleEmitterShape.EntityBound))
        ];

        var host = AssetHost.FromEvilHop(emitter, GameVersion.BFBB, Platform.GameCube);
        foreach (var (kind, expectedShapeType) in all17Kinds)
        {
            kindProp.SetValue(emitter, kind);
            Assert.Equal(kind, emitter.Kind);
            Assert.IsType(expectedShapeType, emitter.Shape);

            // Round-trip preserves the exact ShapeKind variant (never clobbered by pre-serialization sync)
            AssetRecord record = host.ToAssetRecord(GameVersion.BFBB, Platform.GameCube);
            Assert.Equal(kind, emitter.Kind);
            AssertZeroDiagnosticsRoundTrip(record, GameVersion.BFBB, Platform.GameCube);

            AssetHost reloadedHost = AssetHost.FromRecord(record, preferEvilHop: true);
            var reloadedEmitter = Assert.IsType<ParticleEmitterAsset>(reloadedHost.EvilHopAsset);
            Assert.Equal(kind, reloadedEmitter.Kind);
            Assert.IsType(expectedShapeType, reloadedEmitter.Shape);
        }

        // 3. Compatible Kind variant changes preserve the existing Shape instance and field values
        kindProp.SetValue(emitter, ParticleEmitterAsset.ShapeKind.Circle);
        var circle = Assert.IsType<ParticleEmitterShape.Circle>(emitter.Shape);
        circle.Radius = 12.5f;
        circle.Deflection = 0.75f;

        foreach (var variant in new[]
        {
            ParticleEmitterAsset.ShapeKind.CircleEdge,
            ParticleEmitterAsset.ShapeKind.OCircleEdge,
            ParticleEmitterAsset.ShapeKind.OCircle
        })
        {
            kindProp.SetValue(emitter, variant);
            Assert.Same(circle, emitter.Shape);
            Assert.Equal(12.5f, circle.Radius);
            Assert.Equal(0.75f, circle.Deflection);
            Assert.Equal(variant, emitter.Kind);
        }

        // Re-selecting Circle shape via PropertyGrid preserves OCircle Kind and Circle instance
        shapeProp.SetValue(emitter, shapeProp.Converter.ConvertFromInvariantString("Circle"));
        Assert.Same(circle, emitter.Shape);
        Assert.Equal(ParticleEmitterAsset.ShapeKind.OCircle, emitter.Kind);

        // Compatible Rectangle variants preserve Rectangle instance
        kindProp.SetValue(emitter, ParticleEmitterAsset.ShapeKind.Rect);
        var rect = Assert.IsType<ParticleEmitterShape.Rectangle>(emitter.Shape);
        rect.XLength = 4.5f;
        rect.ZLength = 7.25f;
        kindProp.SetValue(emitter, ParticleEmitterAsset.ShapeKind.RectEdge);
        Assert.Same(rect, emitter.Shape);
        Assert.Equal(4.5f, rect.XLength);
        Assert.Equal(7.25f, rect.ZLength);

        // Compatible Sphere variants preserve Sphere instance
        kindProp.SetValue(emitter, ParticleEmitterAsset.ShapeKind.Sphere);
        var sphere = Assert.IsType<ParticleEmitterShape.Sphere>(emitter.Shape);
        sphere.Radius = 9.5f;
        foreach (var variant in new[]
        {
            ParticleEmitterAsset.ShapeKind.SphereEdge1,
            ParticleEmitterAsset.ShapeKind.SphereEdge2,
            ParticleEmitterAsset.ShapeKind.SphereEdge3
        })
        {
            kindProp.SetValue(emitter, variant);
            Assert.Same(sphere, emitter.Shape);
            Assert.Equal(9.5f, sphere.Radius);
        }
    }

    [Fact]
    public void VolumeAsset_All3BoundSubtypes_SwitchRoundTripInROTUAndUpdateTransformAndRenderAdapters()
    {
        AssetMetadataRegistration.EnsureRegistered();
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(typeof(VolumeAsset));

        var volu = new VolumeAsset
        {
            Id = new AssetId(0x63000001u),
            Name = "VOLU_POLY_TEST"
        };
        var host = AssetHost.FromEvilHop(volu, GameVersion.ROTU, Platform.GameCube);
        var shapeProp = TypeDescriptor.GetProperties(volu)[nameof(VolumeAsset.Shape)];
        Assert.NotNull(shapeProp);

        var transformAdapter = new EvilHopVolumeTransformAdapter(host, volu);
        var renderAdapter = new EvilHopVoluRenderAdapter(host, volu);

        // Box
        shapeProp.SetValue(volu, shapeProp.Converter.ConvertFromInvariantString("Box"));
        var box = Assert.IsType<VolumeAsset.Bound.Box>(volu.Shape);
        box.Lower = new NumVector3(1f, 2f, 3f);
        box.Upper = new NumVector3(5f, 6f, 7f);
        box.Center = new NumVector3(3f, 4f, 5f);

        Assert.True(transformAdapter.CanMove);
        Assert.True(transformAdapter.HasBoxBounds);
        Assert.Equal(new SharpVector3(3f, 4f, 5f), transformAdapter.Position);
        Assert.Equal((new SharpVector3(1f, 2f, 3f), new SharpVector3(5f, 6f, 7f)), transformAdapter.BoxBounds);
        renderAdapter.CalculateTransformation(renderer: null);
        Assert.Equal(0f, renderAdapter.GetDistanceFrom(new SharpVector3(3f, 4f, 5f)), 4);

        AssetRecord boxRecord = host.ToAssetRecord(GameVersion.ROTU, Platform.GameCube);
        AssertZeroDiagnosticsRoundTrip(boxRecord, GameVersion.ROTU, Platform.GameCube);
        var reloadedBoxVolu = Assert.IsType<VolumeAsset>(AssetHost.FromRecord(boxRecord, preferEvilHop: true).EvilHopAsset);
        Assert.IsType<VolumeAsset.Bound.Box>(reloadedBoxVolu.Shape);

        // Sphere
        shapeProp.SetValue(volu, shapeProp.Converter.ConvertFromInvariantString("Sphere"));
        var sphere = Assert.IsType<VolumeAsset.Bound.Sphere>(volu.Shape);
        sphere.Center = new NumVector3(10f, 20f, 30f);
        sphere.Radius = 4f;

        Assert.True(transformAdapter.CanMove);
        Assert.False(transformAdapter.HasBoxBounds);
        Assert.Equal(new SharpVector3(10f, 20f, 30f), transformAdapter.Position);
        renderAdapter.CalculateTransformation(renderer: null);
        Assert.Equal(6f, renderAdapter.GetDistanceFrom(new SharpVector3(20f, 20f, 30f)), 4);

        AssetRecord sphereRecord = host.ToAssetRecord(GameVersion.ROTU, Platform.GameCube);
        AssertZeroDiagnosticsRoundTrip(sphereRecord, GameVersion.ROTU, Platform.GameCube);
        var reloadedSphereVolu = Assert.IsType<VolumeAsset>(AssetHost.FromRecord(sphereRecord, preferEvilHop: true).EvilHopAsset);
        Assert.IsType<VolumeAsset.Bound.Sphere>(reloadedSphereVolu.Shape);

        // Cylinder
        shapeProp.SetValue(volu, shapeProp.Converter.ConvertFromInvariantString("Cylinder"));
        var cylinder = Assert.IsType<VolumeAsset.Bound.Cylinder>(volu.Shape);
        cylinder.Center = new NumVector3(-4f, 8f, 12f);
        cylinder.Radius = 3f;
        cylinder.Height = 6f;

        Assert.True(transformAdapter.CanMove);
        Assert.False(transformAdapter.HasBoxBounds);
        Assert.Equal(new SharpVector3(-4f, 8f, 12f), transformAdapter.Position);
        var cylBounds = transformAdapter.GetFallbackBoundingBox();
        Assert.Equal(new SharpVector3(-7f, 2f, 9f), cylBounds.Minimum);
        Assert.Equal(new SharpVector3(-1f, 14f, 15f), cylBounds.Maximum);
        renderAdapter.CalculateTransformation(renderer: null);

        AssetRecord cylRecord = host.ToAssetRecord(GameVersion.ROTU, Platform.GameCube);
        AssertZeroDiagnosticsRoundTrip(cylRecord, GameVersion.ROTU, Platform.GameCube);
        var reloadedCylVolu = Assert.IsType<VolumeAsset>(AssetHost.FromRecord(cylRecord, preferEvilHop: true).EvilHopAsset);
        Assert.IsType<VolumeAsset.Bound.Cylinder>(reloadedCylVolu.Shape);
    }

    [Fact]
    public void AllThreeAssets_IsolateMultiSelect_PreserveSameSubtype_AllowDirectSet_HandleNull_AndPreSyncOnSave()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // PlatformAsset multi-select isolation, same-subtype preservation, direct SetValue, null safety, pre-serialization sync
        var plat1 = new PlatformAsset { Id = new AssetId(0x64000001u), Name = "PLAT_1" };
        var plat2 = new PlatformAsset { Id = new AssetId(0x64000002u), Name = "PLAT_2" };
        var platWrap1 = DynamicTypeDescriptor.Create(plat1);
        var platWrap2 = DynamicTypeDescriptor.Create(plat2);
        var platMotionProp = TypeDescriptor.GetProperties(platWrap1)[nameof(PlatformAsset.Motion)];

        object convertedConveyor = platMotionProp.Converter.ConvertFromInvariantString("ConveyorBelt");
        platMotionProp.SetValue(platWrap1, convertedConveyor);
        platMotionProp.SetValue(platWrap2, convertedConveyor);

        var conv1 = Assert.IsType<PlatformMotion.ConveyorBelt>(plat1.Motion);
        var conv2 = Assert.IsType<PlatformMotion.ConveyorBelt>(plat2.Motion);
        Assert.NotSame(conv1, conv2);
        conv1.Speed = 11.5f;
        Assert.Equal(0f, conv2.Speed);

        // Re-selecting same subtype preserves instance + field values and re-syncs PlatformType
        plat1.Physical.PlatformType = PlatformType.ExtendRetract;
        platMotionProp.SetValue(platWrap1, platMotionProp.Converter.ConvertFromInvariantString("ConveyorBelt"));
        Assert.Same(conv1, plat1.Motion);
        Assert.Equal(11.5f, conv1.Speed);
        Assert.Equal(PlatformType.ConveyorBelt, plat1.Physical.PlatformType);

        // Direct programmatic SetValue replaces instance normally
        var customConveyor = new PlatformMotion.ConveyorBelt { Speed = 22.5f };
        platMotionProp.SetValue(platWrap1, customConveyor);
        Assert.Same(customConveyor, plat1.Motion);

        // Null leaves Physical.PlatformType unchanged
        plat1.Physical.PlatformType = PlatformType.Springboard;
        platMotionProp.SetValue(platWrap1, null);
        Assert.Null(plat1.Motion);
        Assert.Equal(PlatformType.Springboard, plat1.Physical.PlatformType);

        // Direct property mutation followed by ToAssetRecord triggers pre-serialization sync
        plat1.Motion = new PlatformMotion.TeeterTotter();
        plat1.Physical.PlatformType = PlatformType.ExtendRetract;
        var platHost = AssetHost.FromEvilHop(plat1, GameVersion.BFBB, Platform.GameCube);
        AssetRecord platRecord = platHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube);
        Assert.Equal(PlatformType.TeeterTotter, plat1.Physical.PlatformType);
        var reloadedPlat = Assert.IsType<PlatformAsset>(AssetHost.FromRecord(platRecord, preferEvilHop: true).EvilHopAsset);
        Assert.IsType<PlatformMotion.TeeterTotter>(reloadedPlat.Motion);

        // ParticleEmitterAsset multi-select isolation, same-subtype preservation, direct SetValue, null safety, pre-serialization sync
        var pare1 = new ParticleEmitterAsset { Id = new AssetId(0x64000011u), Name = "PARE_1" };
        var pare2 = new ParticleEmitterAsset { Id = new AssetId(0x64000012u), Name = "PARE_2" };
        var pareWrap1 = DynamicTypeDescriptor.Create(pare1);
        var pareWrap2 = DynamicTypeDescriptor.Create(pare2);
        var pareShapeProp = TypeDescriptor.GetProperties(pareWrap1)[nameof(ParticleEmitterAsset.Shape)];

        object convertedSphere = pareShapeProp.Converter.ConvertFromInvariantString("Sphere");
        pareShapeProp.SetValue(pareWrap1, convertedSphere);
        pareShapeProp.SetValue(pareWrap2, convertedSphere);

        var sph1 = Assert.IsType<ParticleEmitterShape.Sphere>(pare1.Shape);
        var sph2 = Assert.IsType<ParticleEmitterShape.Sphere>(pare2.Shape);
        Assert.NotSame(sph1, sph2);
        sph1.Radius = 8.25f;
        Assert.Equal(0f, sph2.Radius);

        // Re-selecting Sphere preserves instance and compatible Kind variant
        pare1.Kind = ParticleEmitterAsset.ShapeKind.SphereEdge2;
        pareShapeProp.SetValue(pareWrap1, pareShapeProp.Converter.ConvertFromInvariantString("Sphere"));
        Assert.Same(sph1, pare1.Shape);
        Assert.Equal(8.25f, sph1.Radius);
        Assert.Equal(ParticleEmitterAsset.ShapeKind.SphereEdge2, pare1.Kind);

        // Direct programmatic SetValue replaces instance
        var customSphere = new ParticleEmitterShape.Sphere { Radius = 15.5f };
        pareShapeProp.SetValue(pareWrap1, customSphere);
        Assert.Same(customSphere, pare1.Shape);

        // Null leaves Kind unchanged
        pare1.Kind = ParticleEmitterAsset.ShapeKind.OCircleEdge;
        pareShapeProp.SetValue(pareWrap1, null);
        Assert.Null(pare1.Shape);
        Assert.Equal(ParticleEmitterAsset.ShapeKind.OCircleEdge, pare1.Kind);

        // Direct property mutation followed by ToAssetRecord syncs incompatible Kind
        pare1.Shape = new ParticleEmitterShape.Cylinder { Radius = 2f, Height = 5f };
        pare1.Kind = ParticleEmitterAsset.ShapeKind.Point;
        var pareHost = AssetHost.FromEvilHop(pare1, GameVersion.BFBB, Platform.GameCube);
        AssetRecord pareRecord = pareHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube);
        Assert.Equal(ParticleEmitterAsset.ShapeKind.VCylEdge, pare1.Kind);
        var reloadedPare = Assert.IsType<ParticleEmitterAsset>(AssetHost.FromRecord(pareRecord, preferEvilHop: true).EvilHopAsset);
        Assert.IsType<ParticleEmitterShape.Cylinder>(reloadedPare.Shape);
        Assert.Equal(ParticleEmitterAsset.ShapeKind.VCylEdge, reloadedPare.Kind);

        // VolumeAsset multi-select isolation, same-subtype preservation, direct SetValue, null safety
        var volu1 = new VolumeAsset { Id = new AssetId(0x64000021u), Name = "VOLU_1" };
        var volu2 = new VolumeAsset { Id = new AssetId(0x64000022u), Name = "VOLU_2" };
        var voluWrap1 = DynamicTypeDescriptor.Create(volu1);
        var voluWrap2 = DynamicTypeDescriptor.Create(volu2);
        var voluShapeProp = TypeDescriptor.GetProperties(voluWrap1)[nameof(VolumeAsset.Shape)];

        object convertedVolSphere = voluShapeProp.Converter.ConvertFromInvariantString("Sphere");
        voluShapeProp.SetValue(voluWrap1, convertedVolSphere);
        voluShapeProp.SetValue(voluWrap2, convertedVolSphere);

        var vs1 = Assert.IsType<VolumeAsset.Bound.Sphere>(volu1.Shape);
        var vs2 = Assert.IsType<VolumeAsset.Bound.Sphere>(volu2.Shape);
        Assert.NotSame(vs1, vs2);
        vs1.Radius = 6.5f;
        Assert.Equal(0f, vs2.Radius);

        voluShapeProp.SetValue(voluWrap1, voluShapeProp.Converter.ConvertFromInvariantString("Sphere"));
        Assert.Same(vs1, volu1.Shape);
        Assert.Equal(6.5f, vs1.Radius);

        var customVolSphere = new VolumeAsset.Bound.Sphere { Radius = 14f };
        voluShapeProp.SetValue(voluWrap1, customVolSphere);
        Assert.Same(customVolSphere, volu1.Shape);

        voluShapeProp.SetValue(voluWrap1, null);
        Assert.Null(volu1.Shape);
    }

    [Fact]
    public void LaserBeamDynamicAsset_ColorAnimationConverter_SyncsDiscriminatorIsolatesMultiSelectAndRoundTrips()
    {
        AssetMetadataRegistration.EnsureRegistered();
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(typeof(LaserBeamDynamicAsset));

        PropertyDescriptor colorAnimProp = TypeDescriptor.GetProperties(typeof(LaserBeamDynamicAsset))[nameof(LaserBeamDynamicAsset.ColorAnimation)];
        Assert.NotNull(colorAnimProp);
        Assert.IsType<EvilHopLaserBeamColorAnimationConverter>(colorAnimProp.Converter);

        var refreshAttr = colorAnimProp.Attributes[typeof(RefreshPropertiesAttribute)] as RefreshPropertiesAttribute;
        Assert.NotNull(refreshAttr);
        Assert.Equal(RefreshProperties.All, refreshAttr.RefreshProperties);

        Assert.True(colorAnimProp.Converter.GetStandardValuesSupported());
        Assert.True(colorAnimProp.Converter.GetStandardValuesExclusive());
        Assert.True(colorAnimProp.Converter.CanConvertFrom(typeof(string)));
        Assert.True(colorAnimProp.Converter.CanConvertTo(typeof(string)));
        string[] standardNames = colorAnimProp.Converter.GetStandardValues().Cast<string>().ToArray();
        Assert.Equal(["None", "Pulse", "Flicker"], standardNames);
        Assert.Equal("(None)", colorAnimProp.Converter.ConvertToInvariantString(null));
        Assert.Empty(colorAnimProp.Converter.GetProperties(null));
        Assert.Throws<FormatException>(() => colorAnimProp.Converter.ConvertFromInvariantString("NotARealColorAnim"));

        // ILaserBeamDynamicAsset.ColorAnimType is hidden from browsable Physical child properties
        var laser = new LaserBeamDynamicAsset
        {
            Id = new AssetId(0x65000001u),
            Name = "LASER_POLY_TEST"
        };
        laser.Physical.Version = 2; // Incredibles v2
        PropertyDescriptor laserPhysicalProp = TypeDescriptor.GetProperties(laser)[nameof(LaserBeamDynamicAsset.Physical)];
        Assert.NotNull(laserPhysicalProp);
        PropertyDescriptorCollection physicalChildren = laserPhysicalProp.Converter.GetProperties(
            context: null,
            laser.Physical,
            [BrowsableAttribute.Yes]);
        Assert.Null(physicalChildren[nameof(EvilHop.Assets.Physical.ILaserBeamDynamicAsset.ColorAnimType)]);

        // Switch across all 3 subtypes, sync ColorAnimType, and round-trip with zero diagnostics
        var host = AssetHost.FromEvilHop(laser, GameVersion.Incredibles, Platform.GameCube);
        (string Name, Type ExpectedType, byte ExpectedDiscriminator)[] cases =
        [
            ("None", typeof(LaserBeamDynamicAsset.ColorAnimationData.None), 0),
            ("Pulse", typeof(LaserBeamDynamicAsset.ColorAnimationData.Pulse), 1),
            ("Flicker", typeof(LaserBeamDynamicAsset.ColorAnimationData.Flicker), 2)
        ];

        foreach (var (name, expectedType, expectedDiscriminator) in cases)
        {
            object converted = colorAnimProp.Converter.ConvertFromInvariantString(name);
            Assert.IsType(expectedType, converted);
            Assert.Equal(name, colorAnimProp.Converter.ConvertToInvariantString(converted));

            colorAnimProp.SetValue(laser, converted);
            Assert.IsType(expectedType, laser.ColorAnimation);
            Assert.Equal(expectedDiscriminator, laser.Physical.ColorAnimType);

            AssetRecord record = host.ToAssetRecord(GameVersion.Incredibles, Platform.GameCube);
            AssertZeroDiagnosticsRoundTrip(record, GameVersion.Incredibles, Platform.GameCube);

            // Reload directly via EvilHop archive and verify exact subtype and discriminator
            var adapter = new EvilHopContainerAdapter();
            var package = ArchiveService.GeneratePackage(Platform.GameCube, GameVersion.Incredibles, new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc), "laser");
            var container = new ArchiveContainer(
                GameVersion.Incredibles,
                Platform.GameCube,
                package,
                [record],
                [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [record.AssetID], DebugValue = -1 }],
                hipb: new ArchiveHipbMetadata());
            byte[] archiveBytes = adapter.SaveToBytes(container, includeHipb: false);
            using var stream = new MemoryStream(archiveBytes);
            var reloadedView = EvilArchive.Load(stream, Serializer.Create(GameVersion.Incredibles, Platform.GameCube)).ReadAssets();
            Assert.Empty(reloadedView.Diagnostics);
            var reloadedLaser = Assert.IsType<LaserBeamDynamicAsset>(Assert.Single(reloadedView.Layers.SelectMany(l => l.Assets)));
            Assert.Equal(expectedDiscriminator, reloadedLaser.Physical.ColorAnimType);
            Assert.IsType(expectedType, reloadedLaser.ColorAnimation);
        }

        // Multi-select isolation, same-subtype preservation, direct SetValue, null safety, pre-serialization sync
        var laser1 = new LaserBeamDynamicAsset { Id = new AssetId(0x65000011u), Name = "LASER_1" };
        var laser2 = new LaserBeamDynamicAsset { Id = new AssetId(0x65000012u), Name = "LASER_2" };
        laser1.Physical.Version = 2;
        laser2.Physical.Version = 2;
        DynamicTypeDescriptor wrap1 = DynamicTypeDescriptor.Create(laser1);
        DynamicTypeDescriptor wrap2 = DynamicTypeDescriptor.Create(laser2);
        PropertyDescriptor wrappedColorAnimProp = TypeDescriptor.GetProperties(wrap1)[nameof(LaserBeamDynamicAsset.ColorAnimation)];

        object convertedPulse = wrappedColorAnimProp.Converter.ConvertFromInvariantString("Pulse");
        wrappedColorAnimProp.SetValue(wrap1, convertedPulse);
        wrappedColorAnimProp.SetValue(wrap2, convertedPulse);

        var pulse1 = Assert.IsType<LaserBeamDynamicAsset.ColorAnimationData.Pulse>(laser1.ColorAnimation);
        var pulse2 = Assert.IsType<LaserBeamDynamicAsset.ColorAnimationData.Pulse>(laser2.ColorAnimation);
        Assert.NotSame(pulse1, pulse2);
        pulse1.Frequency = 4.5f;
        Assert.Equal(0f, pulse2.Frequency);
        Assert.Equal((byte)1, laser1.Physical.ColorAnimType);
        Assert.Equal((byte)1, laser2.Physical.ColorAnimType);

        // Re-selecting same subtype preserves instance + field values and re-syncs ColorAnimType
        laser1.Physical.ColorAnimType = 0;
        wrappedColorAnimProp.SetValue(wrap1, wrappedColorAnimProp.Converter.ConvertFromInvariantString("Pulse"));
        Assert.Same(pulse1, laser1.ColorAnimation);
        Assert.Equal(4.5f, pulse1.Frequency);
        Assert.Equal((byte)1, laser1.Physical.ColorAnimType);

        // Direct programmatic SetValue replaces instance normally
        var customPulse = new LaserBeamDynamicAsset.ColorAnimationData.Pulse { Frequency = 9.25f };
        wrappedColorAnimProp.SetValue(wrap1, customPulse);
        Assert.Same(customPulse, laser1.ColorAnimation);

        // Null leaves Physical.ColorAnimType unchanged
        laser1.Physical.ColorAnimType = 2;
        wrappedColorAnimProp.SetValue(wrap1, null);
        Assert.Null(laser1.ColorAnimation);
        Assert.Equal((byte)2, laser1.Physical.ColorAnimType);

        // Direct property mutation followed by ToAssetRecord triggers pre-serialization sync
        laser1.ColorAnimation = new LaserBeamDynamicAsset.ColorAnimationData.Flicker { Dummy = 1.5f };
        laser1.Physical.ColorAnimType = 0;
        var laserHost = AssetHost.FromEvilHop(laser1, GameVersion.Incredibles, Platform.GameCube);
        AssetRecord preSyncRecord = laserHost.ToAssetRecord(GameVersion.Incredibles, Platform.GameCube);
        Assert.Equal((byte)2, laser1.Physical.ColorAnimType);
        AssertZeroDiagnosticsRoundTrip(preSyncRecord, GameVersion.Incredibles, Platform.GameCube);
    }
}
