using IndustrialPark.SaveFile;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Xunit;

namespace IndustrialParkTest.Hans;

public class HansClipboardAndGuardTests
{
    [Fact]
    public void CopyAndPasteRoundTrip_PreservesSectionDataAcrossSectionTypes()
    {
        var room = new Section_ROOM { SceneID = "HB01", SavePlatform = Platform.PlayStation2 };
        string roomJson = HansClipboardHelper.SerializeBlock(room);
        var pastedRoom = Assert.IsType<Section_ROOM>(HansClipboardHelper.DeserializeBlock(roomJson, SaveFileGame.BFBB));
        Assert.Equal("HB01", pastedRoom.SceneID);
        Assert.Equal(Platform.PlayStation2, pastedRoom.SavePlatform);
        Assert.Equal(SaveFileSection.ROOM, pastedRoom.sectionIdentifier);

        var scene = new Section_Scene { SceneID = "JF01", SavePlatform = Platform.GameCube };
        scene.Data[12] = 0x5A;
        string sceneJson = HansClipboardHelper.SerializeBlock(scene);
        var pastedScene = Assert.IsType<Section_Scene>(HansClipboardHelper.DeserializeBlock(sceneJson, SaveFileGame.BFBB));
        Assert.Equal("JF01", pastedScene.SceneID);
        Assert.Equal(0x5A, pastedScene.Data[12]);
        Assert.Equal(SaveFileSection.Scene, pastedScene.sectionIdentifier);

        var counter = new Section_CNTR(SaveFileGame.BFBB) { SavePlatform = Platform.PlayStation2 };
        counter.Data[7] = 0xC3;
        string counterJson = HansClipboardHelper.SerializeBlock(counter);
        var pastedCounter = Assert.IsType<Section_CNTR>(HansClipboardHelper.DeserializeBlock(counterJson, SaveFileGame.BFBB));
        Assert.Equal(counter.Data, pastedCounter.Data);
        Assert.Equal(SaveFileSection.CNTR, pastedCounter.sectionIdentifier);

        var gdat = new Section_GDAT { Checksum = 0x12345678 };
        var pastedGdat = Assert.IsType<Section_GDAT>(HansClipboardHelper.DeserializeBlock(HansClipboardHelper.SerializeBlock(gdat), SaveFileGame.BFBB));
        Assert.Equal(0x12345678u, pastedGdat.Checksum);

        var ledr = new Section_LEDR(SaveFileGame.BFBB) { LevelLabel = "Bikini Bottom", GameProgress = 42 };
        var pastedLedr = Assert.IsType<Section_LEDR>(HansClipboardHelper.DeserializeBlock(HansClipboardHelper.SerializeBlock(ledr), SaveFileGame.BFBB));
        Assert.Equal("Bikini Bottom", pastedLedr.LevelLabel);
        Assert.Equal(42, pastedLedr.GameProgress);

        var plyr = new Section_PLYR();
        plyr.Data[4] = 0x99;
        var pastedPlyr = Assert.IsType<Section_PLYR>(HansClipboardHelper.DeserializeBlock(HansClipboardHelper.SerializeBlock(plyr), SaveFileGame.BFBB));
        Assert.Equal(0x99, pastedPlyr.Data[4]);

        var sfil = new Section_SFIL { UnknownText = "filler", PaddingSize = 8 };
        var pastedSfil = Assert.IsType<Section_SFIL>(HansClipboardHelper.DeserializeBlock(HansClipboardHelper.SerializeBlock(sfil), SaveFileGame.BFBB));
        Assert.Equal("filler", pastedSfil.UnknownText);
        Assert.Equal(8, pastedSfil.PaddingSize);

        var svid = new Section_SVID { Version = 7 };
        var pastedSvid = Assert.IsType<Section_SVID>(HansClipboardHelper.DeserializeBlock(HansClipboardHelper.SerializeBlock(svid), SaveFileGame.BFBB));
        Assert.Equal(7, pastedSvid.Version);
    }

    [Theory]
    [InlineData(SaveFileGame.BFBB, typeof(Section_PREF_BFBB))]
    [InlineData(SaveFileGame.Scooby, typeof(Section_PREF_Scooby))]
    [InlineData(SaveFileGame.Movie, typeof(Section_PREF_TSSM))]
    [InlineData(SaveFileGame.Incredibles, typeof(Section_PREF_TSSM))]
    public void CopyAndPasteRoundTrip_ResolvesPrefTypeByGame(SaveFileGame game, Type expectedType)
    {
        Block source = game switch
        {
            SaveFileGame.BFBB => new Section_PREF_BFBB { MusicVolume = 0.5f, SfxVolume = 0.75f },
            SaveFileGame.Scooby => new Section_PREF_Scooby { MusicVolume = 0.25f, SfxVolume = 0.5f },
            _ => new Section_PREF_TSSM { MusicVolume = 0.8f, SfxVolume = 0.6f, Unknown = 12 }
        };

        string written = null;
        Assert.True(HansClipboardHelper.TryCopyBlock(source, text => written = text, out string copyError));
        Assert.Null(copyError);
        Assert.NotNull(written);

        Assert.True(HansClipboardHelper.TryPasteBlock(() => written, game, out Block pasted, out string pasteError));
        Assert.Null(pasteError);
        Assert.IsType(expectedType, pasted);
        Assert.Equal(SaveFileSection.PREF, pasted.sectionIdentifier);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{not valid json")]
    public void DeserializeBlock_RejectsEmptyNullAndMalformedOuterPayloads(string payload)
    {
        Assert.Throws<InvalidDataException>(() => HansClipboardHelper.DeserializeBlock(payload, SaveFileGame.BFBB));
    }

    [Fact]
    public void DeserializeBlock_RejectsInnerNullAndMalformedJson()
    {
        string innerNull = JsonConvert.SerializeObject((SaveFileSection.ROOM, "null"));
        Assert.Throws<InvalidDataException>(() => HansClipboardHelper.DeserializeBlock(innerNull, SaveFileGame.BFBB));

        string innerWhitespace = JsonConvert.SerializeObject((SaveFileSection.GDAT, "   "));
        Assert.Throws<InvalidDataException>(() => HansClipboardHelper.DeserializeBlock(innerWhitespace, SaveFileGame.BFBB));

        string innerMalformed = JsonConvert.SerializeObject((SaveFileSection.ROOM, "{not json"));
        Assert.Throws<InvalidDataException>(() => HansClipboardHelper.DeserializeBlock(innerMalformed, SaveFileGame.BFBB));
    }

    [Fact]
    public void DeserializeBlock_RejectsUnknownSectionAndUnsupportedPrefGame()
    {
        string unknownSection = JsonConvert.SerializeObject(((SaveFileSection)999, "{}"));
        Assert.Throws<InvalidDataException>(() => HansClipboardHelper.DeserializeBlock(unknownSection, SaveFileGame.BFBB));

        string prefPayload = HansClipboardHelper.SerializeBlock(new Section_PREF_BFBB());
        Assert.Throws<InvalidDataException>(() => HansClipboardHelper.DeserializeBlock(prefPayload, (SaveFileGame)999));
    }

    [Fact]
    public void TryCopyBlock_CatchesExternalAndThreadStateExceptionsAndGuardsNullInputs()
    {
        var block = new Section_ROOM { SceneID = "HB01" };

        Assert.False(HansClipboardHelper.TryCopyBlock(null, _ => { }, out string nullBlockError));
        Assert.False(string.IsNullOrWhiteSpace(nullBlockError));

        Assert.False(HansClipboardHelper.TryCopyBlock(block, null, out string nullWriterError));
        Assert.False(string.IsNullOrWhiteSpace(nullWriterError));

        Assert.False(HansClipboardHelper.TryCopyBlock(
            block,
            _ => throw new ExternalException("clipboard locked"),
            out string externalError));
        Assert.Equal("clipboard locked", externalError);

        Assert.False(HansClipboardHelper.TryCopyBlock(
            block,
            _ => throw new ThreadStateException("requires STA"),
            out string staError));
        Assert.Equal("requires STA", staError);
    }

    [Fact]
    public void TryPasteBlock_CatchesClipboardAndValidationExceptionsWithoutReturningBlock()
    {
        Assert.False(HansClipboardHelper.TryPasteBlock(null, SaveFileGame.BFBB, out Block block, out string error));
        Assert.Null(block);
        Assert.False(string.IsNullOrWhiteSpace(error));

        Assert.False(HansClipboardHelper.TryPasteBlock(
            () => throw new ExternalException("ole read failed"),
            SaveFileGame.BFBB,
            out block,
            out error));
        Assert.Null(block);
        Assert.Equal("ole read failed", error);

        Assert.False(HansClipboardHelper.TryPasteBlock(
            () => throw new ThreadStateException("non-sta read"),
            SaveFileGame.BFBB,
            out block,
            out error));
        Assert.Null(block);
        Assert.Equal("non-sta read", error);

        Assert.False(HansClipboardHelper.TryPasteBlock(
            () => JsonConvert.SerializeObject((SaveFileSection.PREF, "{}")),
            (SaveFileGame)999,
            out block,
            out error));
        Assert.Null(block);
        Assert.Contains("PREF", error);
    }
}
