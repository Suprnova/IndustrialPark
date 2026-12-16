using System;

namespace IndustrialPark.ArchiveEditors;

public sealed class TransactionScope : IDisposable
{
    private readonly Action endTransaction;
    private bool disposed;

    public TransactionScope(Action beginTransaction, Action endTransaction)
    {
        ArgumentNullException.ThrowIfNull(beginTransaction);
        ArgumentNullException.ThrowIfNull(endTransaction);

        this.endTransaction = endTransaction;
        beginTransaction();
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        endTransaction();
    }
}
