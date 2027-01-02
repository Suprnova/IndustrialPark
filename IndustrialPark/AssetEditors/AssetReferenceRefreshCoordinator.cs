using System;
using System.Threading;

namespace IndustrialPark.AssetEditors;

public interface IAssetReferenceNotifier
{
    event Action AssetReferencesChanged;
}

internal sealed class AssetReferenceRefreshCoordinator : IDisposable
{
    private readonly Func<bool> canSchedule;
    private readonly Func<bool> canRefresh;
    private readonly Action invalidateReferences;
    private readonly Func<Action, bool> postToUiThread;
    private readonly Action refresh;
    private IAssetReferenceNotifier subscribedNotifier;
    private int refreshPending;

    public AssetReferenceRefreshCoordinator(
        Func<bool> canSchedule,
        Func<bool> canRefresh,
        Action invalidateReferences,
        Func<Action, bool> postToUiThread,
        Action refresh)
    {
        this.canSchedule = canSchedule ?? throw new ArgumentNullException(nameof(canSchedule));
        this.canRefresh = canRefresh ?? throw new ArgumentNullException(nameof(canRefresh));
        this.invalidateReferences = invalidateReferences ?? throw new ArgumentNullException(nameof(invalidateReferences));
        this.postToUiThread = postToUiThread ?? throw new ArgumentNullException(nameof(postToUiThread));
        this.refresh = refresh ?? throw new ArgumentNullException(nameof(refresh));
    }

    public bool IsRefreshPending => Volatile.Read(ref refreshPending) != 0;

    public IAssetReferenceNotifier SubscribedNotifier => subscribedNotifier;

    public void Subscribe(IAssetReferenceNotifier notifier)
    {
        if (ReferenceEquals(subscribedNotifier, notifier))
            return;

        Unsubscribe();
        if (notifier == null)
            return;

        notifier.AssetReferencesChanged += OnAssetReferencesChanged;
        subscribedNotifier = notifier;
    }

    public void Unsubscribe()
    {
        if (subscribedNotifier != null)
        {
            subscribedNotifier.AssetReferencesChanged -= OnAssetReferencesChanged;
            subscribedNotifier = null;
        }

        Interlocked.Exchange(ref refreshPending, 0);
    }

    public bool OnAssetReferencesChangedCore()
    {
        if (!canSchedule())
            return false;

        if (Interlocked.CompareExchange(ref refreshPending, 1, 0) != 0)
            return false;

        bool posted = false;
        try
        {
            posted = postToUiThread(() =>
            {
                Interlocked.Exchange(ref refreshPending, 0);
                if (canRefresh())
                {
                    invalidateReferences();
                    refresh();
                }
            });
            return posted;
        }
        finally
        {
            if (!posted)
                Interlocked.Exchange(ref refreshPending, 0);
        }
    }

    private void OnAssetReferencesChanged() => OnAssetReferencesChangedCore();

    public void Dispose() => Unsubscribe();
}
