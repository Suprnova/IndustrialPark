using IndustrialPark.Other.Async;
using System.Threading;

namespace IndustrialPark.ArchiveEditors.Other;

public interface IProgressBar
{
    public void SetProgressBar(int min, int max, int step);
    public void PerformStep(string label = "");
    public CancellationToken CancellationToken => CancellationToken.None;
    public void ReportProgress(OperationProgress progress) => PerformStep(progress?.Status ?? "");
}