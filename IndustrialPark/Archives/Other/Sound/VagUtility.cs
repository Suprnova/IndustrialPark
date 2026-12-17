using System;

namespace IndustrialPark.Archives;

public static class VagUtility
{
    public static void VagHeaderToLittleEndian(ref byte[] data)
    {
        if (BitConverter.ToInt32(data, 4) > 32)
        {
            Array.Reverse(data, 4, 4);
            Array.Reverse(data, 12, 4);
            Array.Reverse(data, 16, 4);
        }
    }
}
