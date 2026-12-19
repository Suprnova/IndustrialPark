using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.Archives;

public interface IExternalTxdConverter
{
    string TxdGenFolder { get; }
    string TempGcTxdsDir { get; }
    string TempPcTxdsDir { get; }
    string PathToGcTxd { get; }
    string PathToPcTxd { get; }

    void Convert(bool compress = false, bool generateMipmaps = false, string customOutput = null, int waitMilliseconds = 300000);

    void Decode();

    Task ConvertAsync(
        bool compress = false,
        bool generateMipmaps = false,
        string customOutput = null,
        int waitMilliseconds = 300000,
        CancellationToken cancellationToken = default);

    Task DecodeAsync(CancellationToken cancellationToken = default);

    byte[] ConvertTxdBytes(
        byte[] inputTxd,
        bool compress,
        bool generateMipmaps,
        string customOutput,
        bool inputIsPcDir,
        int waitMilliseconds = 300000);

    Task<byte[]> ConvertTxdBytesAsync(
        byte[] inputTxd,
        bool compress,
        bool generateMipmaps,
        string customOutput,
        bool inputIsPcDir,
        int waitMilliseconds = 300000,
        CancellationToken cancellationToken = default);

    void Initialize();

    void Close();

    void CheckProcessState();
}
