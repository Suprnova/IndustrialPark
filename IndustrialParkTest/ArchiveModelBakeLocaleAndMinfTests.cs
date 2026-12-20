using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class ArchiveModelBakeLocaleAndMinfTests
{
    private static Archive CreateArchive(GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube) =>
        new(
            platform,
            game,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "bake_locale_test",
            false,
            false,
            false,
            HeadlessArchiveHost.Instance);

    private sealed class OpenArchivesWorkspaceHost(params Archive[] archives) : IArchiveWorkspaceHost
    {
        public IEnumerable<Archive> OpenArchives => archives;

        public Archive FindArchiveContainingAsset(uint assetID) =>
            archives.FirstOrDefault(a => a != null && a.ContainsAsset(assetID));

        public Archive FindArchiveContainingAsset(IndustrialPark.Assets.Asset asset) =>
            asset != null ? FindArchiveContainingAsset(asset.assetID) : null;

        public void CloseAssetEditor(IndustrialPark.Assets.Asset asset) { }

        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    [Fact]
    public void BuildBakedScaleAndRotationAssetNames_MatchAcrossEnUsDeDeAndInvariantCulture()
    {
        var scale = new Vector3(1.25f, 0.5f, 2.75f);
        float yaw = MathUtil.DegreesToRadians(22.5f);
        float pitch = MathUtil.DegreesToRadians(45.25f);
        float roll = MathUtil.DegreesToRadians(0.5f);

        string invariantScaleName = WithCulture(
            CultureInfo.InvariantCulture,
            () => ArchiveModelBakeService.BuildBakedScaleAssetName("hero_model", scale));
        string enUsScaleName = WithCulture(
            CultureInfo.GetCultureInfo("en-US"),
            () => ArchiveModelBakeService.BuildBakedScaleAssetName("hero_model", scale));
        string deDeScaleName = WithCulture(
            CultureInfo.GetCultureInfo("de-DE"),
            () => ArchiveModelBakeService.BuildBakedScaleAssetName("hero_model", scale));

        Assert.Equal("hero_model_1.25_.5_2.75", invariantScaleName);
        Assert.Equal(invariantScaleName, enUsScaleName);
        Assert.Equal(invariantScaleName, deDeScaleName);

        string invariantRotName = WithCulture(
            CultureInfo.InvariantCulture,
            () => ArchiveModelBakeService.BuildBakedRotationAssetName("hero_model", yaw, pitch, roll));
        string enUsRotName = WithCulture(
            CultureInfo.GetCultureInfo("en-US"),
            () => ArchiveModelBakeService.BuildBakedRotationAssetName("hero_model", yaw, pitch, roll));
        string deDeRotName = WithCulture(
            CultureInfo.GetCultureInfo("de-DE"),
            () => ArchiveModelBakeService.BuildBakedRotationAssetName("hero_model", yaw, pitch, roll));

        Assert.Equal("hero_model_22.5_45.25_.5", invariantRotName);
        Assert.Equal(invariantRotName, enUsRotName);
        Assert.Equal(invariantRotName, deDeRotName);
    }

    [Fact]
    public void ApplyBakeScaleLocal_BothOverloads_UnderDeDe_ProduceIdenticalNamesAndHashesAsInvariantCulture()
    {
        var scale = new Vector3(1.5f, 0.25f, 2.75f);
        string expectedName = "hero_minf_1.5_.25_2.75";
        uint expectedId = AssetRecord.BKDRHash(expectedName);

        // 1. AssetHost overload (EvilHop-backed ModelInfoAsset) under InvariantCulture vs de-DE
        uint invariantHostId = WithCulture(CultureInfo.InvariantCulture, () =>
        {
            var archive = CreateArchive();
            int layer = archive.AddLayer(LayerType.Default);
            var minf = new ModelInfoAsset
            {
                Id = new AssetId(AssetRecord.BKDRHash("hero_minf")),
                Name = "hero_minf"
            };
            var host = AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube);
            archive.AddNewAssetHost(host, layer);

            uint bakedId = ArchiveModelBakeService.ApplyBakeScaleLocal(archive, host, scale);
            Assert.True(archive.TryGetHost(bakedId, out var bakedHost));
            Assert.Equal(expectedName, bakedHost.AssetName);
            return bakedId;
        });

        uint deDeHostId = WithCulture(CultureInfo.GetCultureInfo("de-DE"), () =>
        {
            var archive = CreateArchive();
            int layer = archive.AddLayer(LayerType.Default);
            var minf = new ModelInfoAsset
            {
                Id = new AssetId(AssetRecord.BKDRHash("hero_minf")),
                Name = "hero_minf"
            };
            var host = AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube);
            archive.AddNewAssetHost(host, layer);

            uint bakedId = ArchiveModelBakeService.ApplyBakeScaleLocal(archive, host, scale);
            Assert.True(archive.TryGetHost(bakedId, out var bakedHost));
            Assert.Equal(expectedName, bakedHost.AssetName);
            Assert.True(bakedHost.TryGetEvilHopAsset(out ModelInfoAsset bakedMinf));
            var scaleParam = Assert.Single(bakedMinf.Parameters, p => p != null && (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
            Assert.Equal("{ 1.5, .25, 2.75 }", scaleParam.Value);
            return bakedId;
        });

        Assert.Equal(expectedId, invariantHostId);
        Assert.Equal(expectedId, deDeHostId);

        // 2. Legacy Asset overload under InvariantCulture vs de-DE
        uint invariantLegacyId = WithCulture(CultureInfo.InvariantCulture, () =>
        {
            var archive = CreateArchive();
            int layer = archive.AddLayer(LayerType.Default);
            var legacyMinf = new AssetMINF("hero_minf");
            archive.AddNewAsset(legacyMinf, layer);

            uint bakedId = ArchiveModelBakeService.ApplyBakeScaleLocal(archive, legacyMinf, scale);
            Assert.True(archive.TryGetHost(bakedId, out var bakedHost));
            Assert.Equal(expectedName, bakedHost.AssetName);
            return bakedId;
        });

        uint deDeLegacyId = WithCulture(CultureInfo.GetCultureInfo("de-DE"), () =>
        {
            var archive = CreateArchive();
            int layer = archive.AddLayer(LayerType.Default);
            var legacyMinf = new AssetMINF("hero_minf");
            archive.AddNewAsset(legacyMinf, layer);

            uint bakedId = ArchiveModelBakeService.ApplyBakeScaleLocal(archive, legacyMinf, scale);
            Assert.True(archive.TryGetHost(bakedId, out var bakedHost));
            Assert.Equal(expectedName, bakedHost.AssetName);
            Assert.True(bakedHost.TryGetEvilHopAsset(out ModelInfoAsset bakedMinf));
            var scaleParam = Assert.Single(bakedMinf.Parameters, p => p != null && (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
            Assert.Equal("{ 1.5, .25, 2.75 }", scaleParam.Value);
            return bakedId;
        });

        Assert.Equal(expectedId, invariantLegacyId);
        Assert.Equal(expectedId, deDeLegacyId);
    }

    [Fact]
    public void ArchiveScaleSnapshotCapturer_Capture_UnderDeDe_MatchesDirectBakeAndInvariantCulture()
    {
        var factor = new Vector3(1.5f, 0.25f, 2.75f);
        string expectedName = "snap_minf_1.5_.25_2.75";
        uint expectedId = AssetRecord.BKDRHash(expectedName);

        (string Name, uint Id, uint MappedId) RunCapture(CultureInfo culture) => WithCulture(culture, () =>
        {
            var archive = CreateArchive();
            int layer = archive.AddLayer(LayerType.Default);

            var minf = new ModelInfoAsset
            {
                Id = new AssetId(AssetRecord.BKDRHash("snap_minf")),
                Name = "snap_minf"
            };
            var minfHost = AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube);
            archive.AddNewAssetHost(minfHost, layer);

            var simp = new AssetSIMP("snap_simp", Vector3.Zero, AssetTemplate.Simple_Object)
            {
                Model = minfHost.AssetID
            };
            archive.AddNewAsset(simp, layer);

            var host = new HeadlessArchiveHost(workspace: new OpenArchivesWorkspaceHost(archive));
            var snapshot = ArchiveScaleSnapshotCapturer.Capture(
                archive,
                factor,
                bakeEntityUnproportionalScales: true,
                bakeNpcsVilScales: false,
                host: host);

            var workItem = Assert.Single(snapshot.BakeWorkItems);
            uint directBakeId = ArchiveModelBakeService.ApplyBakeScaleLocal(archive, minfHost, factor);
            Assert.Equal(directBakeId, workItem.NewAssetId);

            return (workItem.NewAssetName, workItem.NewAssetId, snapshot.BakedModelIdByHostId[simp.assetID]);
        });

        var invariantResult = RunCapture(CultureInfo.InvariantCulture);
        var deDeResult = RunCapture(CultureInfo.GetCultureInfo("de-DE"));

        Assert.Equal(expectedName, invariantResult.Name);
        Assert.Equal(expectedId, invariantResult.Id);
        Assert.Equal(expectedId, invariantResult.MappedId);

        Assert.Equal(invariantResult, deDeResult);
    }

    [Fact]
    public void ApplyBakeRotationLocal_UnderDeDe_ProducesIdenticalNameAndHashAsInvariantCulture()
    {
        float yaw = MathUtil.DegreesToRadians(22.5f);
        float pitch = MathUtil.DegreesToRadians(45.25f);
        float roll = MathUtil.DegreesToRadians(0.5f);
        string expectedName = "rot_modl_22.5_45.25_.5";
        uint expectedId = AssetRecord.BKDRHash(expectedName);

        byte[] clumpData = BuildSyntheticClump();

        uint RunBakeRotation(CultureInfo culture) => WithCulture(culture, () =>
        {
            var archive = CreateArchive();
            int layer = archive.AddLayer(LayerType.Default);
            var modl = new AssetMODL("rot_modl", clumpData);
            archive.AddNewAsset(modl, layer);

            uint bakedId = ArchiveModelBakeService.ApplyBakeRotationLocal(archive, modl, yaw, pitch, roll);
            Assert.True(archive.TryGetHost(bakedId, out var bakedHost));
            Assert.Equal(expectedName, bakedHost.AssetName);
            return bakedId;
        });

        uint invariantId = RunBakeRotation(CultureInfo.InvariantCulture);
        uint deDeId = RunBakeRotation(CultureInfo.GetCultureInfo("de-DE"));

        Assert.Equal(expectedId, invariantId);
        Assert.Equal(expectedId, deDeId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a vector")]
    [InlineData("{ 1.0, 2.0 }")]
    [InlineData("{ abc, 2.0, 3.0 }")]
    [InlineData("{ NaN, 1.0, 1.0 }")]
    [InlineData("{ 1.0, Infinity, 1.0 }")]
    [InlineData("{ 1.0, 1.0, -Infinity }")]
    [InlineData("{ 1e40, 1.0, 1.0 }")]
    [InlineData("{ 1.0, -1e40, 1.0 }")]
    public void ApplyScaleToModelInfoAsset_MalformedOrNonFinitePriorScale_FallsBackToOneAndMultipliesCleanly(string invalidScaleValue)
    {
        WithCulture(CultureInfo.GetCultureInfo("de-DE"), () =>
        {
            var minf = new ModelInfoAsset
            {
                Id = new AssetId(0x25000001u),
                Name = "BAD_BAKE_SCALE.MINF"
            };
            minf.Parameters.Add(new ModelInfoParameter
            {
                HashId = (uint)EMinfParamType.ScaleModel,
                Value = invalidScaleValue
            });

            ArchiveModelBakeService.ApplyScaleToModelInfoAsset(minf, new Vector3(1.5f, 0.5f, 3f));

            var scaleParam = Assert.Single(minf.Parameters, p => p != null && (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
            Assert.Equal("{ 1.5, .5, 3.0 }", scaleParam.Value);
            Assert.Equal(new Vector3(1.5f, 0.5f, 3f), MinfScaleParameterCodec.ParseScaleVector(scaleParam.Value));
        });
    }

    [Fact]
    public void ApplyScaleToModelInfoAsset_NullGuardsAndNonFiniteResults_DoNotThrowAndStayFinite()
    {
        // 1. Null ModelInfoAsset -> no-op
        ArchiveModelBakeService.ApplyScaleToModelInfoAsset(null, new Vector3(2f, 3f, 4f));

        // 2. Null minf.Parameters (uninitialized ModelInfoAsset) -> no-op
        var uninitializedMinf = (ModelInfoAsset)RuntimeHelpers.GetUninitializedObject(typeof(ModelInfoAsset));
        ArchiveModelBakeService.ApplyScaleToModelInfoAsset(uninitializedMinf, new Vector3(2f, 3f, 4f));

        // 3. Null parameter entry before valid ScaleModel entry -> skips null, multiplies valid entry
        var minfWithNullEntry = new ModelInfoAsset
        {
            Id = new AssetId(0x25000002u),
            Name = "NULL_ENTRY_BAKE.MINF"
        };
        minfWithNullEntry.Parameters.Add(null);
        minfWithNullEntry.Parameters.Add(new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = "{ 2.0, 0.5, 4.0 }"
        });

        ArchiveModelBakeService.ApplyScaleToModelInfoAsset(minfWithNullEntry, new Vector3(1.5f, 4f, 0.25f));
        var updatedParam = Assert.Single(minfWithNullEntry.Parameters, p => p != null && (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
        Assert.Equal("{ 3.0, 2.0, 1.0 }", updatedParam.Value);

        // 4. Only null parameter entry -> appends valid ScaleModel entry
        var minfOnlyNullEntry = new ModelInfoAsset
        {
            Id = new AssetId(0x25000003u),
            Name = "ONLY_NULL_ENTRY_BAKE.MINF"
        };
        minfOnlyNullEntry.Parameters.Add(null);

        ArchiveModelBakeService.ApplyScaleToModelInfoAsset(minfOnlyNullEntry, new Vector3(2.5f, 0.5f, 1.25f));
        var appendedParam = Assert.Single(minfOnlyNullEntry.Parameters, p => p != null && (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
        Assert.Equal("{ 2.5, .5, 1.25 }", appendedParam.Value);

        // 5. Non-finite resulting scale on existing parameter (overflow & NaN) -> falls back to Vector3.One
        var overflowMinf = new ModelInfoAsset
        {
            Id = new AssetId(0x25000004u),
            Name = "OVERFLOW_BAKE.MINF"
        };
        overflowMinf.Parameters.Add(new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = "{ 1e25, 1.0, 1.0 }"
        });

        ArchiveModelBakeService.ApplyScaleToModelInfoAsset(overflowMinf, new Vector3(1e25f, 1f, 1f));
        var overflowParam = Assert.Single(overflowMinf.Parameters, p => p != null && (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
        Assert.Equal("{ 1.0, 1.0, 1.0 }", overflowParam.Value);

        // 6. Non-finite input scale on fresh parameter (NaN / Infinity) -> writes Vector3.One
        var nanMinf = new ModelInfoAsset
        {
            Id = new AssetId(0x25000005u),
            Name = "NAN_BAKE.MINF"
        };
        ArchiveModelBakeService.ApplyScaleToModelInfoAsset(nanMinf, new Vector3(float.NaN, 2f, 3f));
        var nanParam = Assert.Single(nanMinf.Parameters, p => p != null && (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
        Assert.Equal("{ 1.0, 1.0, 1.0 }", nanParam.Value);

        var infMinf = new ModelInfoAsset
        {
            Id = new AssetId(0x25000006u),
            Name = "INF_BAKE.MINF"
        };
        ArchiveModelBakeService.ApplyScaleToModelInfoAsset(infMinf, new Vector3(1f, float.PositiveInfinity, 3f));
        var infParam = Assert.Single(infMinf.Parameters, p => p != null && (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
        Assert.Equal("{ 1.0, 1.0, 1.0 }", infParam.Value);
    }

    [Fact]
    public void BakeServiceAndEvilHopMinfAdapter_ShareInvariantScaleCodecUnderDeDe()
    {
        WithCulture(CultureInfo.GetCultureInfo("de-DE"), () =>
        {
            var bakeMinf = new ModelInfoAsset
            {
                Id = new AssetId(0x25000010u),
                Name = "SHARED_BAKE.MINF"
            };
            bakeMinf.Parameters.Add(new ModelInfoParameter
            {
                HashId = (uint)EMinfParamType.ScaleModel,
                Value = "{ 1.5, 2.25, 0.5 }"
            });

            var adapterMinf = new ModelInfoAsset
            {
                Id = new AssetId(0x25000011u),
                Name = "SHARED_ADAPTER.MINF"
            };
            adapterMinf.Parameters.Add(new ModelInfoParameter
            {
                HashId = (uint)EMinfParamType.ScaleModel,
                Value = "{ 1.5, 2.25, 0.5 }"
            });

            var factor = new Vector3(0.5f, 2f, 3f);
            ArchiveModelBakeService.ApplyScaleToModelInfoAsset(bakeMinf, factor);

            var adapterHost = AssetHost.FromEvilHop(adapterMinf, GameVersion.BFBB, Platform.GameCube);
            var adapter = new EvilHopMinfModelResourceAdapter(adapterHost, adapterMinf);
            adapter.ApplyScale(factor);

            Assert.Equal("{ .75, 4.5, 1.5 }", bakeMinf.Parameters[0].Value);
            Assert.Equal(bakeMinf.Parameters[0].Value, adapterMinf.Parameters[0].Value);
            Assert.Equal(Matrix.Scaling(0.75f, 4.5f, 1.5f), adapter.TransformMatrix);
        });
    }

    private static byte[] BuildSyntheticClump()
    {
        var material = new Material_0007(
            materialStruct: new MaterialStruct_0001
            {
                unusedFlags = 0,
                color = new RenderWareFile.Color(10, 20, 30, 255),
                unusedInt2 = 0,
                isTextured = 0,
                ambient = 1f,
                specular = 0f,
                diffuse = 1f
            },
            texture: null,
            materialExtension: new Extension_0003());

        var geometry = new Geometry_000F(
            materialList: new MaterialList_0008([material]),
            geometryStruct: new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                numTriangles = 1,
                numVertices = 3,
                numMorphTargets = 1,
                ambient = 1f,
                specular = 0f,
                diffuse = 1f,
                triangles = [new Triangle { vertex1 = 0, vertex2 = 1, vertex3 = 2, materialIndex = 0 }],
                morphTargets =
                [
                    new MorphTarget
                    {
                        sphereCenter = new Vertex3(1f, 2f, 3f),
                        radius = 1f,
                        hasVertices = 1,
                        hasNormals = 0,
                        vertices =
                        [
                            new Vertex3(1f, 2f, 3f),
                            new Vertex3(4f, 5f, 6f),
                            new Vertex3(7f, 8f, 9f)
                        ]
                    }
                ]
            },
            geometryExtension: new Extension_0003());

        var clump = new Clump_0010(
            frameList: new FrameList_000E([new Frame { parentFrame = -1 }], [new Extension_0003()]),
            geometryList: new GeometryList_001A([geometry]),
            atomicList:
            [
                new Atomic_0014
                {
                    atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.Render),
                    atomicExtension = new Extension_0003()
                }
            ],
            clumpExtension: new Extension_0003());

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    private static T WithCulture<T>(CultureInfo culture, Func<T> action)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            return action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static void WithCulture(CultureInfo culture, Action action)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
