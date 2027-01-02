namespace IndustrialPark.Assets;

public static class Ps2AdpcmHelper
{
    public const int StructSize = 0x30;

    public static void ClearLoopingFlags(ref byte[] soundData, bool isStream = true)
    {
        int lastBlock = (soundData.Length / 16) - 1;

        for (int block = 0; block <= lastBlock; block++)
        {
            soundData[block * 0x10 + 1] = 0;

            if (!isStream && block == lastBlock - 1) soundData[block * 0x10 + 1] = 1;
            if (!isStream && block == lastBlock) soundData[block * 0x10 + 1] = 7;
        }
    }

    public static void SetLoopingRange(ref byte[] soundData, int startBlock = 0, int endBlock = -1)
    {
        ClearLoopingFlags(ref soundData);

        int numBlocks = soundData.Length / 16;
        int maxLogicalBlock = numBlocks - 2; // subtract 1 for null block, another for 0-based logic

        if (endBlock == -1 || endBlock > maxLogicalBlock)
            endBlock = maxLogicalBlock;

        for (int logicalBlock = startBlock; logicalBlock <= endBlock; logicalBlock++)
        {
            int physicalBlock = logicalBlock + 1;

            bool isFirstBlock = logicalBlock == startBlock;
            bool isLastBlock = logicalBlock == endBlock;

            // Bit 0 = Loop stop
            // Bit 1 = Loop repeat
            // Bit 2 = Loop start
            int flag = isFirstBlock ? 6 : isLastBlock ? 3 : 2;
            soundData[physicalBlock * 0x10 + 1] = (byte)flag;
        }
    }

    public static bool GetLoopingRange(byte[] soundData, out int startblock, out int endBlock)
    {
        startblock = -1;
        endBlock = -1;

        int numBlocks = soundData.Length / 16;

        for (int physicalBlock = 1; physicalBlock < numBlocks; physicalBlock++)
        {
            byte flag = soundData[physicalBlock * 0x10 + 1];

            if ((flag & 4) != 0) // Loop start
                startblock = physicalBlock - 1;

            if ((flag & 1) != 0) // Loop end
                endBlock = physicalBlock - 1;
        }

        return startblock != endBlock;
    }
}
