using System;
using System.Collections;
using System.Collections.Generic;

namespace IndustrialPark;

/// <summary>
/// Instance-scoped registry that tracks active <see cref="SharpMesh"/> instances
/// owned by a renderer lifecycle and disposes them cleanly on teardown or device recovery.
/// </summary>
public sealed class ModelMeshRegistry : ISet<SharpMesh>, IDisposable
{
    private readonly object _syncRoot = new();
    private readonly HashSet<SharpMesh> _meshes = new();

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
            return _meshes.Add(mesh);
    }

    public bool Untrack(SharpMesh mesh)
    {
        if (mesh == null)
            return false;

        lock (_syncRoot)
            return _meshes.Remove(mesh);
    }

    public void DisposeAll()
    {
        SharpMesh[] snapshot;
        lock (_syncRoot)
        {
            if (_meshes.Count == 0)
                return;

            snapshot = new SharpMesh[_meshes.Count];
            _meshes.CopyTo(snapshot);
            _meshes.Clear();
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
            _meshes.Clear();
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

    public IEnumerator<SharpMesh> GetEnumerator() =>
        ((IEnumerable<SharpMesh>)CreateSnapshot()).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void ExceptWith(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
            _meshes.ExceptWith(ReferenceEquals(resolved, this) ? _meshes : resolved);
    }

    public void IntersectWith(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
            _meshes.IntersectWith(ReferenceEquals(resolved, this) ? _meshes : resolved);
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
            _meshes.SymmetricExceptWith(ReferenceEquals(resolved, this) ? _meshes : resolved);
    }

    public void UnionWith(IEnumerable<SharpMesh> other)
    {
        IEnumerable<SharpMesh> resolved = SnapshotIfDistinctRegistry(other);
        lock (_syncRoot)
            _meshes.UnionWith(ReferenceEquals(resolved, this) ? _meshes : resolved);
    }

    private SharpMesh[] CreateSnapshot()
    {
        lock (_syncRoot)
        {
            if (_meshes.Count == 0)
                return Array.Empty<SharpMesh>();

            var snapshot = new SharpMesh[_meshes.Count];
            _meshes.CopyTo(snapshot);
            return snapshot;
        }
    }

    private IEnumerable<SharpMesh> SnapshotIfDistinctRegistry(IEnumerable<SharpMesh> other) =>
        other is ModelMeshRegistry otherRegistry && !ReferenceEquals(otherRegistry, this)
            ? otherRegistry.CreateSnapshot()
            : other;
}
