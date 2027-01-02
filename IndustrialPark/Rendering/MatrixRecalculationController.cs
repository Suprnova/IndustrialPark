using System;
using System.Threading;

namespace IndustrialPark.Rendering;

internal sealed class MatrixRecalculationController
{
    private int _pauseCount;
    private bool _manualPause;

    public bool IsPaused
    {
        get => _manualPause || Volatile.Read(ref _pauseCount) > 0;
        set => _manualPause = value;
    }

    public IDisposable BeginPause()
    {
        Interlocked.Increment(ref _pauseCount);
        return new PauseScope(this);
    }

    private void EndPause()
    {
        int remaining = Interlocked.Decrement(ref _pauseCount);
        if (remaining < 0)
            Interlocked.CompareExchange(ref _pauseCount, 0, remaining);
    }

    private sealed class PauseScope(MatrixRecalculationController owner) : IDisposable
    {
        private MatrixRecalculationController _owner = owner;

        public void Dispose()
        {
            Interlocked.Exchange(ref _owner, null)?.EndPause();
        }
    }
}
