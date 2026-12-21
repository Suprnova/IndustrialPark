using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Fixed-capacity indexed removal pool that preserves exact relative ordering semantics
    /// identical to <see cref="List{T}.RemoveAt"/>. Uses contiguous in-place compaction
    /// without Fenwick tree allocations for small pools at or below <see cref="FenwickThreshold"/>,
    /// and switches to an O(N) bottom-up Binary Indexed Tree (Fenwick tree) with O(log N)
    /// binary-lifting removals for larger pools.
    /// Strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    internal sealed class IndexedRemovalPool<T>
    {
        internal static int FenwickThreshold => RuntimeHelpers.IsReferenceOrContainsReferences<T>() ? 512 : 2048;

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

            if (count <= FenwickThreshold)
            {
                tree = null;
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

        internal bool UsesFenwickTree => tree is not null;

        internal int FenwickHighestBit => highestBit;

        public T TakeAt(int activeIndex)
        {
            if ((uint)activeIndex >= (uint)remainingCount)
                throw new ArgumentOutOfRangeException(nameof(activeIndex));

            if (tree is null)
            {
                T linearItem = items[activeIndex];
                int lastIndex = --remainingCount;
                int moveCount = lastIndex - activeIndex;
                if (moveCount > 0)
                    items.AsSpan(activeIndex + 1, moveCount).CopyTo(items.AsSpan(activeIndex, moveCount));
                if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                    items[lastIndex] = default;
                return linearItem;
            }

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
            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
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
            if (source is List<T> list)
            {
                list.CopyTo(copy);
                return copy;
            }

            for (int i = 0; i < count; i++)
                copy[i] = source[i];
            return copy;
        }
    }
}
