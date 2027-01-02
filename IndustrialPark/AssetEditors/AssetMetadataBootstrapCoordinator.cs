using System;
using System.Threading;

namespace IndustrialPark.AssetEditors;

internal sealed class AssetMetadataBootstrapCoordinator
{
    private readonly object syncRoot = new();
    private int initialized;

    public bool IsInitialized => Volatile.Read(ref initialized) != 0;

    public void EnsureInitialized(Action initialize)
    {
        ArgumentNullException.ThrowIfNull(initialize);

        if (Volatile.Read(ref initialized) != 0)
            return;

        lock (syncRoot)
        {
            if (Volatile.Read(ref initialized) != 0)
                return;

            initialize();
            Volatile.Write(ref initialized, 1);
        }
    }
}
