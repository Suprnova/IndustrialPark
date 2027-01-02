using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using EvilAssetId = EvilHop.Common.AssetId;
using LegacyLink = IndustrialPark.Assets.Link;

namespace IndustrialParkTest.Assets;

public class EvilHopTemplateHostTests
{
    private static readonly GameVersion[] AllSupportedGames =
    [
        GameVersion.N100F,
        GameVersion.BFBB,
        GameVersion.Incredibles,
        GameVersion.TSSM,
        GameVersion.ROTU,
        GameVersion.Ratatouille
    ];

    private static readonly Platform[] AllSupportedPlatforms =
    [
        Platform.GameCube,
        Platform.PlayStation2,
        Platform.Xbox
    ];

    [Theory]
    [InlineData(GameVersion.N100F, Platform.GameCube, AssetTemplate.Counter)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, AssetTemplate.Counter)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, AssetTemplate.Timer)]
    [InlineData(GameVersion.BFBB, Platform.Xbox, AssetTemplate.Simple_Object)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, AssetTemplate.Box_Trigger)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, AssetTemplate.Platform)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, AssetTemplate.Shiny_Red)]
    [InlineData(GameVersion.N100F, Platform.GameCube, AssetTemplate.Gust)]
    [InlineData(GameVersion.Incredibles, Platform.PlayStation2, AssetTemplate.Surface_Mapper)]
    [InlineData(GameVersion.TSSM, Platform.GameCube, AssetTemplate.Boulder_Generator)]
    [InlineData(GameVersion.ROTU, Platform.GameCube, AssetTemplate.Humanoid)]
    [InlineData(GameVersion.Ratatouille, Platform.GameCube, AssetTemplate.Swarm_Bug)]
    public void GenerateTemplateHosts_CreatesEvilHopBackedHosts_ThatRoundTripCleanly(
        GameVersion game,
        Platform platform,
        AssetTemplate template)
    {
        List<AssetHost> hosts = AssetFactory.GenerateTemplateHosts(
            game,
            platform,
            _ => false,
            template,
            position: new Vector3(12f, 34f, 56f));

        Assert.NotEmpty(hosts);

        foreach (AssetHost host in hosts)
        {
            Assert.True(host.IsEvilHopBacked, $"Template {template} ({game}/{platform}) should be EvilHop-backed.");
            Assert.Null(host.LegacyAsset);
            Assert.NotNull(host.EvilHopAsset);

            AssetRecord record = host.ToAssetRecord(game, platform);
            Assert.NotEmpty(record.Data);

            AssetHost reopened = AssetHost.FromRecord(record, preferEvilHop: true);
            Assert.True(reopened.IsEvilHopBacked);
            Assert.Equal(record.Data, reopened.ToAssetRecord(game, platform).Data);
        }
    }

    [Fact]
    public void GenerateDefaultAssetHosts_SucceedsAcrossAllGames_WithEvilHopBackedCoreAssets()
    {
        foreach (GameVersion game in AllSupportedGames)
        {
            foreach (Platform platform in AllSupportedPlatforms)
            {
                var (layers, assets) = AssetFactory.GenerateDefaultAssetHosts(game, platform);
                var layerList = layers.ToList();
                List<AssetHost> hosts = assets.ToList();
                Assert.NotEmpty(layerList);
                Assert.NotEmpty(hosts);

                AssetHost envHost = Assert.Single(hosts, h => h.AssetKind.AssetType == AssetType.Environment);
                Assert.True(envHost.IsEvilHopBacked, $"EnvironmentAsset in {game}/{platform} should be EvilHop-backed.");
                Assert.IsType<EnvironmentAsset>(envHost.EvilHopAsset);

                AssetHost playerHost = Assert.Single(hosts, h => h.AssetKind.AssetType == AssetType.Player);
                Assert.True(playerHost.IsEvilHopBacked, $"PlayerAsset in {game}/{platform} should be EvilHop-backed.");
                Assert.IsType<PlayerAsset>(playerHost.EvilHopAsset);

                AssetHost camHost = Assert.Single(hosts, h => h.AssetKind.AssetType == AssetType.Camera);
                Assert.True(camHost.IsEvilHopBacked, $"CameraAsset in {game}/{platform} should be EvilHop-backed.");
                Assert.IsType<CameraAsset>(camHost.EvilHopAsset, exactMatch: false);

                foreach (AssetHost host in hosts)
                {
                    AssetRecord record = host.ToAssetRecord(game, platform);
                    Assert.NotNull(record.Data);
                }
            }
        }
    }

    [Theory]
    [InlineData(AssetTemplate.Checkpoint_Set, 5)]
    [InlineData(AssetTemplate.Bus_Stop, 5)]
    [InlineData(AssetTemplate.Flythrough, 2)]
    [InlineData(AssetTemplate.Duplicatotron, 2)]
    [InlineData(AssetTemplate.Bungee_Hook, 2)]
    [InlineData(AssetTemplate.Arf, 4)]
    [InlineData(AssetTemplate.Teleport_Box, 2)]
    [InlineData(AssetTemplate.Button_Red_WithBase, 2)]
    public void GenerateTemplateHosts_CompositeTemplates_ProduceExpectedEvilHopHostsWithValidSerialization(
        AssetTemplate template,
        int expectedMinCount)
    {
        var existing = new HashSet<uint>();
        List<AssetHost> hosts = AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB,
            Platform.GameCube,
            id => existing.Contains(id),
            template,
            position: new Vector3(1f, 2f, 3f));

        Assert.True(hosts.Count >= expectedMinCount, $"Expected at least {expectedMinCount} hosts for {template}, got {hosts.Count}.");
        Assert.All(hosts, host =>
        {
            Assert.True(host.IsEvilHopBacked, $"Host {host.AssetName} ({host.AssetKind}) from {template} should be EvilHop-backed.");
            Assert.Null(host.LegacyAsset);
            AssetRecord record = host.ToAssetRecord(GameVersion.BFBB, Platform.GameCube);
            Assert.NotEmpty(record.Data);
        });
    }

    [Fact]
    public void GenerateTemplateHosts_UntypedGamePairs_FallBackToLegacyHostWithoutThrowing()
    {
        AssetHost jawIncredibles = Assert.Single(AssetFactory.GenerateTemplateHosts(
            GameVersion.Incredibles,
            Platform.GameCube,
            _ => false,
            AssetTemplate.Jaw_Data_Table));

        Assert.False(jawIncredibles.IsEvilHopBacked);
        Assert.IsType<AssetGeneric>(jawIncredibles.LegacyAsset);

        AssetHost gustBfbb = Assert.Single(AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false,
            AssetTemplate.Gust));

        Assert.False(gustBfbb.IsEvilHopBacked);
        Assert.NotNull(gustBfbb.LegacyAsset);
    }

    [Fact]
    public void AssignDefaultModelToTemplate_AssignsAndPreservesModelIdOnEvilHopEntityHost()
    {
        AssetID previousDefault = AssetFactoryService.TemplateModelAssetID;
        try
        {
            AssetFactoryService.TemplateModelAssetID = 0;
            AssetHost host = Assert.Single(AssetFactory.GenerateTemplateHosts(
                GameVersion.BFBB,
                Platform.GameCube,
                _ => false,
                AssetTemplate.Simple_Object));

            var entity = Assert.IsType<SimpleObjectAsset>(host.EvilHopAsset);
            entity.Physical.ModelId = new EvilAssetId(0u);

            uint expectedModelId = 0x11223344u;
            AssetFactoryService.TemplateModelAssetID = expectedModelId;
            AssetFactoryService.AssignDefaultModelToTemplate(AssetTemplate.Simple_Object, host);
            Assert.Equal(expectedModelId, entity.Physical.ModelId.Value);

            // Non-zero ModelId should not be overwritten.
            uint customModelId = 0x12345678u;
            entity.Physical.ModelId = new EvilAssetId(customModelId);
            AssetFactoryService.AssignDefaultModelToTemplate(AssetTemplate.Simple_Object, host);
            Assert.Equal(customModelId, entity.Physical.ModelId.Value);
        }
        finally
        {
            AssetFactoryService.TemplateModelAssetID = previousDefault;
        }
    }

    [Fact]
    public void ConvertScriptHostToGroupOfTimerHosts_ProducesEvilHopGroupAndTimersDirectly()
    {
        AssetHost scriptHost = Assert.Single(AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false,
            AssetTemplate.Script,
            assetName: "TEST_SCRIPT",
            ignoreNumber: true));

        var script = Assert.IsType<ScriptAsset>(scriptHost.EvilHopAsset);
        uint targetId = 0xAABBCCDDu;
        LegacyLink[] timedEvents =
        [
            new LegacyLink(GameVersion.BFBB)
            {
                Time = 1.5f,
                EventSendID = (ushort)BFBBEvent.Visible,
                TargetAsset = targetId
            },
            new LegacyLink(GameVersion.BFBB)
            {
                Time = 3.25f,
                EventSendID = (ushort)BFBBEvent.Invisible,
                TargetAsset = targetId
            }
        ];
        LegacyLink[] normalLinks =
        [
            new LegacyLink(GameVersion.BFBB)
            {
                EventReceiveID = (ushort)BFBBEvent.Reset,
                EventSendID = (ushort)BFBBEvent.Run,
                TargetAsset = targetId
            }
        ];

        foreach (var ev in LinkListCodec.ToEvilHopScriptEvents(timedEvents, isBigEndian: true))
            script.Events.Add(ev);
        foreach (var lnk in LinkListCodec.ToEvilHopLinks(normalLinks, isBigEndian: true))
            script.Links.Add(lnk);

        List<AssetHost> result = ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimerHosts(
            scriptHost,
            Platform.GameCube,
            _ => false);

        Assert.Equal(3, result.Count);
        Assert.All(result, h =>
        {
            Assert.True(h.IsEvilHopBacked);
            Assert.Null(h.LegacyAsset);
        });

        var group = Assert.IsType<GroupAsset>(result[0].EvilHopAsset);
        var timer1 = Assert.IsType<TimerAsset>(result[1].EvilHopAsset);
        var timer2 = Assert.IsType<TimerAsset>(result[2].EvilHopAsset);

        Assert.Equal(2, group.Items.Count);
        Assert.Equal((uint)result[1].AssetID, group.Items[0].Value);
        Assert.Equal((uint)result[2].AssetID, group.Items[1].Value);
        Assert.Single(group.Links);

        Assert.Equal(1.5f, timer1.Seconds);
        LegacyLink[] timer1Links = LinkListCodec.ToIndustrialParkLinks(timer1.Links, GameVersion.BFBB, LinkType.Normal, isBigEndian: true);
        Assert.Single(timer1Links);
        Assert.Equal((ushort)BFBBEvent.Expired, timer1Links[0].EventReceiveID);
        Assert.Equal((ushort)BFBBEvent.Visible, timer1Links[0].EventSendID);
        Assert.Equal(targetId, (uint)timer1Links[0].TargetAsset);

        Assert.Equal(3.25f, timer2.Seconds);
        LegacyLink[] timer2Links = LinkListCodec.ToIndustrialParkLinks(timer2.Links, GameVersion.BFBB, LinkType.Normal, isBigEndian: true);
        Assert.Single(timer2Links);
        Assert.Equal((ushort)BFBBEvent.Invisible, timer2Links[0].EventSendID);
    }

    [Theory]
    [InlineData(Platform.GameCube)]
    [InlineData(Platform.PlayStation2)]
    public void ConvertScriptHostToGroupOfTimerHosts_PreservesTypedLinkParametersAndReferences(Platform platform)
    {
        AssetHost scriptHost = Assert.Single(AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB,
            platform,
            _ => false,
            AssetTemplate.Script,
            assetName: "TYPED_PARAM_SCRIPT",
            ignoreNumber: true));

        var script = Assert.IsType<ScriptAsset>(scriptHost.EvilHopAsset);
        uint targetId = 0x11223344u;
        uint paramAssetId = 0x55667788u;
        int intParamValue = -42;
        float floatParamValue = 2.5f;
        byte[] rawParamBytes = [0xDE, 0xAD, 0xBE, 0xEF];

        script.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 1.25f,
            WidgetId = new EvilAssetId(targetId),
            ParamEvent = (uint)BFBBEvent.SetSpeed,
            Param = ImmutableArray.Create<Parameter>(
                new FloatParameter(floatParamValue),
                new AssetIdParameter(new EvilAssetId(paramAssetId)),
                new RawParameter(rawParamBytes),
                new IntParameter(intParamValue)),
            ParamWidgetId = new EvilAssetId(0u),
            Enabled = true
        });

        List<AssetHost> result = ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimerHosts(
            scriptHost,
            platform,
            _ => false);

        Assert.Equal(2, result.Count);
        AssetHost timerHost = result[1];
        var timer = Assert.IsType<TimerAsset>(timerHost.EvilHopAsset);
        var convertedLink = Assert.Single(timer.Links);

        Assert.Equal(4, convertedLink.Params.Length);

        var floatParam = Assert.IsType<FloatParameter>(convertedLink.Params[0]);
        Assert.Equal(floatParamValue, floatParam.Value);

        var assetIdParam = Assert.IsType<AssetIdParameter>(convertedLink.Params[1]);
        Assert.Equal(paramAssetId, assetIdParam.Value.Value);

        var rawParam = Assert.IsType<RawParameter>(convertedLink.Params[2]);
        Assert.Equal(rawParamBytes, rawParam.Bytes.ToArray());

        var intParam = Assert.IsType<IntParameter>(convertedLink.Params[3]);
        Assert.Equal(intParamValue, intParam.Value);

        Assert.True(timerHost.HasReference(paramAssetId));
        Assert.False(timerHost.HasReference(unchecked((uint)intParamValue)));

        bool isBigEndian = platform.Endianness() == Endianness.Big;
        LegacyLink convertedLegacyLink = Assert.Single(
            LinkListCodec.ToIndustrialParkLinks(timer.Links, GameVersion.BFBB, LinkType.Normal, isBigEndian));
        Assert.Equal(LinkParameterKind.Float, convertedLegacyLink.ParameterKind1);
        Assert.Equal(LinkParameterKind.AssetId, convertedLegacyLink.ParameterKind2);
        Assert.Equal(LinkParameterKind.Raw, convertedLegacyLink.ParameterKind3);
        Assert.Equal(LinkParameterKind.Int, convertedLegacyLink.ParameterKind4);
    }

    [Theory]
    [InlineData(AssetType.AnimationList, GameVersion.BFBB)]
    [InlineData(AssetType.Fly, GameVersion.BFBB)]
    [InlineData(AssetType.Gust, GameVersion.Incredibles)]
    [InlineData(AssetType.PickupTypes, GameVersion.Incredibles)]
    [InlineData(AssetType.ProgressScript, GameVersion.BFBB)]
    [InlineData(AssetType.Script, GameVersion.BFBB)]
    [InlineData(AssetType.SoundGroup, GameVersion.Incredibles)]
    [InlineData(AssetType.SurfaceMapper, GameVersion.BFBB)]
    [InlineData(AssetType.Text, GameVersion.BFBB)]
    [InlineData(AssetType.ThrowableTable, GameVersion.Incredibles)]
    public void RetiredLegacyAssetTypes_FallBackToAssetGenericWithNotImplemented(
        AssetType assetType,
        GameVersion game)
    {
        var record = new AssetRecord
        {
            AssetID = new AssetID($"RETIRED_{assetType}"),
            AssetKind = new AssetKind(assetType),
            AssetName = $"RETIRED_{assetType}",
            Data = new byte[16],
            Game = game,
            Platform = Platform.GameCube
        };

        IndustrialPark.Assets.Asset legacy = AssetService.ConvertRecordToAsset(record, testBuild: true, out AssetError error, game);
        Assert.IsType<AssetGeneric>(legacy);
        Assert.Equal(ErrorReason.NotImplemented, error.reason);
    }

    [Fact]
    public void ConditionalVariableScooby_RemainsAvailableInIndustrialParkAssetsNamespace()
    {
        Assert.True(Enum.IsDefined(typeof(ConditionalVariableScooby), ConditionalVariableScooby.SoundMode));
    }
}
