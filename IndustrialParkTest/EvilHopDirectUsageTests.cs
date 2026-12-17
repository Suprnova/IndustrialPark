using System;
using System.Collections.Generic;
using System.Linq;
using HipHopFile;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Mappers;
using IndustrialPark.Assets;
using IndustrialPark.Scripting;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace IndustrialParkTest;

public class EvilHopDirectUsageTests
{
    [Fact]
    public void GameVersionAndPlatformMapLosslesslyAtHipHopBoundary()
    {
        Assert.Null(HipHopFileEnumMapper.FromHipHop(HipHopFile.Game.Unknown));
        Assert.Equal(HipHopFile.Game.Unknown, HipHopFileEnumMapper.ToHipHop((GameVersion?)null));

        Assert.Equal(GameVersion.N100F, HipHopFileEnumMapper.FromHipHop(HipHopFile.Game.Scooby));
        Assert.Equal(GameVersion.BFBB, HipHopFileEnumMapper.FromHipHop(HipHopFile.Game.BFBB));
        Assert.Equal(GameVersion.Incredibles, HipHopFileEnumMapper.FromHipHop(HipHopFile.Game.Incredibles));
        Assert.Equal(GameVersion.ROTU, HipHopFileEnumMapper.FromHipHop(HipHopFile.Game.ROTU));
        Assert.Equal(GameVersion.Ratatouille, HipHopFileEnumMapper.FromHipHop(HipHopFile.Game.RatProto));

        // TSSM maps to HipHopFile.Game.Incredibles at the HipHopFile boundary
        Assert.Equal(HipHopFile.Game.Incredibles, HipHopFileEnumMapper.ToHipHop(GameVersion.TSSM));

        Assert.Null(HipHopFileEnumMapper.FromHipHop(HipHopFile.Platform.Unknown));
        Assert.Equal(HipHopFile.Platform.Unknown, HipHopFileEnumMapper.ToHipHop((Platform?)null));
        Assert.Equal(Platform.GameCube, HipHopFileEnumMapper.FromHipHop(HipHopFile.Platform.GameCube));
        Assert.Equal(Platform.Xbox, HipHopFileEnumMapper.FromHipHop(HipHopFile.Platform.Xbox));
        Assert.Equal(Platform.PlayStation2, HipHopFileEnumMapper.FromHipHop(HipHopFile.Platform.PS2));

        Assert.Equal(HipHopFile.Platform.GameCube, HipHopFileEnumMapper.ToHipHop(Platform.GameCube));
        Assert.Equal(HipHopFile.Platform.Xbox, HipHopFileEnumMapper.ToHipHop(Platform.Xbox));
        Assert.Equal(HipHopFile.Platform.PS2, HipHopFileEnumMapper.ToHipHop(Platform.PlayStation2));
    }

    [Fact]
    public void AssetTypeFourCCAndCustomCodesWorkDirectlyOnEvilHopEnum()
    {
        Assert.Equal("SIMP", AssetType.SimpleObject.GetCode());
        Assert.Equal("DYNA", AssetType.Dynamic.GetCode());
        Assert.Equal("JSP ", AssetType.JSP.GetCode());
        Assert.Equal("NPC ", AssetType.NPC.GetCode());
        Assert.Equal("VIL ", AssetType.Villain.GetCode());
        Assert.Equal("TRCK", EvilHopExtensions.AssetTypeTrack.GetCode());
        Assert.Equal("UIFN", EvilHopExtensions.AssetTypeUIFN.GetCode());

        // Custom 4-byte codes round-trip losslessly through AssetType without needing AssetType.Custom
        foreach (string code in new[] { "ABCD", "XYZ ", "\u00ffX\0 " })
        {
            var custom = EvilHopExtensions.AssetTypeFromCode(code);
            Assert.False(custom.IsKnownAssetType());
            Assert.Equal(code, custom.GetCode());
            Assert.Equal(HipHopFile.AssetType.Custom, HipHopFileEnumMapper.ToHipHop(custom));
        }

        // NPC / Villain swap at HipHopFile boundary
        Assert.Equal(AssetType.NPC, HipHopFileEnumMapper.FromHipHop(HipHopFile.AssetType.Villain));
        Assert.Equal(AssetType.Villain, HipHopFileEnumMapper.FromHipHop(HipHopFile.AssetType.NPC));
        Assert.Equal(HipHopFile.AssetType.Villain, HipHopFileEnumMapper.ToHipHop(AssetType.NPC));
        Assert.Equal(HipHopFile.AssetType.NPC, HipHopFileEnumMapper.ToHipHop(AssetType.Villain));
    }

    [Fact]
    public void DynamicKindSupportsNamedUnnamedAndCustomHashes()
    {
        // 3 DYNA types unnamed in EvilHop 0.8.0
        Assert.True(EvilHopExtensions.DynamicKindWaterHose.IsKnownDynamicKind());
        Assert.True(EvilHopExtensions.DynamicKindEnemySB.IsKnownDynamicKind());
        Assert.True(EvilHopExtensions.DynamicKindCameraTransitionPath.IsKnownDynamicKind());

        Assert.Equal("WaterHose", AssetKind.FromDynamic(EvilHopExtensions.DynamicKindWaterHose).LegacyName);
        Assert.Equal("EnemySB", AssetKind.FromDynamic(EvilHopExtensions.DynamicKindEnemySB).LegacyName);
        Assert.Equal("CameraTransitionPath", AssetKind.FromDynamic(EvilHopExtensions.DynamicKindCameraTransitionPath).LegacyName);

        // Arbitrary unknown custom DYNA hash
        var customDyna = (DynamicKind)0x12345678u;
        Assert.False(customDyna.IsKnownDynamicKind());
        Assert.Equal("CustomDyna", AssetKind.FromDynamic(customDyna).LegacyName);
    }

    [Fact]
    public void LegacyAssetNameTablePreservesAll17RenamesSwapJspInfoAndDynas()
    {
        (AssetKind Kind, string LegacyName)[] expected =
        [
            (AssetType.CutsceneTable, "CutsceneTableOfContents"),
            (AssetType.DestructibleAsset, "Destructible"),
            (AssetType.Fly, "Flythrough"),
            (AssetType.LODTable, "LevelOfDetailTable"),
            (AssetType.NPC, "Villain"),
            (AssetType.ParticleEmitterProperty, "ParticleProperties"),
            (AssetType.SimpleShadowTable, "ShadowTable"),
            (AssetType.SoundEffect, "SDFX"),
            (AssetType.SoundFX, "SFX"),
            (AssetType.StreamingSound, "SoundStream"),
            (AssetType.StreamingTexture, "TextureStream"),
            (AssetType.UI, "UserInterface"),
            (AssetType.UIFont, "UserInterfaceFont"),
            (AssetType.UIMotion, "UserInterfaceMotion"),
            (AssetType.Villain, "NPC"),
            (AssetType.VillainProperties, "NPCProperties"),
            (AssetType.Wireframe, "WireframeModel"),
            (AssetKind.JspInfo, "JSPInfo"),
            (EvilHopExtensions.AssetTypeTrack, "Track"),
            (EvilHopExtensions.AssetTypeUIFN, "UIFN"),
            (DynamicKind.Teleport, "TeleportBox"),
            (DynamicKind.FlameEmitter, "FlameEmitter"),
            (DynamicKind.ContextObjectSpringboard, "Springboard"),
            (DynamicKind.NPCSettings, "NPCSettingsObject"),
            (DynamicKind.Unknown2, "Unknown_EBC04E7B"),
        ];

        foreach (var (kind, legacyName) in expected)
        {
            Assert.Equal(legacyName, LegacyAssetNameTable.GetLegacyName(kind));
            Assert.True(LegacyAssetNameTable.TryParse(legacyName, out var parsed), $"Failed to parse legacy name '{legacyName}'");
            Assert.Equal(kind, parsed);
        }

        // Canonical EvilHop names also parse (except NPC/Villain where legacy takes precedence)
        Assert.True(LegacyAssetNameTable.TryParse("SoundFX", out var sfx));
        Assert.Equal((AssetKind)AssetType.SoundFX, sfx);
        Assert.True(LegacyAssetNameTable.TryParse("SoundEffect", out var sdfx));
        Assert.Equal((AssetKind)AssetType.SoundEffect, sdfx);
        Assert.True(LegacyAssetNameTable.TryParse("Teleport", out var tp));
        Assert.Equal((AssetKind)DynamicKind.Teleport, tp);
    }

    [Fact]
    public void ProjectJsonV7DeserializesLegacyPlatformOrdinalsAndDontRenderKeys()
    {
        Assert.Equal(7, ProjectJson.getCurrentVersion);

        // Legacy v7 integer ordinals: 0=Unknown(null), 1=PS2, 2=GameCube, 3=Xbox
        const string legacyJson = """
        {
            "version": 7,
            "hips": ["a.hip", "b.hip", "c.hip", "d.hip"],
            "scoobyPlatforms": [0, 1, 2, 3],
            "dontRender": {
                "SFX": true,
                "SDFX": true,
                "TeleportBox": true,
                "Villain": true,
                "NPC": true,
                "JSPInfo": true
            }
        }
        """;

        var project = JsonConvert.DeserializeObject<ProjectJson>(legacyJson);
        Assert.NotNull(project);
        Assert.Equal([null, Platform.PlayStation2, Platform.GameCube, Platform.Xbox], project.scoobyPlatforms);

        // Round-trip preserves legacy v7 integer ordinals on disk
        var reserialized = JObject.Parse(JsonConvert.SerializeObject(project));
        Assert.Equal([0, 1, 2, 3], reserialized["scoobyPlatforms"]!.Values<int>().ToArray());

        // Legacy dontRender keys parse to the right AssetKinds
        var parsedKinds = project.dontRender.Keys.Select(s =>
        {
            Assert.True(LegacyAssetNameTable.TryParse(s, out var k), $"Failed to parse dontRender entry '{s}'");
            return k;
        }).ToList();
        Assert.Contains((AssetKind)AssetType.SoundFX, parsedKinds);
        Assert.Contains((AssetKind)AssetType.SoundEffect, parsedKinds);
        Assert.Contains((AssetKind)DynamicKind.Teleport, parsedKinds);
        Assert.Contains((AssetKind)AssetType.NPC, parsedKinds);
        Assert.Contains((AssetKind)AssetType.Villain, parsedKinds);
        Assert.Contains(AssetKind.JspInfo, parsedKinds);
    }

    [Fact]
    public void ParseToolbarAssetTypesAcceptsLegacyAndCanonicalNames()
    {
        var parsed = MainForm.ParseToolbarAssetTypes(["SFX", "SDFX", "TeleportBox", "FlameEmitter", "Springboard", "SimpleObject"]);

        Assert.Contains((AssetKind)AssetType.SoundFX, parsed);
        Assert.Contains((AssetKind)AssetType.SoundEffect, parsed);
        Assert.Contains((AssetKind)DynamicKind.Teleport, parsed);
        Assert.Contains((AssetKind)DynamicKind.FlameEmitter, parsed);
        Assert.Contains((AssetKind)DynamicKind.ContextObjectSpringboard, parsed);
        Assert.Contains((AssetKind)AssetType.SimpleObject, parsed);
    }

    [Fact]
    public void CustomImageKeysAndResolutionPreserveLegacyFilenamesAndConfigIni()
    {
        var knownKeys = new HashSet<string>(["SDFX", "Sound", "Portal", "Enemy", "Model", "SimpleObject"]);
        var (customKeys, subtypeKeys, _) = ArchiveEditor.ParseCustomImageKeys([
            "SFX=Sound",
            "TeleportBox=Portal",
            "Villain=Enemy",
            "NPC=Enemy",
            "JSPInfo=Model"
        ], knownKeys.Contains);

        Assert.Equal("Sound", customKeys[AssetType.SoundFX]);
        Assert.Equal("Portal", customKeys[DynamicKind.Teleport]);
        Assert.Equal("Enemy", customKeys[AssetType.NPC]);
        Assert.Equal("Enemy", customKeys[AssetType.Villain]);
        Assert.Equal("Model", customKeys[AssetKind.JspInfo]);

        Assert.Equal("SDFX", ArchiveEditor.ResolveImageKey(AssetType.SoundEffect, null, customKeys, subtypeKeys, knownKeys.Contains));
        Assert.Equal("Sound", ArchiveEditor.ResolveImageKey(AssetType.SoundFX, null, customKeys, subtypeKeys, knownKeys.Contains));
        Assert.Equal("Portal", ArchiveEditor.ResolveImageKey(DynamicKind.Teleport, null, customKeys, subtypeKeys, knownKeys.Contains));
        Assert.Equal("Model", ArchiveEditor.ResolveImageKey(AssetKind.JspInfo, null, customKeys, subtypeKeys, knownKeys.Contains));
    }

    [Fact]
    public void WireStringsForRemoteControlAndDiscordRpcAreExplicit()
    {
        Assert.Equal("Scooby", RemoteControl.FormatGameForHeavyModManager(GameVersion.N100F));
        Assert.Equal("BFBB", RemoteControl.FormatGameForHeavyModManager(GameVersion.BFBB));
        Assert.Equal("Incredibles", RemoteControl.FormatGameForHeavyModManager(GameVersion.Incredibles));
        Assert.Equal("Incredibles", RemoteControl.FormatGameForHeavyModManager(GameVersion.TSSM));
        Assert.Equal("ROTU", RemoteControl.FormatGameForHeavyModManager(GameVersion.ROTU));
        Assert.Equal("RatProto", RemoteControl.FormatGameForHeavyModManager(GameVersion.Ratatouille));
        Assert.Equal("Unknown", RemoteControl.FormatGameForHeavyModManager(null));

        Assert.Equal("GameCube", RemoteControl.FormatPlatformForHeavyModManager(Platform.GameCube));
        Assert.Equal("PS2", RemoteControl.FormatPlatformForHeavyModManager(Platform.PlayStation2));
        Assert.Equal("Xbox", RemoteControl.FormatPlatformForHeavyModManager(Platform.Xbox));
        Assert.Equal("Unknown", RemoteControl.FormatPlatformForHeavyModManager(null));

        Assert.Equal("Scooby", DiscordRPCController.GetGameDisplayKey(GameVersion.N100F));
        Assert.Equal("BFBB", DiscordRPCController.GetGameDisplayKey(GameVersion.BFBB));
        Assert.Equal("TSSM", DiscordRPCController.GetGameDisplayKey(GameVersion.TSSM));
        Assert.Equal("TSSM", DiscordRPCController.GetGameDisplayKey(GameVersion.Incredibles, 3));
        Assert.Equal("Incredibles", DiscordRPCController.GetGameDisplayKey(GameVersion.Incredibles, 4));
        Assert.Equal("Unknown", DiscordRPCController.GetGameDisplayKey(GameVersion.Incredibles));
        Assert.Equal("ROTU", DiscordRPCController.GetGameDisplayKey(GameVersion.ROTU));
        Assert.Equal("Ratatouille", DiscordRPCController.GetGameDisplayKey(GameVersion.Ratatouille));
        Assert.Equal("Unknown", DiscordRPCController.GetGameDisplayKey(null));

        Assert.Equal("scooby", DiscordRPCController.GetLargeImageKey("Scooby"));
        Assert.Equal("bfbb", DiscordRPCController.GetLargeImageKey("BFBB"));
        Assert.Equal("tssm", DiscordRPCController.GetLargeImageKey("TSSM"));
        Assert.Equal("incredibles", DiscordRPCController.GetLargeImageKey("Incredibles"));
        Assert.Equal("rotu", DiscordRPCController.GetLargeImageKey("ROTU"));
        Assert.Equal("ratatouille", DiscordRPCController.GetLargeImageKey("Ratatouille"));
        Assert.Equal("icon", DiscordRPCController.GetLargeImageKey("Unknown"));

        Assert.Equal("PS2", DiscordRPCController.FormatPlatformLabel(Platform.PlayStation2));
        Assert.Equal("GameCube", DiscordRPCController.FormatPlatformLabel(Platform.GameCube));
        Assert.Equal("Xbox", DiscordRPCController.FormatPlatformLabel(Platform.Xbox));
        Assert.Equal("", DiscordRPCController.FormatPlatformLabel(null));
    }

    [Fact]
    public void AssetClipboardSerializesFourCCAndExplicitGamePlatformStringsAndReadsLegacyOrdinals()
    {
        var record = new AssetRecord("test_simp", AssetType.SimpleObject, AssetFlags.None, [1, 2, 3], GameVersion.TSSM, Platform.PlayStation2);
        var clipboard = new List<AssetClipboard> { new(record, null, null, GameVersion.TSSM) };
        var json = JsonConvert.SerializeObject(clipboard);

        var arr = JArray.Parse(json);
        var header = (JObject)arr[0]["AHDR"]!;
        Assert.Equal(JTokenType.String, header["assetType"]!.Type);
        Assert.Equal("SIMP", header["assetType"]!.Value<string>());
        Assert.Equal(JTokenType.String, header["game"]!.Type);
        Assert.Equal("TSSM", header["game"]!.Value<string>());
        Assert.Equal(JTokenType.String, header["platform"]!.Type);
        Assert.Equal("PlayStation2", header["platform"]!.Value<string>());

        var restored = JsonConvert.DeserializeObject<List<AssetClipboard>>(json);
        Assert.NotNull(restored);
        Assert.Equal(AssetType.SimpleObject, restored[0].AHDR.assetType);
        Assert.Equal(GameVersion.TSSM, restored[0].AHDR.game);
        Assert.Equal(Platform.PlayStation2, restored[0].AHDR.platform);

        // Backward-compatible reading of legacy integer ordinals:
        // HipHopFile.Game.BFBB = 2, HipHopFile.Platform.PS2 = 1, HipHopFile.AssetType.SimpleObject = (int)HipHopFile.AssetType.SimpleObject
        string legacyClipboardJson = $$"""
        [
            {
                "AHDR": {
                    "assetID": 12345,
                    "assetType": {{(int)HipHopFile.AssetType.SimpleObject}},
                    "flags": 0,
                    "assetName": "legacy_simp",
                    "assetFileName": "",
                    "checksum": 0,
                    "data": "AQID",
                    "game": {{(int)HipHopFile.Game.BFBB}},
                    "platform": {{(int)HipHopFile.Platform.PS2}}
                }
            }
        ]
        """;

        var legacyRestored = JsonConvert.DeserializeObject<List<AssetClipboard>>(legacyClipboardJson);
        Assert.NotNull(legacyRestored);
        Assert.Equal(AssetType.SimpleObject, legacyRestored[0].AHDR.assetType);
        Assert.Equal(GameVersion.BFBB, legacyRestored[0].AHDR.game);
        Assert.Equal(Platform.PlayStation2, legacyRestored[0].AHDR.platform);

        // Legacy JSPInfo clipboard (integer ordinal, no isJspInfo field) must restore isJspInfo = true
        string legacyJspInfoJson = $$"""
        [
            {
                "AHDR": {
                    "assetID": 54321,
                    "assetType": {{(int)HipHopFile.AssetType.JSPInfo}},
                    "flags": 0,
                    "assetName": "legacy_jspinfo",
                    "assetFileName": "",
                    "checksum": 0,
                    "data": "AQID",
                    "game": {{(int)HipHopFile.Game.BFBB}},
                    "platform": {{(int)HipHopFile.Platform.GameCube}}
                }
            }
        ]
        """;

        var legacyJspInfoRestored = JsonConvert.DeserializeObject<List<AssetClipboard>>(legacyJspInfoJson);
        Assert.NotNull(legacyJspInfoRestored);
        Assert.Equal(AssetType.JSP, legacyJspInfoRestored[0].AHDR.assetType);
        Assert.True(legacyJspInfoRestored[0].AHDR.isJspInfo);
        Assert.Equal(AssetKind.JspInfo, legacyJspInfoRestored[0].AHDR.ToAssetRecord().AssetKind);
    }

    [Fact]
    public void UserScriptOptionsKeepHipHopFileDropEvilHopAssetsAndAliasDynamicKindWithoutAmbiguity()
    {
        var options = ScriptEditorForm.CreateScriptOptions();
        Assert.Contains("EvilHop.Common", options.Imports);
        Assert.Contains("HipHopFile", options.Imports);
        Assert.DoesNotContain("EvilHop.Assets", options.Imports);

        // Verify a script naming Asset, Link, BaseAsset, EntityAsset, Motion, AHDRFlags, Section_AHDR,
        // DynamicKind, AssetType, LayerType, Platform, and GameVersion compiles with zero errors (no CS0104).
        const string scriptCode = """
            Asset a = null;
            Link l = null;
            BaseAsset b = null;
            EntityAsset e = null;
            Motion m = null;
            AHDRFlags f = AHDRFlags.SOURCE_VIRTUAL;
            Section_AHDR h = null;
            DynamicKind dk = DynamicKind.Teleport;
            AssetType at = AssetType.SimpleObject;
            LayerType lt = LayerType.Default;
            Platform p = Platform.GameCube;
            GameVersion g = GameVersion.BFBB;
            return (a, l, b, e, m, f, h, dk, at, lt, p, g);
            """;

        var diagnostics = ScriptEditorForm.CreateScript(scriptCode).Compile(TestContext.Current.CancellationToken);
        var errors = diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).ToList();
        Assert.Empty(errors);
    }

    [Fact]
    public void LayerTypesForPreIncrediblesIncludeCutsceneTableAndExcludeTextureStream()
    {
        var bfbbLayers = ArchiveEditor.GetLayerTypesForGame(GameVersion.BFBB);
        Assert.Contains(LayerType.CutsceneTable, bfbbLayers);
        Assert.DoesNotContain(LayerType.TextureStream, bfbbLayers);

        var scoobyLayers = ArchiveEditor.GetLayerTypesForGame(GameVersion.N100F);
        Assert.Contains(LayerType.CutsceneTable, scoobyLayers);
        Assert.DoesNotContain(LayerType.TextureStream, scoobyLayers);

        var incrediblesLayers = ArchiveEditor.GetLayerTypesForGame(GameVersion.Incredibles);
        Assert.Contains(LayerType.CutsceneTable, incrediblesLayers);
        Assert.Contains(LayerType.TextureStream, incrediblesLayers);
    }

    [Fact]
    public void JspInfoPreservesAssetKindAcrossRecordRoundTripAndAutoLayers()
    {
        var jspInfo = new AssetJSP_INFO("LEVEL_JSPINFO", GameVersion.BFBB, Platform.GameCube)
        {
            JSP_AssetIDs = []
        };

        var record = AssetService.BuildAssetRecord(jspInfo, Platform.GameCube);
        Assert.Equal(AssetKind.JspInfo, record.AssetKind);
        Assert.Equal(AssetType.JSP, record.AssetType);

        var restored = Assert.IsType<AssetJSP_INFO>(AssetService.ConvertRecordToAsset(record, false, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.True(restored.IsJspInfo);
        Assert.Equal(AssetKind.JspInfo, restored.AssetKind);

        restored.JSP_AssetIDs = [];
        var layers = LayerService.BuildLayers([restored], GameVersion.BFBB);
        Assert.Contains(layers, l => l.Type == LayerType.JSPInfo && l.AssetIDs.Contains(restored.assetID));

        var clipboard = AssetService.AssetsToClipboard([restored], Platform.GameCube, (_, d) => d);
        Assert.Single(clipboard);
        Assert.Null(clipboard[0].rwVersion);
        Assert.True(clipboard[0].AHDR.isJspInfo);

        var pasted = AssetService.ClipboardToAssets(Platform.GameCube, GameVersion.BFBB, false, true, _ => false, false, clipboard);
        Assert.Single(pasted);
        Assert.IsType<AssetJSP_INFO>(pasted[0]);

        // Cross-game paste (e.g., BFBB -> Incredibles/N100F) must skip the RW version prompt even if rwVersion is mismatched.
        var crossGameClipboard = new List<AssetClipboard>
        {
            new(clipboard[0].AHDR.ToAssetRecord(), clipboard[0].jspExtraInfo, RenderWareFile.RWVersion.Undefined, GameVersion.BFBB)
        };
        var pastedCrossGame = AssetService.ClipboardToAssets(Platform.GameCube, GameVersion.Incredibles, false, true, _ => false, false, crossGameClipboard);
        Assert.Single(pastedCrossGame);
        Assert.IsType<AssetJSP_INFO>(pastedCrossGame[0]);

        // Archive.SetAssetData (replace data) on a JSPInfo must keep it as AssetJSP_INFO rather than turning it into AssetJSP.
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "test", false, false, false);
        archive.AddNewAsset(restored, 0);
        archive.SetAssetData(restored.assetID, restored.Serialize(Endianness.Big), GameVersion.BFBB, Platform.GameCube);
        var replaced = Assert.IsType<AssetJSP_INFO>(archive.GetAsset(restored.assetID));
        Assert.Equal(AssetKind.JspInfo, replaced.AssetKind);
    }

    [Fact]
    public void TssmMatchesIncrediblesInExtensionsAssetTypesAndNgmsFormat()
    {
        Assert.True(GameVersion.Incredibles.IsIncrediblesOrTssm());
        Assert.True(GameVersion.TSSM.IsIncrediblesOrTssm());
        Assert.False(GameVersion.N100F.IsIncrediblesOrTssm());
        Assert.False(GameVersion.BFBB.IsIncrediblesOrTssm());
        Assert.False(GameVersion.ROTU.IsIncrediblesOrTssm());
        Assert.False(GameVersion.Ratatouille.IsIncrediblesOrTssm());

        Assert.Equal(
            AssetTypes.IsSupported(GameVersion.Incredibles, AssetType.NavigationMesh),
            AssetTypes.IsSupported(GameVersion.TSSM, AssetType.NavigationMesh));

        // Verify AssetNGMS uses v1 format for both Incredibles and TSSM, and v2 for ROTU
        static byte[] BuildNgmsData(GameVersion game)
        {
            var ahdr = HipHopFileEnumMapper.CreateAHDR("test_ngms", AssetType.NavigationMesh, 0, BuildMinimalV1Ngms(), game, Platform.GameCube);
            var ngms = new AssetNGMS(ahdr, new EndianBinaryReader(ahdr.data, Endianness.Big));
            ngms.SetGame(game);
            return ngms.Serialize(Endianness.Big);
        }

        static byte[] BuildMinimalV1Ngms()
        {
            using var w = new EndianBinaryWriter(Endianness.Big);
            w.Write(0u); // GridAssetID
            w.Write(0u); // MeshAssetID
            w.Write(0);  // SubMeshCount
            w.Write(0);  // ExitCount
            w.Write(0);  // SubMeshExitsCount
            w.Write(0);  // MaxExits
            return w.ToArray();
        }

        var incrediblesBytes = BuildNgmsData(GameVersion.Incredibles);
        var tssmBytes = BuildNgmsData(GameVersion.TSSM);
        Assert.Equal(incrediblesBytes, tssmBytes);
        Assert.Equal(24, tssmBytes.Length); // v1 header is 6 * 4 = 24 bytes (v2 adds extra fields)
    }

    [Fact]
    public void RoomBitReportHeaderFormatsPlayStation2AsPs2()
    {
        var archive = new Archive(Platform.PlayStation2, GameVersion.BFBB, DateTime.UtcNow, "test", false, false, false);

        var ps2State = IndustrialPark.SaveFile.SaveFileScene.Read(archive, Platform.PlayStation2, new byte[400]);
        string ps2Report = IndustrialPark.SaveFile.SaveFileScene.GenerateReport(ps2State);
        Assert.StartsWith("BFBB PS2 room bit report", ps2Report);

        var gcState = IndustrialPark.SaveFile.SaveFileScene.Read(archive, Platform.GameCube, new byte[400]);
        string gcReport = IndustrialPark.SaveFile.SaveFileScene.GenerateReport(gcState);
        Assert.StartsWith("BFBB GameCube room bit report", gcReport);
    }
}
