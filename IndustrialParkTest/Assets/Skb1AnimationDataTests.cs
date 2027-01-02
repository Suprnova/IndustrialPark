#nullable enable
using System;
using System.IO;
using EvilHop;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.AssetEditors;
using IndustrialPark.Assets;
using IndustrialPark.Other;
using Xunit;
using Endianness = IndustrialPark.Other.Endianness;

namespace IndustrialParkTest.Assets;

public class Skb1AnimationDataTests
{
    private static Skb1AnimationData CreateSampleSkb1WithOddOffsetCount()
    {
        // Header (28 bytes) + 2 KeyFrames (32 bytes) + 2 Times (8 bytes) + 1 Offset (2 bytes) = 70 bytes (70 % 4 == 2).
        // This guarantees Pad = true appends exactly two 0xCD bytes (72 bytes) while Pad = false stays 70 bytes.
        var anim = new Skb1AnimationData
        {
            BoneCount = 1,
            ScaleX = 0.25f,
            ScaleY = 0.5f,
            ScaleZ = 0.75f,
            KeyFrames =
            [
                new AssetANIM_KeyFrame
                {
                    TimeIndex = 0,
                    RotationX = 10,
                    RotationY = -20,
                    RotationZ = 30,
                    RotationW = 16384,
                    PositionX = -100,
                    PositionY = 200,
                    PositionZ = -300
                },
                new AssetANIM_KeyFrame
                {
                    TimeIndex = 1,
                    RotationX = -40,
                    RotationY = 50,
                    RotationZ = -60,
                    RotationW = 16000,
                    PositionX = 400,
                    PositionY = -500,
                    PositionZ = 600
                }
            ],
            Times = [0.0f, 1.5f],
            Offsets = [[0]]
        };
        anim.Flags.FlagValueInt = 0x12345678u;
        return anim;
    }

    private static void AssertSkb1Equal(Skb1AnimationData expected, Skb1AnimationData actual)
    {
        Assert.Equal(expected.Flags.FlagValueInt, actual.Flags.FlagValueInt);
        Assert.Equal(expected.BoneCount, actual.BoneCount);
        Assert.Equal((float)expected.ScaleX, (float)actual.ScaleX);
        Assert.Equal((float)expected.ScaleY, (float)actual.ScaleY);
        Assert.Equal((float)expected.ScaleZ, (float)actual.ScaleZ);

        Assert.Equal(expected.KeyFrames.Length, actual.KeyFrames.Length);
        for (int i = 0; i < expected.KeyFrames.Length; i++)
        {
            Assert.Equal(expected.KeyFrames[i].TimeIndex, actual.KeyFrames[i].TimeIndex);
            Assert.Equal(expected.KeyFrames[i].RotationX, actual.KeyFrames[i].RotationX);
            Assert.Equal(expected.KeyFrames[i].RotationY, actual.KeyFrames[i].RotationY);
            Assert.Equal(expected.KeyFrames[i].RotationZ, actual.KeyFrames[i].RotationZ);
            Assert.Equal(expected.KeyFrames[i].RotationW, actual.KeyFrames[i].RotationW);
            Assert.Equal(expected.KeyFrames[i].PositionX, actual.KeyFrames[i].PositionX);
            Assert.Equal(expected.KeyFrames[i].PositionY, actual.KeyFrames[i].PositionY);
            Assert.Equal(expected.KeyFrames[i].PositionZ, actual.KeyFrames[i].PositionZ);
        }

        Assert.Equal(expected.Times.Length, actual.Times.Length);
        for (int i = 0; i < expected.Times.Length; i++)
            Assert.Equal((float)expected.Times[i], (float)actual.Times[i]);

        Assert.Equal(expected.Offsets.Length, actual.Offsets.Length);
        for (int i = 0; i < expected.Offsets.Length; i++)
            Assert.Equal(expected.Offsets[i], actual.Offsets[i]);
    }

    [Theory]
    [InlineData(Endianness.Little)]
    [InlineData(Endianness.Big)]
    public void Skb1AnimationData_RoundTrip_PadTrue_Appends4ByteCdPadding(Endianness endianness)
    {
        Skb1AnimationData original = CreateSampleSkb1WithOddOffsetCount();
        Assert.True(original.Pad);
        Assert.False(original.HasReference(0x12345678u));

        byte[] paddedBytes = original.Serialize(endianness);
        Assert.Equal(72, paddedBytes.Length);
        Assert.Equal(0, paddedBytes.Length % 4);
        Assert.Equal(0xCD, paddedBytes[^2]);
        Assert.Equal(0xCD, paddedBytes[^1]);

        using var reader = EndianIO.CreateReader(paddedBytes, endianness);
        var roundTripped = new Skb1AnimationData(reader);
        AssertSkb1Equal(original, roundTripped);

        byte[] reserialized = roundTripped.Serialize(endianness);
        Assert.Equal(paddedBytes, reserialized);
    }

    [Theory]
    [InlineData(Endianness.Little)]
    [InlineData(Endianness.Big)]
    public void Skb1AnimationData_RoundTrip_PadFalse_OmitsTrailingPadding(Endianness endianness)
    {
        Skb1AnimationData original = CreateSampleSkb1WithOddOffsetCount();
        original.Pad = false;

        byte[] unpaddedBytes = original.Serialize(endianness);
        Assert.Equal(70, unpaddedBytes.Length);
        Assert.NotEqual(0, unpaddedBytes.Length % 4);

        using var reader = EndianIO.CreateReader(unpaddedBytes, endianness);
        var roundTripped = new Skb1AnimationData(reader);
        AssertSkb1Equal(original, roundTripped);

        roundTripped.Pad = false;
        byte[] reserialized = roundTripped.Serialize(endianness);
        Assert.Equal(unpaddedBytes, reserialized);
    }

    [Theory]
    [InlineData(Endianness.Little)]
    [InlineData(Endianness.Big)]
    public void CutsceneDataAnimation_ChunkRoundTrip_SerializeUnpadded_And_GetData4BytePadded(Endianness endianness)
    {
        Skb1AnimationData sampleAnim = CreateSampleSkb1WithOddOffsetCount();
        sampleAnim.Pad = false;
        byte[] unpaddedAnimBytes = sampleAnim.Serialize(endianness);
        sampleAnim.Pad = true;
        byte[] paddedAnimBytes = sampleAnim.Serialize(endianness);

        byte[] trailingUnknownBytes = [0xAA, 0xBB];
        byte[] chunkBytes;
        using (var writer = EndianIO.CreateWriter(endianness))
        {
            writer.Write(7u);      // RootIndex
            writer.Write(1.25f);   // TranslateX
            writer.Write(-2.5f);   // TranslateY
            writer.Write(3.75f);   // TranslateZ
            writer.Write(unpaddedAnimBytes);
            writer.Write(trailingUnknownBytes);
            chunkBytes = writer.ToArray();
        }

        CutsceneDataAnimation chunk;
        using (var reader = EndianIO.CreateReader(chunkBytes, endianness))
            chunk = new CutsceneDataAnimation(reader, chunkBytes.Length);

        Assert.Equal(7u, chunk.RootIndex);
        Assert.Equal(1.25f, (float)chunk.TranslateX);
        Assert.Equal(-2.5f, (float)chunk.TranslateY);
        Assert.Equal(3.75f, (float)chunk.TranslateZ);
        Assert.Equal(trailingUnknownBytes, chunk.UnknownBytes);
        AssertSkb1Equal(sampleAnim, chunk.Animation);

        // Serialize must emit unpadded SKB1 bytes so chunk bytes round-trip identically.
        byte[] serializedChunk = chunk.Serialize(endianness);
        Assert.Equal(chunkBytes, serializedChunk);

        // GetData (via IByteArrayTransferTarget.ExportByteArray) must preserve 4-byte 0xCD padding even after Serialize.
        var transfer = (IByteArrayTransferTarget)chunk;
        byte[] exportedAnim = transfer.ExportByteArray();
        Assert.Equal(paddedAnimBytes, exportedAnim);
        Assert.Equal(0, exportedAnim.Length % 4);
        Assert.Equal(0xCD, exportedAnim[^2]);
        Assert.Equal(0xCD, exportedAnim[^1]);

        // SetData (via IByteArrayTransferTarget.ImportByteArray) must re-import cleanly.
        transfer.ImportByteArray(exportedAnim);
        AssertSkb1Equal(sampleAnim, chunk.Animation);
        Assert.Equal(chunkBytes, chunk.Serialize(endianness));
    }

    [Theory]
    [InlineData(Endianness.Little)]
    [InlineData(Endianness.Big)]
    public void CutsceneDataCameraScooby_ChunkRoundTrip_SerializeUnpadded_And_GetData4BytePadded(Endianness endianness)
    {
        Skb1AnimationData sampleAnim = CreateSampleSkb1WithOddOffsetCount();
        sampleAnim.Pad = false;
        byte[] unpaddedAnimBytes = sampleAnim.Serialize(endianness);
        sampleAnim.Pad = true;
        byte[] paddedAnimBytes = sampleAnim.Serialize(endianness);

        byte[] trailingUnknownBytes = [0xCD, 0xCD];
        byte[] chunkBytes;
        using (var writer = EndianIO.CreateWriter(endianness))
        {
            writer.Write(0u);      // Unknown
            writer.Write(10.5f);   // PositionX
            writer.Write(20.5f);   // PositionY
            writer.Write(-30.5f);  // PositionZ
            writer.Write(2u);      // numFrames
            writer.Write(0.0f);
            writer.Write(45.0f);
            writer.Write(1.5f);
            writer.Write(60.0f);
            writer.Write(unpaddedAnimBytes);
            writer.Write(trailingUnknownBytes);
            chunkBytes = writer.ToArray();
        }

        CutsceneDataCameraScooby chunk;
        using (var reader = EndianIO.CreateReader(chunkBytes, endianness))
            chunk = new CutsceneDataCameraScooby(reader, chunkBytes.Length);

        Assert.Equal(0u, chunk.Unknown);
        Assert.Equal(10.5f, (float)chunk.PositionX);
        Assert.Equal(20.5f, (float)chunk.PositionY);
        Assert.Equal(-30.5f, (float)chunk.PositionZ);
        Assert.Equal([(0.0f, 45.0f), (1.5f, 60.0f)], chunk.Frames);
        Assert.Equal(trailingUnknownBytes, chunk.UnknownBytes);
        AssertSkb1Equal(sampleAnim, chunk.Animation);

        // Serialize must emit unpadded SKB1 bytes without duplicating padding.
        byte[] serializedChunk = chunk.Serialize(endianness);
        Assert.Equal(chunkBytes, serializedChunk);

        // GetData (via IByteArrayTransferTarget.ExportByteArray) must preserve 4-byte 0xCD padding even after Serialize.
        var transfer = (IByteArrayTransferTarget)chunk;
        byte[] exportedAnim = transfer.ExportByteArray();
        Assert.Equal(paddedAnimBytes, exportedAnim);
        Assert.Equal(0, exportedAnim.Length % 4);
        Assert.Equal(0xCD, exportedAnim[^2]);
        Assert.Equal(0xCD, exportedAnim[^1]);

        // SetData (via IByteArrayTransferTarget.ImportByteArray) must re-import cleanly.
        transfer.ImportByteArray(exportedAnim);
        AssertSkb1Equal(sampleAnim, chunk.Animation);
        Assert.Equal(chunkBytes, chunk.Serialize(endianness));
    }

    [Theory]
    [InlineData(GameVersion.N100F)]
    [InlineData(GameVersion.BFBB)]
    [InlineData(GameVersion.Incredibles)]
    [InlineData(GameVersion.TSSM)]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void AssetService_ConvertRecordToAsset_Animation_FallsBackToAssetGeneric(GameVersion game)
    {
        byte[] skb1Bytes = CreateSampleSkb1WithOddOffsetCount().Serialize(Endianness.Little);
        var record = new AssetRecord
        {
            AssetID = 0x74000001u,
            AssetKind = new AssetKind(AssetType.Animation),
            Flags = AssetFlags.SourceFile,
            AssetName = $"ANIM_{game}",
            Data = skb1Bytes,
            Game = game,
            Platform = Platform.Xbox,
            FileSize = skb1Bytes.Length
        };

        Asset asset = AssetService.ConvertRecordToAsset(record, testBuild: false, out var error);

        Assert.Equal(ErrorReason.NotImplemented, error.reason);
        Assert.IsType<AssetGeneric>(asset);
    }
}
