using System;
using System.Collections.Generic;
using System.Numerics;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Fixed-capacity indexed removal pool backed by a Binary Indexed Tree (Fenwick tree).
    /// Supports O(N) bottom-up construction and O(log N) indexed removal via binary lifting
    /// while preserving exact relative ordering semantics identical to <see cref="List{T}.RemoveAt"/>.
    /// Strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    internal sealed class IndexedRemovalPool<T>
    {
        private readonly T[] items;
        private readonly int[] tree;
        private readonly int highestBit;
        private int remainingCount;

        public IndexedRemovalPool(T[] items)
        {
            ArgumentNullException.ThrowIfNull(items);

            this.items = items;
            int count = items.Length;
            remainingCount = count;

            if (count == 0)
            {
                tree = [];
                highestBit = 0;
                return;
            }

            tree = new int[count + 1];
            for (int i = 1; i <= count; i++)
            {
                tree[i] += 1;
                int parent = i + (i & -i);
                if (parent <= count)
                    tree[parent] += tree[i];
            }

            highestBit = 1 << (31 - BitOperations.LeadingZeroCount((uint)count));
        }

        public IndexedRemovalPool(IReadOnlyList<T> items)
            : this(CopyItems(items))
        {
        }

        public int RemainingCount => remainingCount;

        public T TakeAt(int activeIndex)
        {
            if ((uint)activeIndex >= (uint)remainingCount)
                throw new ArgumentOutOfRangeException(nameof(activeIndex));

            int pos = 0;
            int remaining = activeIndex;
            int treeLength = tree.Length;

            for (int bit = highestBit; bit != 0; bit >>= 1)
            {
                int next = pos + bit;
                if (next < treeLength && tree[next] <= remaining)
                {
                    pos = next;
                    remaining -= tree[next];
                }
            }

            int oneBasedIndex = pos + 1;
            for (int i = oneBasedIndex; i < treeLength; i += i & -i)
                tree[i]--;

            remainingCount--;

            int slot = oneBasedIndex - 1;
            T item = items[slot];
            items[slot] = default;
            return item;
        }

        private static T[] CopyItems(IReadOnlyList<T> source)
        {
            ArgumentNullException.ThrowIfNull(source);

            int count = source.Count;
            if (count == 0)
                return [];

            var copy = new T[count];
            for (int i = 0; i < count; i++)
                copy[i] = source[i];
            return copy;
        }
    }
}
