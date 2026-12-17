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
    private readonly HashSet<SharpMesh> _meshes = new();

    public int Count => _meshes.Count;

    public bool IsReadOnly => false;

    public bool Track(SharpMesh mesh)
    {
        if (mesh == null)
            return false;
        return _meshes.Add(mesh);
    }

    public bool Untrack(SharpMesh mesh)
    {
        if (mesh == null)
            return false;
        return _meshes.Remove(mesh);
    }

    public void DisposeAll()
    {
        if (_meshes.Count == 0)
            return;

        foreach (SharpMesh mesh in _meshes)
            mesh?.Dispose();
        _meshes.Clear();
    }

    public void Dispose() => DisposeAll();

    public bool Add(SharpMesh item) => Track(item);

    void ICollection<SharpMesh>.Add(SharpMesh item) => Track(item);

    public void Clear() => _meshes.Clear();

    public bool Contains(SharpMesh item) => item != null && _meshes.Contains(item);

    public void CopyTo(SharpMesh[] array, int arrayIndex) => _meshes.CopyTo(array, arrayIndex);

    public bool Remove(SharpMesh item) => Untrack(item);

    public IEnumerator<SharpMesh> GetEnumerator() => _meshes.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void ExceptWith(IEnumerable<SharpMesh> other) => _meshes.ExceptWith(other);

    public void IntersectWith(IEnumerable<SharpMesh> other) => _meshes.IntersectWith(other);

    public bool IsProperSubsetOf(IEnumerable<SharpMesh> other) => _meshes.IsProperSubsetOf(other);

    public bool IsProperSupersetOf(IEnumerable<SharpMesh> other) => _meshes.IsProperSupersetOf(other);

    public bool IsSubsetOf(IEnumerable<SharpMesh> other) => _meshes.IsSubsetOf(other);

    public bool IsSupersetOf(IEnumerable<SharpMesh> other) => _meshes.IsSupersetOf(other);

    public bool Overlaps(IEnumerable<SharpMesh> other) => _meshes.Overlaps(other);

    public bool SetEquals(IEnumerable<SharpMesh> other) => _meshes.SetEquals(other);

    public void SymmetricExceptWith(IEnumerable<SharpMesh> other) => _meshes.SymmetricExceptWith(other);

    public void UnionWith(IEnumerable<SharpMesh> other) => _meshes.UnionWith(other);
}
