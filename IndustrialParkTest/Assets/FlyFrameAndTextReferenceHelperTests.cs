using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System.Collections.Generic;
using System.IO;
using Xunit;
using IndustrialPark.Other;
using EvilAssetId = EvilHop.Common.AssetId;

namespace IndustrialParkTest.Assets;

public class FlyFrameAndTextReferenceHelperTests
{
    [Fact]
    public void FlyFrame_BinaryRoundTrip_AndSimilarity_PreserveAllFields()
    {
        var original = new FlyFrame
        {
            FrameNumber = 12,
            CameraNormalizedRight = new WireVector(1f, 0f, 0f),
            CameraNormalizedUp = new WireVector(0f, 1f, 0f),
            CameraNormalizedBackward = new WireVector(0f, 0f, 1f),
            CameraPosition = new WireVector(10.5f, -4.25f, 33.75f),
            ApertureX = 0.75f,
            ApertureY = 0.5625f,
            Focal = 1.5f
        };

        using var ms = new MemoryStream();
        using (var writer = EndianIO.CreateWriter(ms, Endianness.Little, leaveOpen: true))
            original.Serialize(writer);

        ms.Position = 0;
        using var reader = new BinaryReader(ms);
        var roundTripped = new FlyFrame(reader);

        Assert.Equal(12, roundTripped.FrameNumber);
        Assert.Equal(10.5f, (float)roundTripped.CameraPosition.X);
        Assert.Equal(-4.25f, (float)roundTripped.CameraPosition.Y);
        Assert.Equal(33.75f, (float)roundTripped.CameraPosition.Z);
        Assert.Equal(0.75f, (float)roundTripped.ApertureX);
        Assert.Equal(0.5625f, (float)roundTripped.ApertureY);
        Assert.Equal(1.5f, (float)roundTripped.Focal);
        Assert.True(original.NearlySimilar(roundTripped));
        Assert.Contains("[12]", roundTripped.ToString());

        roundTripped.CameraPosition = new WireVector(99f, 0f, 0f);
        Assert.False(original.NearlySimilar(roundTripped));
    }

    [Fact]
    public void TextAsset_ReferenceScanning_PreservesRawAndRw3Lookup()
    {
        var textHost = LogicAssetHostTestFixtures.CreateTextHost(
            "DIALOGUE_TEXT",
            "Hello {i:SUB_TEXT} {tex:HUD_ICON} {sound:SFX_PING} {timer:T_01};speaker=SPONGEBOB}");

        uint subTextId = BKDRHash.Calculate("SUB_TEXT");
        uint hudIconRawId = BKDRHash.Calculate("HUD_ICON");
        uint hudIconRw3Id = BKDRHash.Calculate("HUD_ICON.RW3");
        uint soundId = BKDRHash.Calculate("SFX_PING");
        uint timerId = BKDRHash.Calculate("T_01");
        uint speakerId = BKDRHash.Calculate("SPONGEBOB");
        uint unrelatedId = BKDRHash.Calculate("NOT_REFERENCED");

        Assert.True(textHost.HasReference(subTextId));
        Assert.True(textHost.HasReference(hudIconRawId));
        Assert.True(textHost.HasReference(hudIconRw3Id));
        Assert.True(textHost.HasReference(soundId));
        Assert.True(textHost.HasReference(timerId));
        Assert.True(textHost.HasReference(speakerId));
        Assert.False(textHost.HasReference(unrelatedId));

        List<uint> hierarchy = textHost.GetHierarchy();
        Assert.Contains(subTextId, hierarchy);
        Assert.Contains(hudIconRawId, hierarchy);
        Assert.Contains(hudIconRw3Id, hierarchy);
        Assert.Contains(soundId, hierarchy);
        Assert.Contains(timerId, hierarchy);
        Assert.Contains(speakerId, hierarchy);
    }
}
