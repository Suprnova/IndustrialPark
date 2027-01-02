#nullable enable
using IndustrialPark;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using Xunit;
using IndustrialPark.Other;

namespace IndustrialParkTest.Assets;

public class LinkSerializationTests
{
    public static IEnumerable<object[]> AllLinkFormatsEndiannessesAndGames()
    {
        LinkType[] linkTypes =
        [
            LinkType.Normal,
            LinkType.Timed,
            LinkType.Progress,
            LinkType.TimedRotu
        ];

        Endianness[] endiannesses =
        [
            Endianness.Little,
            Endianness.Big
        ];

        GameVersion[] games =
        [
            GameVersion.N100F,
            GameVersion.BFBB,
            GameVersion.Incredibles,
            GameVersion.TSSM,
            GameVersion.ROTU,
            GameVersion.Ratatouille
        ];

        foreach (var linkType in linkTypes)
            foreach (var endianness in endiannesses)
                foreach (var game in games)
                    yield return [linkType, endianness, game];
    }

    private static int ExpectedByteLength(LinkType type) => type switch
    {
        LinkType.Normal => 32,
        LinkType.Timed => 32,
        LinkType.Progress => 36,
        LinkType.TimedRotu => 36,
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    [Theory]
    [MemberData(nameof(AllLinkFormatsEndiannessesAndGames))]
    public void LinkRoundTripsByteForByteAcrossAllFormatsEndiannessesAndGames(
        LinkType linkType,
        Endianness endianness,
        GameVersion game)
    {
        var original = new Link(game)
        {
            EventReceiveID = 0x0123,
            EventSendID = 0x0456,
            TargetAsset = 0x11223344u,
            Parameter1 = 0x55667788u,
            FloatParameter2 = -12.5f,
            Parameter3 = 0x99AABBCCu,
            FloatParameter4 = 3.25f,
            ArgumentAsset = 0xCAFEBABEu,
            SourceCheckAsset = 0xDEADBEEFu,
            Time = 4.75f,
            Flags = 0x01020304,
            Enabled = false
        };

        byte[] firstBytes;
        using (var writer = EndianIO.CreateWriter(endianness))
        {
            original.Serialize(linkType, writer);
            firstBytes = writer.ToArray();
        }

        Assert.Equal(ExpectedByteLength(linkType), firstBytes.Length);

        Link parsed;
        using (var reader = EndianIO.CreateReader(firstBytes, endianness))
        {
            parsed = new Link(reader, linkType, game);
            Assert.Equal(firstBytes.Length, reader.BaseStream.Position);
        }

        Assert.Equal(original.TargetAsset, parsed.TargetAsset);
        Assert.Equal(original.EventSendID, parsed.EventSendID);
        Assert.Equal(original.Parameter1, parsed.Parameter1);
        Assert.Equal(original.Parameter2, parsed.Parameter2);
        Assert.Equal(original.FloatParameter2, parsed.FloatParameter2);
        Assert.Equal(original.Parameter3, parsed.Parameter3);
        Assert.Equal(original.Parameter4, parsed.Parameter4);
        Assert.Equal(original.FloatParameter4, parsed.FloatParameter4);
        Assert.Equal(original.ArgumentAsset, parsed.ArgumentAsset);

        if (linkType == LinkType.Normal)
        {
            Assert.Equal(original.EventReceiveID, parsed.EventReceiveID);
            Assert.Equal(original.SourceCheckAsset, parsed.SourceCheckAsset);
        }
        else
        {
            Assert.Equal(original.Time, parsed.Time);
            if (linkType == LinkType.Progress)
                Assert.Equal(original.Flags, parsed.Flags);
            if (linkType == LinkType.TimedRotu)
                Assert.Equal(original.Enabled, parsed.Enabled);
        }

        byte[] reserialized;
        using (var writer = EndianIO.CreateWriter(endianness))
        {
            parsed.Serialize(linkType, writer);
            reserialized = writer.ToArray();
        }

        Assert.Equal(firstBytes, reserialized);
    }

    [Theory]
    [InlineData(LinkType.Normal)]
    [InlineData(LinkType.Timed)]
    [InlineData(LinkType.Progress)]
    [InlineData(LinkType.TimedRotu)]
    public void LinkEndiannessProducesDistinctByteOrderForMultiByteFields(LinkType linkType)
    {
        var link = new Link(GameVersion.BFBB)
        {
            EventReceiveID = 0x0102,
            EventSendID = 0x0304,
            TargetAsset = 0x11223344u,
            Parameter1 = 0x55667788u,
            Parameter2 = 0x99AABBCCu,
            Parameter3 = 0xDDEEFF00u,
            Parameter4 = 0x12345678u,
            ArgumentAsset = 0xAABBCCDDu,
            SourceCheckAsset = 0x10203040u,
            Time = 1.5f,
            Flags = 0x0A0B0C0D,
            Enabled = true
        };

        byte[] littleBytes;
        using (var lw = EndianIO.CreateWriter(Endianness.Little))
        {
            link.Serialize(linkType, lw);
            littleBytes = lw.ToArray();
        }

        byte[] bigBytes;
        using (var bw = EndianIO.CreateWriter(Endianness.Big))
        {
            link.Serialize(linkType, bw);
            bigBytes = bw.ToArray();
        }

        Assert.Equal(littleBytes.Length, bigBytes.Length);
        Assert.NotEqual(littleBytes, bigBytes);

        if (linkType == LinkType.Normal)
        {
            // EventReceiveID (0x0102) at offset 0..1
            Assert.Equal((byte)0x02, littleBytes[0]);
            Assert.Equal((byte)0x01, littleBytes[1]);
            Assert.Equal((byte)0x01, bigBytes[0]);
            Assert.Equal((byte)0x02, bigBytes[1]);
        }
        else if (linkType == LinkType.TimedRotu)
        {
            // Enabled byte at offset 32 followed by 3 zero padding bytes
            Assert.Equal((byte)1, littleBytes[32]);
            Assert.Equal((byte)1, bigBytes[32]);
            Assert.Equal(new byte[] { 0, 0, 0 }, littleBytes[33..36]);
            Assert.Equal(new byte[] { 0, 0, 0 }, bigBytes[33..36]);
        }
    }
}
