using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark.Rendering;

/// <summary>
/// Instance-scoped registry that tracks active <see cref="SharpMesh"/> instances
/// owned by a renderer lifecycle and disposes them cleanly on teardown or device recovery.
/// </summary>
public sealed class ModelMeshRegistry : ISet<SharpMesh>, IDisposable
{
    private readonly object _syncRoot = new();
    private readonly HashSet<SharpMesh> _meshes = new();
    private SharpMesh[] _cachedSnapshot = Array.Empty<SharpMesh>();
    private long _version;

    public long Version => Volatile.Read(ref _version);

    public int Count
    {
        get
        {
            lock (_syncRoot)
                return _meshes.Count;
        }
    }

    public bool IsReadOnly => false;

    public bool Track(SharpMesh mesh)
    {
        if (mesh == null)
            return false;

        lock (_syncRoot)
        {
            if (!_meshes.Add(mesh))
                return false;

            _cachedSnapshot = null;
            Volatile.Write(ref _version, _version + 1);
            return true;
        }
    }

    public bool Untrack(SharpMesh mesh)
    {
        if (mesh == null)
            return false;

        lock (_syncRoot)
        {
            if (!_meshes.Remove(mesh))
                return false;

            _cachedSnapshot = null;
            Volatile.Write(ref _version, _version + 1);
            return true;
        }
    }

    public void DisposeAll()
    {
        SharpMesh[] snapshot;
        lock (_syncRoot)
        {
            if (_meshes.Count == 0)
                return;

            snapshot = _cachedSnapshot;
            if (snapshot == null)
            {
                snapshot = new SharpMesh[_meshes.Count];
                _meshes.CopyTo(snapshot);
            }
            _meshes.Clear();
            _cachedSnapshot = Array.Empty<SharpMesh>();
            Volatile.Write(ref _version, _version + 1);
        }

        foreach (SharpMesh mesh in snapshot)
            mesh?.Dispose();
    }

    public void Dispose() => DisposeAll();

    public bool Add(SharpMesh item) => Track(item);

    void ICollection<SharpMesh>.Add(SharpMesh item) => Track(item);

    public void Clear()
    {
        lock (_syncRoot)
        {
            if (_meshes.Count == 0)
                return;

            _meshes.Clear();
            _cachedSnapshot = Array.Empty<SharpMesh>();
            Volatile.Write(ref _version, _version + 1);
        }
    }

    public bool Contains(SharpMesh item)
    {
        if (item == null)
            return false;

        lock (_syncRoot)
            return _meshes.Contains(item);
    }

    public void CopyTo(SharpMesh[] array, int arrayIndex)
    {
        lock (_syncRoot)
            _meshes.CopyTo(array, arrayIndex);
    }

    public bool Remove(SharpMesh item) => Untrack(item);

    public SharpMesh[] GetSnapshot() => CreateSnapshot();

    internal SharpMesh[] GetSnapshot(out long version)
    {
        lock (_syncRoot)
        {
            version = _version;
            if (_cachedSnapshot != null)
                return _cachedSnapshot;

            if (_meshes.Count == 0)
            {
                _cachedSnapshot = Array.Empty<SharpMesh>();
                return _cachedSnapshot;
            }

            var snapshot = new SharpMesh[_meshes.Count];
            _meshes.CopyTo(snapshot);
            _cachedSnapshot = snapshot;
            return snapshot;
        }
    }

    public IEnumerator<SharpMesh> GetEnumerator() =>
        ((IEnumerable<SharpMesh>)CreateSnapshot()).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void ExceptWith(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
        {
            int countBefore = _meshes.Count;
            try
            {
                _meshes.ExceptWith(ReferenceEquals(resolved, this) ? _meshes : resolved);
            }
            finally
            {
                if (_meshes.Count != countBefore)
                {
                    _cachedSnapshot = null;
                    Volatile.Write(ref _version, _version + 1);
                }
            }
        }
    }

    public void IntersectWith(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
        {
            int countBefore = _meshes.Count;
            try
            {
                _meshes.IntersectWith(ReferenceEquals(resolved, this) ? _meshes : resolved);
            }
            finally
            {
                if (_meshes.Count != countBefore)
                {
                    _cachedSnapshot = null;
                    Volatile.Write(ref _version, _version + 1);
                }
            }
        }
    }

    public bool IsProperSubsetOf(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
            return _meshes.IsProperSubsetOf(ReferenceEquals(resolved, this) ? _meshes : resolved);
    }

    public bool IsProperSupersetOf(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
            return _meshes.IsProperSupersetOf(ReferenceEquals(resolved, this) ? _meshes : resolved);
    }

    public bool IsSubsetOf(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
            return _meshes.IsSubsetOf(ReferenceEquals(resolved, this) ? _meshes : resolved);
    }

    public bool IsSupersetOf(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
            return _meshes.IsSupersetOf(ReferenceEquals(resolved, this) ? _meshes : resolved);
    }

    public bool Overlaps(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
            return _meshes.Overlaps(ReferenceEquals(resolved, this) ? _meshes : resolved);
    }

    public bool SetEquals(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
            return _meshes.SetEquals(ReferenceEquals(resolved, this) ? _meshes : resolved);
    }

    public void SymmetricExceptWith(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
        {
            try
            {
                _meshes.SymmetricExceptWith(ReferenceEquals(resolved, this) ? _meshes : resolved);
            }
            finally
            {
                _cachedSnapshot = null;
                Volatile.Write(ref _version, _version + 1);
            }
        }
    }

    public void UnionWith(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
        {
            int countBefore = _meshes.Count;
            try
            {
                _meshes.UnionWith(ReferenceEquals(resolved, this) ? _meshes : resolved);
            }
            finally
            {
                if (_meshes.Count != countBefore)
                {
                    _cachedSnapshot = null;
                    Volatile.Write(ref _version, _version + 1);
                }
            }
        }
    }

    private SharpMesh[] CreateSnapshot()
    {
        lock (_syncRoot)
        {
            if (_cachedSnapshot != null)
                return _cachedSnapshot;

            if (_meshes.Count == 0)
            {
                _cachedSnapshot = Array.Empty<SharpMesh>();
                return _cachedSnapshot;
            }

            var snapshot = new SharpMesh[_meshes.Count];
            _meshes.CopyTo(snapshot);
            _cachedSnapshot = snapshot;
            return snapshot;
        }
    }

    private IEnumerable<SharpMesh> SnapshotIfDistinctRegistry(IEnumerable<SharpMesh> other) =>
        other is ModelMeshRegistry otherRegistry && !ReferenceEquals(otherRegistry, this)
            ? otherRegistry.CreateSnapshot()
            : other;
}
