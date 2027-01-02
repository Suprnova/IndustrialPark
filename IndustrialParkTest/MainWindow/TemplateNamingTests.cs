using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using IndustrialPark.Other;

namespace IndustrialParkTest.MainWindow;

[CollectionDefinition("Template naming", DisableParallelization = true)]
public class TemplateNamingCollection;

[Collection("Template naming")]
public class TemplateNamingTests : IDisposable
{
    private readonly TemplateNameCase originalCase = AssetFactory.TemplateCase;

    public void Dispose() => AssetFactory.TemplateCase = originalCase;

    [Theory]
    [InlineData(TemplateNameCase.ScreamingSnake, "BOX_TRIGGER_")]
    [InlineData(TemplateNameCase.Snake, "box_trigger_")]
    [InlineData(TemplateNameCase.Camel, "boxTrigger")]
    [InlineData(TemplateNameCase.Pascal, "BoxTrigger")]
    [InlineData(TemplateNameCase.TitleSnake, "Box_Trigger_")]
    public void PlacementUsesSelectedCaseAndUniqueNumbers(TemplateNameCase templateCase, string prefix)
    {
        AssetFactory.TemplateCase = templateCase;
        var existing = new HashSet<uint>();

        for (int number = 1; number <= 101; number++)
        {
            var host = Assert.Single(AssetFactory.GenerateTemplateHosts(
                GameVersion.BFBB, Platform.GameCube, existing.Contains, AssetTemplate.Box_Trigger));

            Assert.Equal(prefix + number.ToString("D2", CultureInfo.InvariantCulture), host.AssetName);
            Assert.True(existing.Add(host.AssetID));
        }
    }

    [Theory]
    [InlineData(TemplateNameCase.Snake, "move_point_01", "npc_settings_object_01")]
    [InlineData(TemplateNameCase.Camel, "movePoint01", "npcSettingsObject01")]
    [InlineData(TemplateNameCase.Pascal, "MovePoint01", "NpcSettingsObject01")]
    [InlineData(TemplateNameCase.TitleSnake, "Move_Point_01", "Npc_Settings_Object_01")]
    [InlineData(TemplateNameCase.ScreamingSnake, "MOVEPOINT_01", "NPC_SETTINGS_OBJECT_01")]
    public void ConvertsJoinedWordsAndAcronyms(TemplateNameCase templateCase, string movePointName, string npcName)
    {
        AssetFactory.TemplateCase = templateCase;

        Assert.Equal(movePointName, Assert.Single(AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB, Platform.GameCube, _ => false, AssetTemplate.MovePoint)).AssetName);
        Assert.Equal(npcName, Assert.Single(AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB, Platform.GameCube, _ => false, AssetTemplate.NPC_Settings_Object)).AssetName);
    }

    [Theory]
    [InlineData(TemplateNameCase.Camel, "turretV1")]
    [InlineData(TemplateNameCase.Pascal, "TurretV1")]
    public void NumberingPreservesDigitsInTemplateName(TemplateNameCase templateCase, string prefix)
    {
        AssetFactory.TemplateCase = templateCase;
        var existing = new HashSet<uint>();

        for (int number = 1; number <= 2; number++)
        {
            var host = Assert.Single(AssetFactory.GenerateTemplateHosts(
                GameVersion.Incredibles, Platform.GameCube, existing.Contains, AssetTemplate.Turret_v1));

            Assert.Equal(prefix + number.ToString("D2", CultureInfo.InvariantCulture), host.AssetName);
            Assert.True(existing.Add(host.AssetID));
        }
    }

    [Theory]
    [InlineData(TemplateNameCase.ScreamingSnake)]
    [InlineData(TemplateNameCase.Snake)]
    [InlineData(TemplateNameCase.Camel)]
    [InlineData(TemplateNameCase.Pascal)]
    [InlineData(TemplateNameCase.TitleSnake)]
    public void ExplicitAndPredeterminedNamesAreNotConverted(TemplateNameCase templateCase)
    {
        AssetFactory.TemplateCase = templateCase;

        Assert.Equal("My_FIXED_Name", Assert.Single(AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB, Platform.GameCube, _ => false, AssetTemplate.Counter,
            assetName: "My_FIXED_Name", ignoreNumber: true)).AssetName);
        Assert.Equal("My_FIXED_Name_01", Assert.Single(AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB, Platform.GameCube, _ => false, AssetTemplate.Counter,
            assetName: "My_FIXED_Name_01")).AssetName);
        Assert.Equal("My_FIXED_Name_02", Assert.Single(AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB, Platform.GameCube, id => id == new AssetID("My_FIXED_Name_01"),
            AssetTemplate.Counter, assetName: "My_FIXED_Name_01")).AssetName);
        Assert.Equal("STARTCAM", Assert.Single(AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB, Platform.GameCube, _ => false, AssetTemplate.Start_Camera)).AssetName);
        Assert.Equal("sound_info", Assert.Single(AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB, Platform.GameCube, _ => false, AssetTemplate.Sound_Info)).AssetName);
    }

    [Theory]
    [InlineData(TemplateNameCase.ScreamingSnake)]
    [InlineData(TemplateNameCase.Snake)]
    [InlineData(TemplateNameCase.Camel)]
    [InlineData(TemplateNameCase.Pascal)]
    [InlineData(TemplateNameCase.TitleSnake)]
    public void CompoundTemplateRetainsDistinctLinkedAssets(TemplateNameCase templateCase)
    {
        AssetFactory.TemplateCase = templateCase;

        var hosts = AssetFactory.GenerateTemplateHosts(
            GameVersion.BFBB, Platform.GameCube, _ => false, AssetTemplate.Bungee_Hook);

        Assert.Equal(2, hosts.Count);
        Assert.Equal(2, hosts.Select(host => host.AssetID).Distinct().Count());
        var hookHost = Assert.Single(hosts, h => h.EvilHopAsset is EvilHop.Assets.BungeeHookDynamicAsset);
        var hook = Assert.IsType<EvilHop.Assets.BungeeHookDynamicAsset>(hookHost.EvilHopAsset);
        var entity = Assert.Single(hosts, host => host != hookHost);
        Assert.Equal(entity.AssetID, hook.EntityId.Value);
    }

    [Theory]
    [InlineData(TemplateNameCase.ScreamingSnake)]
    [InlineData(TemplateNameCase.Snake)]
    [InlineData(TemplateNameCase.Camel)]
    [InlineData(TemplateNameCase.Pascal)]
    [InlineData(TemplateNameCase.TitleSnake)]
    public void TemplateCaseSettingRoundTrips(TemplateNameCase templateCase)
    {
        var settings = new IPSettings { TemplateCase = templateCase };

        var loaded = JsonConvert.DeserializeObject<IPSettings>(JsonConvert.SerializeObject(settings));

        Assert.Equal(templateCase, loaded.TemplateCase);
    }

    [Fact]
    public void MissingTemplateCaseSettingPreservesLegacyNames()
    {
        Assert.Equal(TemplateNameCase.ScreamingSnake,
            JsonConvert.DeserializeObject<IPSettings>("{}").TemplateCase);
    }
}
