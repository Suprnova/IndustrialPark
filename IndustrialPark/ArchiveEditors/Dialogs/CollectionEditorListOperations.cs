using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace IndustrialPark.ArchiveEditors
{
    internal static class CollectionEditorListOperations
    {
        internal static string NormalizeSearchQuery(string searchText)
        {
            if (string.IsNullOrWhiteSpace(searchText))
                return string.Empty;

            return searchText.Trim();
        }

        public static bool MatchesFilter(object item, string searchText) =>
            MatchesNormalizedFilter(item, NormalizeSearchQuery(searchText), displayTextCache: null);

        public static bool MatchesFilter(object item, string searchText, CollectionEditorDisplayTextCache displayTextCache) =>
            MatchesNormalizedFilter(item, NormalizeSearchQuery(searchText), displayTextCache);

        private static bool MatchesNormalizedFilter(
            object item,
            string normalizedSearch,
            CollectionEditorDisplayTextCache displayTextCache)
        {
            if (normalizedSearch.Length == 0)
                return true;

            if (item == null)
                return false;

            string displayText = displayTextCache != null
                ? displayTextCache.GetDisplayText(item)
                : item.ToString();

            return displayText != null && displayText.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase);
        }

        public static List<object> FilterItems(IReadOnlyList<object> items, string searchText) =>
            FilterItems(items, searchText, displayTextCache: null);

        public static List<object> FilterItems(
            IReadOnlyList<object> items,
            string searchText,
            CollectionEditorDisplayTextCache displayTextCache)
        {
            ArgumentNullException.ThrowIfNull(items);

            int count = items.Count;
            if (count == 0)
                return new List<object>();

            string normalizedSearch = NormalizeSearchQuery(searchText);
            if (normalizedSearch.Length == 0)
            {
                var all = new List<object>(count);
                for (int i = 0; i < count; i++)
                    all.Add(items[i]);
                return all;
            }

            var filtered = new List<object>();
            for (int i = 0; i < count; i++)
            {
                object item = items[i];
                if (MatchesNormalizedFilter(item, normalizedSearch, displayTextCache))
                    filtered.Add(item);
            }
            return filtered;
        }

        public static List<int> AddItemsWithFilter(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<object> itemsToAdd,
            string searchText) =>
            AddItemsWithFilter(allItems, visibleItems, itemsToAdd, searchText, displayTextCache: null);

        public static List<int> AddItemsWithFilter(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<object> itemsToAdd,
            string searchText,
            CollectionEditorDisplayTextCache displayTextCache)
        {
            ArgumentNullException.ThrowIfNull(allItems);
            ArgumentNullException.ThrowIfNull(visibleItems);

            var addedVisibleIndices = new List<int>();
            if (itemsToAdd == null)
                return addedVisibleIndices;

            string normalizedSearch = NormalizeSearchQuery(searchText);
            foreach (var item in itemsToAdd)
            {
                allItems.Add(item);
                if (MatchesNormalizedFilter(item, normalizedSearch, displayTextCache))
                {
                    addedVisibleIndices.Add(visibleItems.Count);
                    visibleItems.Add(item);
                }
            }

            return addedVisibleIndices;
        }

        public static bool TrySwapItems(
            IList<object> allItems,
            IList<object> visibleItems,
            int index1,
            int index2)
        {
            ArgumentNullException.ThrowIfNull(allItems);
            ArgumentNullException.ThrowIfNull(visibleItems);

            int visibleCount = visibleItems.Count;
            if ((uint)index1 >= (uint)visibleCount || (uint)index2 >= (uint)visibleCount || index1 == index2)
                return false;

            if (ReferenceEquals(allItems, visibleItems))
            {
                (visibleItems[index2], visibleItems[index1]) = (visibleItems[index1], visibleItems[index2]);
                return true;
            }

            int all1 = IndexInAllItems(allItems, visibleItems[index1]);
            int all2 = IndexInAllItems(allItems, visibleItems[index2]);
            if (all1 < 0 || all2 < 0)
                return false;

            (allItems[all2], allItems[all1]) = (allItems[all1], allItems[all2]);
            (visibleItems[index2], visibleItems[index1]) = (visibleItems[index1], visibleItems[index2]);
            return true;
        }

        public static CollectionEditorCoordinator.RemoveResult RemoveItems(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<int> selectedVisibleIndices)
        {
            ArgumentNullException.ThrowIfNull(allItems);
            ArgumentNullException.ThrowIfNull(visibleItems);

            int visibleCount = visibleItems.Count;
            if (selectedVisibleIndices == null || visibleCount == 0)
                return new CollectionEditorCoordinator.RemoveResult(false, -1);

            bool[] visibleRemoveMask = new bool[visibleCount];
            int selectedCount = 0;
            int firstSelected = int.MaxValue;

            if (selectedVisibleIndices is IList<int> selectedList)
            {
                for (int i = 0; i < selectedList.Count; i++)
                {
                    int index = selectedList[i];
                    if ((uint)index < (uint)visibleCount && !visibleRemoveMask[index])
                    {
                        visibleRemoveMask[index] = true;
                        selectedCount++;
                        if (index < firstSelected)
                            firstSelected = index;
                    }
                }
            }
            else
            {
                foreach (int index in selectedVisibleIndices)
                {
                    if ((uint)index < (uint)visibleCount && !visibleRemoveMask[index])
                    {
                        visibleRemoveMask[index] = true;
                        selectedCount++;
                        if (index < firstSelected)
                            firstSelected = index;
                    }
                }
            }

            if (selectedCount == 0)
                return new CollectionEditorCoordinator.RemoveResult(false, -1);

            if (ReferenceEquals(allItems, visibleItems))
            {
                CompactListInPlace(visibleItems, visibleRemoveMask);
            }
            else if (AreListsAligned(allItems, visibleItems))
            {
                CompactListInPlace(visibleItems, visibleRemoveMask);
                CompactListInPlace(allItems, visibleRemoveMask);
            }
            else
            {
                int[] visibleToAll = MapVisibleToAllIndices(allItems, visibleItems);
                bool[] allRemoveMask = new bool[allItems.Count];
                bool anyAllRemoved = false;

                for (int i = 0; i < visibleCount; i++)
                {
                    if (visibleRemoveMask[i])
                    {
                        int allIndex = visibleToAll[i];
                        if (allIndex >= 0)
                        {
                            allRemoveMask[allIndex] = true;
                            anyAllRemoved = true;
                        }
                    }
                }

                CompactListInPlace(visibleItems, visibleRemoveMask);
                if (anyAllRemoved)
                    CompactListInPlace(allItems, allRemoveMask);
            }

            int newSelectedIndex = visibleItems.Count > 0
                ? Math.Min(firstSelected, visibleItems.Count - 1)
                : -1;

            return new CollectionEditorCoordinator.RemoveResult(true, newSelectedIndex);
        }

        public static CollectionEditor.ReorderResult ReorderItems(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<int> selectedVisibleIndices,
            bool moveUp)
        {
            ArgumentNullException.ThrowIfNull(allItems);
            ArgumentNullException.ThrowIfNull(visibleItems);

            int visibleCount = visibleItems.Count;
            if (selectedVisibleIndices == null || visibleCount == 0)
                return new CollectionEditor.ReorderResult(false, []);

            bool[] selectedMask = new bool[visibleCount];
            int selectedCount = 0;
            int minSelected = int.MaxValue;
            int maxSelected = -1;

            if (selectedVisibleIndices is IList<int> selectedList)
            {
                for (int i = 0; i < selectedList.Count; i++)
                {
                    int index = selectedList[i];
                    if ((uint)index < (uint)visibleCount && !selectedMask[index])
                    {
                        selectedMask[index] = true;
                        selectedCount++;
                        if (index < minSelected)
                            minSelected = index;
                        if (index > maxSelected)
                            maxSelected = index;
                    }
                }
            }
            else
            {
                foreach (int index in selectedVisibleIndices)
                {
                    if ((uint)index < (uint)visibleCount && !selectedMask[index])
                    {
                        selectedMask[index] = true;
                        selectedCount++;
                        if (index < minSelected)
                            minSelected = index;
                        if (index > maxSelected)
                            maxSelected = index;
                    }
                }
            }

            if (selectedCount == 0)
                return new CollectionEditor.ReorderResult(false, []);

            bool canMove = moveUp
                ? maxSelected >= selectedCount
                : minSelected < visibleCount - selectedCount;
            if (!canMove)
            {
                int[] unchangedSelection = new int[selectedCount];
                int start = moveUp ? 0 : visibleCount - selectedCount;
                for (int i = 0; i < selectedCount; i++)
                    unchangedSelection[i] = start + i;
                return new CollectionEditor.ReorderResult(false, unchangedSelection);
            }

            bool sameList = ReferenceEquals(allItems, visibleItems);
            bool aligned = sameList || AreListsAligned(allItems, visibleItems);
            int[] visibleToAll = aligned ? null : MapVisibleToAllIndices(allItems, visibleItems);

            int[] newSelected = new int[selectedCount];

            if (moveUp)
            {
                int minMovable = 0;
                int writePos = 0;
                for (int i = minSelected; i <= maxSelected; i++)
                {
                    if (!selectedMask[i])
                        continue;

                    if (i > minMovable)
                    {
                        int target = i - 1;
                        (visibleItems[target], visibleItems[i]) = (visibleItems[i], visibleItems[target]);
                        if (!sameList)
                        {
                            if (aligned)
                            {
                                (allItems[target], allItems[i]) = (allItems[i], allItems[target]);
                            }
                            else
                            {
                                int allTarget = visibleToAll[target];
                                int allCurrent = visibleToAll[i];
                                if (allTarget >= 0 && allCurrent >= 0)
                                    (allItems[allTarget], allItems[allCurrent]) = (allItems[allCurrent], allItems[allTarget]);
                            }
                        }

                        newSelected[writePos++] = target;
                        minMovable = target + 1;
                    }
                    else
                    {
                        newSelected[writePos++] = i;
                        minMovable = i + 1;
                    }
                }
            }
            else
            {
                int maxMovable = visibleCount - 1;
                int writePos = selectedCount;
                for (int i = maxSelected; i >= minSelected; i--)
                {
                    if (!selectedMask[i])
                        continue;

                    if (i < maxMovable)
                    {
                        int target = i + 1;
                        (visibleItems[target], visibleItems[i]) = (visibleItems[i], visibleItems[target]);
                        if (!sameList)
                        {
                            if (aligned)
                            {
                                (allItems[target], allItems[i]) = (allItems[i], allItems[target]);
                            }
                            else
                            {
                                int allTarget = visibleToAll[target];
                                int allCurrent = visibleToAll[i];
                                if (allTarget >= 0 && allCurrent >= 0)
                                    (allItems[allTarget], allItems[allCurrent]) = (allItems[allCurrent], allItems[allTarget]);
                            }
                        }

                        newSelected[--writePos] = target;
                        maxMovable = target - 1;
                    }
                    else
                    {
                        newSelected[--writePos] = i;
                        maxMovable = i - 1;
                    }
                }
            }

            return new CollectionEditor.ReorderResult(true, newSelected);
        }

        private static int IndexInAllItems(IList<object> allItems, object item)
        {
            for (int i = 0; i < allItems.Count; i++)
            {
                if (ReferenceEquals(allItems[i], item))
                    return i;
            }
            return -1;
        }

        private static bool AreListsAligned(IList<object> allItems, IList<object> visibleItems)
        {
            if (ReferenceEquals(allItems, visibleItems))
                return true;

            int count = allItems.Count;
            if (count != visibleItems.Count)
                return false;

            for (int i = 0; i < count; i++)
            {
                if (!ReferenceEquals(allItems[i], visibleItems[i]))
                    return false;
            }

            return true;
        }

        private static void CompactListInPlace(IList<object> list, bool[] removeMask)
        {
            int count = list.Count;
            int writeIndex = 0;

            for (int readIndex = 0; readIndex < count; readIndex++)
            {
                if (!removeMask[readIndex])
                {
                    if (writeIndex != readIndex)
                        list[writeIndex] = list[readIndex];
                    writeIndex++;
                }
            }

            int removedCount = count - writeIndex;
            if (removedCount <= 0)
                return;

            if (list is List<object> concreteList)
            {
                concreteList.RemoveRange(writeIndex, removedCount);
            }
            else
            {
                for (int i = count - 1; i >= writeIndex; i--)
                    list.RemoveAt(i);
            }
        }

        private static int[] MapVisibleToAllIndices(IList<object> allItems, IList<object> visibleItems)
        {
            int allCount = allItems.Count;
            int visibleCount = visibleItems.Count;
            int[] visibleToAll = new int[visibleCount];
            if (visibleCount == 0)
                return visibleToAll;

            if (allCount == 0)
            {
                Array.Fill(visibleToAll, -1);
                return visibleToAll;
            }

            var headByItem = new Dictionary<object, int>(allCount, ReferenceEqualityComparer.Instance);
            int[] nextIndex = new int[allCount];
            int nullHead = -1;

            for (int i = allCount - 1; i >= 0; i--)
            {
                object item = allItems[i];
                if (item == null)
                {
                    nextIndex[i] = nullHead;
                    nullHead = i;
                }
                else
                {
                    ref int head = ref CollectionsMarshal.GetValueRefOrAddDefault(headByItem, item, out bool exists);
                    nextIndex[i] = exists ? head : -1;
                    head = i;
                }
            }

            for (int i = 0; i < visibleCount; i++)
            {
                object item = visibleItems[i];
                if (item == null)
                {
                    if (nullHead >= 0)
                    {
                        visibleToAll[i] = nullHead;
                        nullHead = nextIndex[nullHead];
                    }
                    else
                    {
                        visibleToAll[i] = -1;
                    }
                }
                else
                {
                    ref int head = ref CollectionsMarshal.GetValueRefOrNullRef(headByItem, item);
                    if (!Unsafe.IsNullRef(ref head) && head >= 0)
                    {
                        visibleToAll[i] = head;
                        head = nextIndex[head];
                    }
                    else
                    {
                        visibleToAll[i] = -1;
                    }
                }
            }

            return visibleToAll;
        }
    }
}
