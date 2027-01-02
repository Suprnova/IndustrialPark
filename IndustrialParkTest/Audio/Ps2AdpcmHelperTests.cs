using IndustrialPark.Assets;
using Xunit;

namespace IndustrialParkTest.Audio;

public class Ps2AdpcmHelperTests
{
    [Fact]
    public void StructSize_MatchesPs2VagHeaderSize()
    {
        Assert.Equal(0x30, Ps2AdpcmHelper.StructSize);
    }

    [Fact]
    public void ClearLoopingFlags_StreamMode_ClearsAllBlockFlagsToZero()
    {
        byte[] data = new byte[16 * 5];
        for (int block = 0; block < 5; block++)
            data[block * 16 + 1] = 0x07;

        Ps2AdpcmHelper.ClearLoopingFlags(ref data, isStream: true);

        for (int block = 0; block < 5; block++)
            Assert.Equal((byte)0, data[block * 16 + 1]);
    }

    [Fact]
    public void ClearLoopingFlags_NonStreamMode_MarksLastTwoBlocksForSoundEffectTermination()
    {
        byte[] data = new byte[16 * 5];
        for (int block = 0; block < 5; block++)
            data[block * 16 + 1] = 0x06;

        Ps2AdpcmHelper.ClearLoopingFlags(ref data, isStream: false);

        Assert.Equal((byte)0, data[0 * 16 + 1]);
        Assert.Equal((byte)0, data[1 * 16 + 1]);
        Assert.Equal((byte)0, data[2 * 16 + 1]);
        Assert.Equal((byte)1, data[3 * 16 + 1]);
        Assert.Equal((byte)7, data[4 * 16 + 1]);
    }

    [Fact]
    public void SetLoopingRange_DefaultFullRange_SetsStartRepeatAndEndFlagsAndRoundTrips()
    {
        // 6 physical blocks: block 0 = null block, logical blocks 0..4 => physical blocks 1..5
        byte[] data = new byte[16 * 6];

        Ps2AdpcmHelper.SetLoopingRange(ref data);

        Assert.Equal((byte)0, data[0 * 16 + 1]); // null block
        Assert.Equal((byte)6, data[1 * 16 + 1]); // logical 0: start + repeat
        Assert.Equal((byte)2, data[2 * 16 + 1]); // logical 1: repeat
        Assert.Equal((byte)2, data[3 * 16 + 1]); // logical 2: repeat
        Assert.Equal((byte)2, data[4 * 16 + 1]); // logical 3: repeat
        Assert.Equal((byte)3, data[5 * 16 + 1]); // logical 4: stop + repeat

        Assert.True(Ps2AdpcmHelper.GetLoopingRange(data, out int startBlock, out int endBlock));
        Assert.Equal(0, startBlock);
        Assert.Equal(4, endBlock);
    }

    [Fact]
    public void SetLoopingRange_ExplicitSubRangeAndOverflowEndBlock_ClampsAndRoundTrips()
    {
        byte[] data = new byte[16 * 6];

        Ps2AdpcmHelper.SetLoopingRange(ref data, startBlock: 1, endBlock: 3);

        Assert.Equal((byte)0, data[0 * 16 + 1]);
        Assert.Equal((byte)0, data[1 * 16 + 1]);
        Assert.Equal((byte)6, data[2 * 16 + 1]); // logical 1
        Assert.Equal((byte)2, data[3 * 16 + 1]); // logical 2
        Assert.Equal((byte)3, data[4 * 16 + 1]); // logical 3
        Assert.Equal((byte)0, data[5 * 16 + 1]);

        Assert.True(Ps2AdpcmHelper.GetLoopingRange(data, out int startBlock, out int endBlock));
        Assert.Equal(1, startBlock);
        Assert.Equal(3, endBlock);

        // End block past maxLogicalBlock (4) is clamped to 4.
        Ps2AdpcmHelper.SetLoopingRange(ref data, startBlock: 2, endBlock: 99);
        Assert.True(Ps2AdpcmHelper.GetLoopingRange(data, out startBlock, out endBlock));
        Assert.Equal(2, startBlock);
        Assert.Equal(4, endBlock);
    }

    [Fact]
    public void GetLoopingRange_ReturnsFalseWhenClearedOrEmpty()
    {
        byte[] cleared = new byte[16 * 4];
        Ps2AdpcmHelper.ClearLoopingFlags(ref cleared, isStream: true);

        Assert.False(Ps2AdpcmHelper.GetLoopingRange(cleared, out int startBlock, out int endBlock));
        Assert.Equal(-1, startBlock);
        Assert.Equal(-1, endBlock);

        Assert.False(Ps2AdpcmHelper.GetLoopingRange([], out startBlock, out endBlock));
        Assert.Equal(-1, startBlock);
        Assert.Equal(-1, endBlock);
    }
}
