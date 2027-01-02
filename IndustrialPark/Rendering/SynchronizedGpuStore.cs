using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

internal sealed class SynchronizedGpuStore<TKey, TValue>
    where TKey : notnull
{
    private readonly object _syncLock;
    private readonly Func<bool> _isDisposed;
    private readonly string _ownerName;
    private readonly Func<TValue, IDisposable> _getDisposable;
    private readonly Action _onMutated;
    private readonly ConcurrentDictionary<TKey, TValue> _entries;

    public SynchronizedGpuStore(
        object syncLock,
        Func<bool> isDisposed,
        string ownerName,
        Func<TValue, IDisposable> getDisposable,
        IEqualityComparer<TKey> comparer = null,
        Action onMutated = null)
    {
        _syncLock = syncLock ?? throw new ArgumentNullException(nameof(syncLock));
        _isDisposed = isDisposed ?? throw new ArgumentNullException(nameof(isDisposed));
        _ownerName = ownerName ?? nameof(SynchronizedGpuStore<TKey, TValue>);
        _getDisposable = getDisposable ?? throw new ArgumentNullException(nameof(getDisposable));
        _onMutated = onMutated;
        _entries = comparer != null
            ? new ConcurrentDictionary<TKey, TValue>(comparer)
            : new ConcurrentDictionary<TKey, TValue>();
    }

    public int Count => _entries.Count;

    public bool TryGetValue(TKey key, out TValue value) =>
        _entries.TryGetValue(key, out value);

    public void Set(TKey key, TValue value, bool updateInPlaceWhenSameResource = false)
    {
        IDisposable incoming = _getDisposable(value);
        IDisposable previous = null;
        bool isDisposed = false;

        lock (_syncLock)
        {
            if (_isDisposed())
            {
                isDisposed = true;
            }
            else
            {
                if (_entries.TryGetValue(key, out TValue existing))
                {
                    IDisposable existingDisposable = _getDisposable(existing);
                    if (ReferenceEquals(existingDisposable, incoming))
                    {
                        if (updateInPlaceWhenSameResource && incoming != null)
                            _entries[key] = value;
                        return;
                    }
                    previous = existingDisposable;
                }

                if (incoming != null)
                    _entries[key] = value;
                else
                    _entries.TryRemove(key, out _);

                _onMutated?.Invoke();
            }
        }

        if (isDisposed)
        {
            incoming?.Dispose();
            throw new ObjectDisposedException(_ownerName);
        }

        previous?.Dispose();
    }

    public void Release(TKey key)
    {
        IDisposable removed;
        lock (_syncLock)
            removed = TryRemoveLocked(key);

        removed?.Dispose();
    }

    public bool ReleaseIfMatches(TKey key, IDisposable expectedResource)
    {
        if (expectedResource == null)
            return false;

        IDisposable removed = null;
        lock (_syncLock)
        {
            if (_entries.TryGetValue(key, out TValue current) &&
                ReferenceEquals(_getDisposable(current), expectedResource))
            {
                removed = TryRemoveLocked(key);
            }
        }

        if (removed == null)
            return false;

        removed.Dispose();
        return true;
    }

    public IDisposable TryRemoveLocked(TKey key)
    {
        if (!_entries.TryRemove(key, out TValue removed))
            return null;

        _onMutated?.Invoke();
        return _getDisposable(removed);
    }

    public void CollectAndClearLocked(List<IDisposable> toDispose)
    {
        foreach (var entry in _entries.Values)
        {
            IDisposable disposable = _getDisposable(entry);
            if (disposable != null)
                toDispose.Add(disposable);
        }

        if (_entries.Count > 0)
            _onMutated?.Invoke();

        _entries.Clear();
    }
}
