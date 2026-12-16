using System;
using System.Collections.Generic;
using System.Linq;
using HipHopFile;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Mappers;
using IndustrialPark.Assets;
using IndustrialPark.Domain;
using Newtonsoft.Json;
using Xunit;
using EvilHopAssetType = EvilHop.Common.AssetType;
using EvilHopGameVersion = EvilHop.Common.GameVersion;
using EvilHopLayerType = EvilHop.Common.LayerType;
using EvilHopPlatform = EvilHop.Common.Platform;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class DomainEnumAndEvilHopMapperTests
{
    #region AC1: EvilHopEnumMapper Lossless Round-Trips

    [Fact]
    public void GameVersionRoundTripsLosslesslyForAllEvilHopMembers()
    {
        foreach (EvilHopGameVersion evilGame in Enum.GetValues<EvilHopGameVersion>())
        {
            Game domainGame = EvilHopEnumMapper.FromEvilHop(evilGame);
            Assert.NotEqual(Game.Unknown, domainGame);
            Assert.Equal(evilGame, EvilHopEnumMapper.ToEvilHop(domainGame));
            Assert.True(EvilHopEnumMapper.TryToEvilHop(domainGame, out EvilHopGameVersion tried));
            Assert.Equal(evilGame, tried);
        }

        Assert.Equal(Game.Scooby, EvilHopEnumMapper.FromEvilHop(EvilHopGameVersion.N100F));
        Assert.Equal(Game.BFBB, EvilHopEnumMapper.FromEvilHop(EvilHopGameVersion.BFBB));
        Assert.Equal(Game.Incredibles, EvilHopEnumMapper.FromEvilHop(EvilHopGameVersion.Incredibles));
        Assert.Equal(Game.TSSM, EvilHopEnumMapper.FromEvilHop(EvilHopGameVersion.TSSM));
        Assert.Equal(Game.ROTU, EvilHopEnumMapper.FromEvilHop(EvilHopGameVersion.ROTU));
        Assert.Equal(Game.RatProto, EvilHopEnumMapper.FromEvilHop(EvilHopGameVersion.Ratatouille));
    }

    [Fact]
    public void GameUnknownDoesNotMapToEvilHop()
    {
        Assert.False(EvilHopEnumMapper.TryToEvilHop(Game.Unknown, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => EvilHopEnumMapper.ToEvilHop(Game.Unknown));
    }

    [Fact]
    public void PlatformRoundTripsLosslesslyForAllEvilHopMembersAndPreservesUnknown()
    {
        foreach (EvilHopPlatform evilPlatform in Enum.GetValues<EvilHopPlatform>())
        {
            Platform domainPlatform = EvilHopEnumMapper.FromEvilHop(evilPlatform);
            Assert.NotEqual(Platform.Unknown, domainPlatform);
            Assert.Equal(evilPlatform, EvilHopEnumMapper.ToEvilHop(domainPlatform));
            Assert.True(EvilHopEnumMapper.TryToEvilHop(domainPlatform, out EvilHopPlatform tried));
            Assert.Equal(evilPlatform, tried);
        }

        Assert.Equal(Platform.PS2, EvilHopEnumMapper.FromEvilHop(EvilHopPlatform.PlayStation2));
        Assert.Equal(Platform.GameCube, EvilHopEnumMapper.FromEvilHop(EvilHopPlatform.GameCube));
        Assert.Equal(Platform.Xbox, EvilHopEnumMapper.FromEvilHop(EvilHopPlatform.Xbox));
        Assert.Equal(Platform.Unknown, EvilHopEnumMapper.FromEvilHop((EvilHopPlatform?)null));

        Assert.False(EvilHopEnumMapper.TryToEvilHop(Platform.Unknown, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => EvilHopEnumMapper.ToEvilHop(Platform.Unknown));
    }

    [Fact]
    public void AssetTypeRoundTripsLosslesslyForAllEvilHopMembers()
    {
        foreach (EvilHopAssetType evilType in Enum.GetValues<EvilHopAssetType>())
        {
            AssetType domainType = EvilHopEnumMapper.FromEvilHop(evilType);
            Assert.NotEqual(AssetType.Custom, domainType);
            Assert.Equal(evilType, EvilHopEnumMapper.ToEvilHop(domainType));
        }
    }

    [Theory]
    [InlineData(EvilHopAssetType.NPC, AssetType.Villain)]
    [InlineData(EvilHopAssetType.Villain, AssetType.NPC)]
    [InlineData(EvilHopAssetType.VillainProperties, AssetType.NPCProperties)]
    [InlineData(EvilHopAssetType.SoundEffect, AssetType.SDFX)]
    [InlineData(EvilHopAssetType.SoundFX, AssetType.SFX)]
    [InlineData(EvilHopAssetType.UI, AssetType.UserInterface)]
    [InlineData(EvilHopAssetType.UIFont, AssetType.UserInterfaceFont)]
    [InlineData(EvilHopAssetType.UIMotion, AssetType.UserInterfaceMotion)]
    [InlineData(EvilHopAssetType.CutsceneTable, AssetType.CutsceneTableOfContents)]
    [InlineData(EvilHopAssetType.DestructibleAsset, AssetType.Destructible)]
    [InlineData(EvilHopAssetType.Fly, AssetType.Flythrough)]
    [InlineData(EvilHopAssetType.LODTable, AssetType.LevelOfDetailTable)]
    [InlineData(EvilHopAssetType.ParticleEmitterProperty, AssetType.ParticleProperties)]
    [InlineData(EvilHopAssetType.SimpleShadowTable, AssetType.ShadowTable)]
    [InlineData(EvilHopAssetType.StreamingSound, AssetType.SoundStream)]
    [InlineData(EvilHopAssetType.StreamingTexture, AssetType.TextureStream)]
    [InlineData(EvilHopAssetType.Wireframe, AssetType.WireframeModel)]
    public void RenamedAndSwappedAssetTypesMapAccurately(EvilHopAssetType evilType, AssetType expectedDomainType)
    {
        Assert.Equal(expectedDomainType, EvilHopEnumMapper.FromEvilHop(evilType));
        Assert.Equal(evilType, EvilHopEnumMapper.ToEvilHop(expectedDomainType));
    }

    [Fact]
    public void DynaSubtypesJspInfoTrackUifnAndCustomAssetTypesMapCorrectly()
    {
        // Known DYNA subtype round-trip via subtype hash
        AssetType textBox = EvilHopEnumMapper.FromEvilHop(EvilHopAssetType.Dynamic, (uint)DynaType.game_object__text_box);
        Assert.Equal(AssetType.TextBox, textBox);
        Assert.Equal(EvilHopAssetType.Dynamic, EvilHopEnumMapper.ToEvilHop(AssetType.TextBox));
        Assert.True(EvilHopEnumMapper.TryGetDynaSubtypeHash(AssetType.TextBox, out uint textBoxHash));
        Assert.Equal((uint)DynaType.game_object__text_box, textBoxHash);

        // Unknown DYNA subtype hash -> CustomDyna
        AssetType unknownDyna = EvilHopEnumMapper.FromEvilHop(EvilHopAssetType.Dynamic, 0x12345678u);
        Assert.Equal(AssetType.CustomDyna, unknownDyna);
        Assert.Equal(EvilHopAssetType.Dynamic, EvilHopEnumMapper.ToEvilHop(AssetType.CustomDyna));
        Assert.False(EvilHopEnumMapper.TryGetDynaSubtypeHash(AssetType.CustomDyna, out _));

        // JSP vs JSPInfo
        Assert.Equal(AssetType.JSP, EvilHopEnumMapper.FromEvilHop(EvilHopAssetType.JSP, isJspInfo: false));
        Assert.Equal(AssetType.JSPInfo, EvilHopEnumMapper.FromEvilHop(EvilHopAssetType.JSP, isJspInfo: true));
        Assert.Equal(EvilHopAssetType.JSP, EvilHopEnumMapper.ToEvilHop(AssetType.JSPInfo));

        // Track (TRCK) and UIFN raw FourCC codes
        EvilHopAssetType trck = EvilHopEnumMapper.ToEvilHop(AssetType.Track);
        Assert.Equal(0x5452434Bu, (uint)trck);
        Assert.Equal(AssetType.Track, EvilHopEnumMapper.FromEvilHop(trck));

        EvilHopAssetType uifn = EvilHopEnumMapper.ToEvilHop(AssetType.UIFN);
        Assert.Equal(0x5549464Eu, (uint)uifn);
        Assert.Equal(AssetType.UIFN, EvilHopEnumMapper.FromEvilHop(uifn));

        // Unrecognized FourCC -> AssetType.Custom
        Assert.Equal(AssetType.Custom, EvilHopEnumMapper.FromEvilHop((EvilHopAssetType)0x41424344u));
    }

    [Fact]
    public void LayerTypeRoundTripsLosslesslyForAllEvilHopMembersAndGameSpecificLayerTypes()
    {
        foreach (EvilHopLayerType evilLayer in Enum.GetValues<EvilHopLayerType>())
        {
            LayerType domainLayer = EvilHopEnumMapper.FromEvilHop(evilLayer);
            Assert.Equal(evilLayer, EvilHopEnumMapper.ToEvilHop(domainLayer));
        }

        // Game-specific layer type round-trip for BFBB/Scooby (no TEXTURE_STRM slot)
        foreach (EvilHopLayerType evilLayer in Enum.GetValues<EvilHopLayerType>())
        {
            if (evilLayer == EvilHopLayerType.TextureStream)
                continue;

            int bfbbLayerId = EvilHopEnumMapper.ToGameSpecificLayerType(evilLayer, Game.BFBB);
            Assert.Equal(evilLayer, EvilHopEnumMapper.FromGameSpecificLayerType(bfbbLayerId, Game.BFBB));
        }

        // Game-specific layer type round-trip for Incredibles and TSSM (includes TEXTURE_STRM)
        foreach (Game game in new[] { Game.Incredibles, Game.TSSM, Game.ROTU, Game.RatProto })
        {
            foreach (EvilHopLayerType evilLayer in Enum.GetValues<EvilHopLayerType>())
            {
                int specificId = EvilHopEnumMapper.ToGameSpecificLayerType(evilLayer, game);
                Assert.Equal(evilLayer, EvilHopEnumMapper.FromGameSpecificLayerType(specificId, game));
            }
        }
    }

    #endregion

    #region AC2: Legacy v7 ProjectJson Deserialization

    [Fact]
    public void LegacyV7ProjectJsonDeserializesPlatformOrdinalsAndDontRenderKeys()
    {
        Assert.Equal(7, ProjectJson.getCurrentVersion);

        const string legacyJson = """
            {
              "version": 7,
              "hipPaths": ["C:\\Games\\Scooby\\level.hip"],
              "scoobyPlatforms": [0, 1, 2, 3],
              "hiddenAssets": [123456],
              "dontRender": {
                "SFX": true,
                "SDFX": true,
                "UserInterface": true,
                "UserInterfaceFont": true,
                "Track": true,
                "Villain": true,
                "NPC": true,
                "TeleportBox": true,
                "TextBox": true,
                "WaterHose": true,
                "SoundStream": true
              }
            }
            """;

        ProjectJson project = JsonConvert.DeserializeObject<ProjectJson>(legacyJson);
        Assert.NotNull(project);
        Assert.Equal(7, project.version);
        Assert.Equal([Platform.Unknown, Platform.PS2, Platform.GameCube, Platform.Xbox], project.scoobyPlatforms);

        foreach (string key in project.dontRender.Keys)
        {
            Assert.True(Enum.TryParse(key, out AssetType parsed), $"Failed to parse legacy dontRender key '{key}'");
            Assert.Equal(key, parsed.ToString());
        }
    }

    #endregion

    #region AC3: Legacy IPSettings Toolbar Asset Type Parsing

    [Fact]
    public void ParseToolbarAssetTypesRetainsLegacyAssetAndDynaSubtypeNames()
    {
        string[] savedNames =
        [
            "SFX",
            "SDFX",
            "UserInterface",
            "UserInterfaceFont",
            "Villain",
            "NPC",
            "TeleportBox",
            "FlameEmitter",
            "Springboard",
            "Track",
            "TextBox",
            "NonExistentTypeName"
        ];

        List<AssetType> parsed = MainForm.ParseToolbarAssetTypes(savedNames).ToList();

        Assert.Equal(
            [
                AssetType.SFX,
                AssetType.SDFX,
                AssetType.UserInterface,
                AssetType.UserInterfaceFont,
                AssetType.Villain,
                AssetType.NPC,
                AssetType.TeleportBox,
                AssetType.FlameEmitter,
                AssetType.Springboard,
                AssetType.Track
            ],
            parsed);
    }

    #endregion

    #region AC4: Custom Icon Pack Keys & Config.ini Matching

    [Fact]
    public void CustomIconPackConfigIniAndImageKeysMatchLegacyNames()
    {
        var availableImages = new HashSet<string>
        {
            "Default",
            "custom_sfx",
            "custom_sdfx",
            "custom_ui",
            "custom_uifont",
            "custom_villain",
            "custom_npc",
            "custom_teleport",
            "custom_snds",
            "SFX",
            "SDFX",
            "UserInterface",
            "UserInterfaceFont",
            "Villain",
            "NPC",
            "TeleportBox",
            "SoundStream"
        };

        string[] configLines =
        [
            "[Legacy Pack]",
            "# Comment line",
            "SFX = custom_sfx",
            "SDFX = custom_sdfx",
            "UserInterface = custom_ui",
            "UserInterfaceFont = custom_uifont",
            "Villain = custom_villain",
            "NPC = custom_npc",
            "TeleportBox = custom_teleport",
            "SoundStream = custom_snds"
        ];

        var (customKeys, subtypeKeys, title) = ArchiveEditor.ParseCustomImageKeys(configLines, availableImages.Contains);
        Assert.Equal("Legacy Pack", title);

        Assert.Equal("custom_sfx", ArchiveEditor.ResolveImageKey(AssetType.SFX, null, customKeys, subtypeKeys, availableImages.Contains));
        Assert.Equal("custom_sdfx", ArchiveEditor.ResolveImageKey(AssetType.SDFX, null, customKeys, subtypeKeys, availableImages.Contains));
        Assert.Equal("custom_ui", ArchiveEditor.ResolveImageKey(AssetType.UserInterface, null, customKeys, subtypeKeys, availableImages.Contains));
        Assert.Equal("custom_uifont", ArchiveEditor.ResolveImageKey(AssetType.UserInterfaceFont, null, customKeys, subtypeKeys, availableImages.Contains));
        Assert.Equal("custom_villain", ArchiveEditor.ResolveImageKey(AssetType.Villain, null, customKeys, subtypeKeys, availableImages.Contains));
        Assert.Equal("custom_npc", ArchiveEditor.ResolveImageKey(AssetType.NPC, null, customKeys, subtypeKeys, availableImages.Contains));
        Assert.Equal("custom_teleport", ArchiveEditor.ResolveImageKey(AssetType.TeleportBox, null, customKeys, subtypeKeys, availableImages.Contains));
        Assert.Equal("custom_snds", ArchiveEditor.ResolveImageKey(AssetType.SoundStream, null, customKeys, subtypeKeys, availableImages.Contains));

        // Without Config.ini override, default key matches legacy PNG filename stem
        var emptyCustom = new Dictionary<AssetType, string>();
        var emptySubtype = new Dictionary<(AssetType, string), string>();
        Assert.Equal("SFX", ArchiveEditor.ResolveImageKey(AssetType.SFX, null, emptyCustom, emptySubtype, availableImages.Contains));
        Assert.Equal("SDFX", ArchiveEditor.ResolveImageKey(AssetType.SDFX, null, emptyCustom, emptySubtype, availableImages.Contains));
        Assert.Equal("UserInterface", ArchiveEditor.ResolveImageKey(AssetType.UserInterface, null, emptyCustom, emptySubtype, availableImages.Contains));
        Assert.Equal("UserInterfaceFont", ArchiveEditor.ResolveImageKey(AssetType.UserInterfaceFont, null, emptyCustom, emptySubtype, availableImages.Contains));
        Assert.Equal("Villain", ArchiveEditor.ResolveImageKey(AssetType.Villain, null, emptyCustom, emptySubtype, availableImages.Contains));
        Assert.Equal("NPC", ArchiveEditor.ResolveImageKey(AssetType.NPC, null, emptyCustom, emptySubtype, availableImages.Contains));
        Assert.Equal("TeleportBox", ArchiveEditor.ResolveImageKey(AssetType.TeleportBox, null, emptyCustom, emptySubtype, availableImages.Contains));
        Assert.Equal("Default", ArchiveEditor.ResolveImageKey(AssetType.RawImage, null, emptyCustom, emptySubtype, availableImages.Contains));
    }

    #endregion

    #region AC5: Heavy Mod Manager Wire Strings & Discord Rich Presence

    [Theory]
    [InlineData(Game.Scooby, Platform.PS2, "HB01", "mod-1", "run Scooby PS2 HB01 mod-1")]
    [InlineData(Game.BFBB, Platform.GameCube, "JF01", "mod-2", "run BFBB GameCube JF01 mod-2")]
    [InlineData(Game.Incredibles, Platform.Xbox, "BB01", "mod-3", "run Incredibles Xbox BB01 mod-3")]
    [InlineData(Game.TSSM, Platform.PS2, "BB02", "mod-4", "run Incredibles PS2 BB02 mod-4")]
    [InlineData(Game.ROTU, Platform.GameCube, "L01", "mod-5", "run ROTU GameCube L01 mod-5")]
    [InlineData(Game.RatProto, Platform.PS2, "KT01", "mod-6", "run RatProto PS2 KT01 mod-6")]
    public void RemoteControlBuildsExpectedHeavyModManagerWireCommand(
        Game game, Platform platform, string levelName, string modId, string expected)
    {
        Assert.Equal(expected, RemoteControl.BuildHeavyModManagerRunCommand(game, platform, levelName, modId));
    }

    [Theory]
    [InlineData(Game.Scooby, null, "scooby")]
    [InlineData(Game.BFBB, null, "bfbb")]
    [InlineData(Game.Incredibles, null, "icon")]
    [InlineData(Game.Incredibles, 3, "tssm")]
    [InlineData(Game.Incredibles, 4, "incredibles")]
    [InlineData(Game.TSSM, null, "tssm")]
    [InlineData(Game.ROTU, null, "rotu")]
    [InlineData(Game.RatProto, null, "ratatouille")]
    public void DiscordRpcControllerProducesExpectedLargeImageKeys(Game game, int? gameConfigIniId, string expectedKey)
    {
        string displayKey = DiscordRPCController.GetGameDisplayKey(game, gameConfigIniId);
        Assert.Equal(expectedKey, DiscordRPCController.GetLargeImageKey(displayKey));
    }

    [Fact]
    public void DiscordRpcControllerOmitsPlatformSuffixWhenPlatformUnknown()
    {
        Assert.Equal("hb01.hip", DiscordRPCController.FormatPresenceState("hb01.hip", Platform.Unknown));
        Assert.Equal("hb01.hip - PS2", DiscordRPCController.FormatPresenceState("hb01.hip", Platform.PS2));
        Assert.Equal("hb01.hip - GameCube", DiscordRPCController.FormatPresenceState("hb01.hip", Platform.GameCube));
        Assert.Equal("hb01.hip - Xbox", DiscordRPCController.FormatPresenceState("hb01.hip", Platform.Xbox));
    }

    #endregion

    #region AC6: Game.Incredibles and Game.TSSM Parity Across Ordering & Equality Checks

    [Fact]
    public void GameOrderingAndHelperChecksTreatIncrediblesAndTssmConsistently()
    {
        Assert.True(Game.Incredibles.IsIncrediblesOrTssm());
        Assert.True(Game.TSSM.IsIncrediblesOrTssm());
        Assert.False(Game.Unknown.IsIncrediblesOrTssm());
        Assert.False(Game.Scooby.IsIncrediblesOrTssm());
        Assert.False(Game.BFBB.IsIncrediblesOrTssm());
        Assert.False(Game.ROTU.IsIncrediblesOrTssm());
        Assert.False(Game.RatProto.IsIncrediblesOrTssm());

        // Ordering invariants preserved for both Incredibles and TSSM
        Game inc = Game.Incredibles;
        Game tssm = Game.TSSM;
        Game bfbb = Game.BFBB;
        Game scooby = Game.Scooby;
        Game rotu = Game.ROTU;
        Game ratProto = Game.RatProto;

        Assert.True(inc >= Game.Incredibles && tssm >= Game.Incredibles);
        Assert.True(inc < Game.ROTU && tssm < Game.ROTU);
        Assert.True(bfbb < Game.Incredibles && bfbb < Game.TSSM);
        Assert.True(scooby <= Game.BFBB && bfbb <= Game.BFBB);
        Assert.False(inc <= Game.BFBB || tssm <= Game.BFBB);
        Assert.True(rotu >= Game.ROTU && ratProto >= Game.ROTU);
    }

    [Fact]
    public void LinkToStringTreatsTssmSameAsIncredibles()
    {
        var previousNames = Program.NameRepository;
        bool previousLegacy = HexUIntTypeConverter.Legacy;
        try
        {
            Program.NameRepository = new NameRepository();
            HexUIntTypeConverter.Legacy = false;

            var linkInc = new Link(Game.Incredibles)
            {
                EventReceiveID = (ushort)EventTSSM.EnterPlayer,
                EventSendID = (ushort)EventTSSM.Run,
                TargetAsset = 0x12345678
            };
            var linkTssm = new Link(Game.TSSM)
            {
                EventReceiveID = (ushort)EventTSSM.EnterPlayer,
                EventSendID = (ushort)EventTSSM.Run,
                TargetAsset = 0x12345678
            };

            Assert.Equal(linkInc.ToString(), linkTssm.ToString());
            Assert.Contains("EnterPlayer", linkTssm.ToString());
            Assert.Contains("Run", linkTssm.ToString());
        }
        finally
        {
            Program.NameRepository = previousNames;
            HexUIntTypeConverter.Legacy = previousLegacy;
        }
    }

    [Fact]
    public void AssetTypesAndArchiveServiceAndLayersTreatTssmSameAsIncredibles()
    {
        foreach (AssetType assetType in Enum.GetValues<AssetType>())
            Assert.Equal(AssetTypes.IsSupported(Game.Incredibles, assetType), AssetTypes.IsSupported(Game.TSSM, assetType));

        var packInc = ArchiveService.GeneratePACK(Platform.PS2, Game.Incredibles, new DateTime(2004, 10, 1), "test");
        var packTssm = ArchiveService.GeneratePACK(Platform.PS2, Game.TSSM, new DateTime(2004, 10, 1), "test");
        Assert.Equal(packInc.PVER.subVersion, packTssm.PVER.subVersion);
        Assert.Equal(packInc.PVER.clientVersion, packTssm.PVER.clientVersion);
        Assert.Equal(packInc.PVER.compatible, packTssm.PVER.compatible);

        Assert.Equal(
            TextureIOHelper.currentTextureVersion(Game.Incredibles, Platform.PS2),
            TextureIOHelper.currentTextureVersion(Game.TSSM, Platform.PS2));

        var incComparer = new LayerComparer(Game.Incredibles);
        var tssmComparer = new LayerComparer(Game.TSSM);
        foreach (LayerType layerType in Enum.GetValues<LayerType>())
        {
            Assert.Equal(
                LayerService.LayerTypeGenericToSpecific(layerType, Game.Incredibles),
                LayerService.LayerTypeGenericToSpecific(layerType, Game.TSSM));
        }

        // Verify LayerComparer produces identical sort order for Incredibles and TSSM
        var sampleLayerTypes = Enum.GetValues<LayerType>()
            .Select(lt => LayerService.LayerTypeGenericToSpecific(lt, Game.TSSM))
            .Reverse()
            .ToList();
        var sortedInc = sampleLayerTypes.OrderBy(lt => lt, incComparer).ToList();
        var sortedTssm = sampleLayerTypes.OrderBy(lt => lt, tssmComparer).ToList();
        Assert.Equal(sortedInc, sortedTssm);
    }

    #endregion
}
