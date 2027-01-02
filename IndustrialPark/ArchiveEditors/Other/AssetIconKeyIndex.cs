using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors.Other;

/// <summary>
/// O(1) lookup index mapping <see cref="ImageList"/> icon keys to their first matching image index,
/// preserving exact <see cref="ImageList.ImageCollection.IndexOfKey(string)"/> semantics.
/// </summary>
internal sealed class AssetIconKeyIndex
{
    private static long nextVersion;

    private readonly Dictionary<string, int> keyToIndex;

    public static AssetIconKeyIndex Empty { get; } = new(null, 0, version: 0);

    private AssetIconKeyIndex(Dictionary<string, int> keyToIndex, int imageCount, long version)
    {
        this.keyToIndex = keyToIndex;
        ImageCount = imageCount;
        Version = version;
    }

    /// <summary>Total number of image slots represented by this index (including unnamed or duplicate slots).</summary>
    public int ImageCount { get; }

    /// <summary>Number of distinct non-empty keys stored in the index.</summary>
    public int KeyCount => keyToIndex?.Count ?? 0;

    /// <summary>Globally unique version token for invalidating per-row cached indices.</summary>
    public long Version { get; }

    /// <summary>
    /// Returns the zero-based index of the first image matching <paramref name="key"/>, or <c>-1</c> if not found.
    /// </summary>
    public int IndexOfKey(string key)
    {
        if (string.IsNullOrEmpty(key) || keyToIndex == null || keyToIndex.Count == 0)
            return -1;

        return keyToIndex.TryGetValue(key, out int index) ? index : -1;
    }

    public static AssetIconKeyIndex FromKeys(IEnumerable<string> keys)
    {
        if (keys == null)
            return Empty;

        int capacity = keys is ICollection<string> collection ? collection.Count : 0;
        var map = capacity > 0
            ? new Dictionary<string, int>(capacity, ImageListKeyComparer.Instance)
            : new Dictionary<string, int>(ImageListKeyComparer.Instance);

        int index = 0;
        foreach (string key in keys)
        {
            if (!string.IsNullOrEmpty(key))
                map.TryAdd(key, index);
            index++;
        }

        if (index == 0)
            return Empty;

        return new AssetIconKeyIndex(map, index, Interlocked.Increment(ref nextVersion));
    }

    public static AssetIconKeyIndex FromImageList(ImageList imageList)
    {
        if (imageList == null)
            return Empty;

        int count = imageList.Images.Count;
        if (count == 0)
            return Empty;

        StringCollection keys = imageList.Images.Keys;
        var map = new Dictionary<string, int>(count, ImageListKeyComparer.Instance);
        for (int i = 0; i < keys.Count; i++)
        {
            string key = keys[i];
            if (!string.IsNullOrEmpty(key))
                map.TryAdd(key, i);
        }

        return new AssetIconKeyIndex(map, count, Interlocked.Increment(ref nextVersion));
    }

    internal static AssetIconKeyIndex CreateFromMap(Dictionary<string, int> keyToIndex, int imageCount)
    {
        if (imageCount <= 0)
            return Empty;

        return new AssetIconKeyIndex(keyToIndex, imageCount, Interlocked.Increment(ref nextVersion));
    }

    internal static Dictionary<string, int> CreateBuilderMap(int capacity = 0) =>
        capacity > 0
            ? new Dictionary<string, int>(capacity, ImageListKeyComparer.Instance)
            : new Dictionary<string, int>(ImageListKeyComparer.Instance);

    /// <summary>
    /// Matches WinForms <c>WindowsFormsUtils.SafeCompareStrings(x, y, ignoreCase: true)</c>:
    /// equal length and invariant-culture case-insensitive equality.
    /// </summary>
    internal sealed class ImageListKeyComparer : IEqualityComparer<string>
    {
        public static ImageListKeyComparer Instance { get; } = new();

        public bool Equals(string x, string y)
        {
            if (ReferenceEquals(x, y))
                return true;
            if (x is null || y is null || x.Length != y.Length)
                return false;

            return string.Compare(x, y, ignoreCase: true, CultureInfo.InvariantCulture) == 0;
        }

        public int GetHashCode(string obj)
        {
            if (obj is null)
                return 0;

            return HashCode.Combine(obj.Length, StringComparer.InvariantCultureIgnoreCase.GetHashCode(obj));
        }
    }
}
