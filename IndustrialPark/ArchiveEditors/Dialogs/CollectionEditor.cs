using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class CollectionEditor : Form
    {
        public static Array Get(GameVersion game, Type type, Array items, AssetPropertyCollectionOptionsAttribute options)
        {
            using var editor = new CollectionEditor(game, type, items, options);
            editor.ShowDialog();

            if (editor.OK)
                return BuildResultArray(editor.type, editor.allItems);
            return null;
        }

        private readonly GameVersion game;
        private readonly Type type;
        private readonly bool isGenericAssetData;

        // all items, including those hidden by the search filter; listBoxItems only shows the filtered ones
        private readonly List<object> allItems = new List<object>();

        private CollectionEditor(GameVersion game, Type type, Array items, AssetPropertyCollectionOptionsAttribute options)
        {
            InitializeComponent();

            this.game = game;
            this.type = type;
            isGenericAssetData = typeof(GenericAssetDataContainer).IsAssignableFrom(type);

            if (options != null)
            {
                if (!options.AllowAdd)
                    buttonAdd.Visible = false;
                if (!options.AllowRemove)
                    buttonRemove.Visible = false;
                if (!options.AllowReorder)
                {
                    buttonArrowUp.Visible = false;
                    buttonArrowDown.Visible = false;
                }
                if (!options.AllowCopy)
                {
                    buttonCopy.Visible = false;
                    buttonPaste.Visible = false;
                }
                if (options.AllowSearch)
                {
                    textBoxSearch.Visible = true;
                    int listBottom = listBoxItems.Bottom;
                    listBoxItems.Top = textBoxSearch.Bottom + 6;
                    listBoxItems.Height = listBottom - listBoxItems.Top;
                }
            }

            CreateNewInstance = type.Name switch
            {
                "ParticleCommand" => () =>
                {
                    (var type, bool ok) = ChooseGeneric<ParticleCommandType>.Get();
                    return ok ? AssetPARS.CreateEntry(type, game) : null;
                }
                ,
                "Shrapnel" => () => {
                    (var type, bool ok) = ChooseGeneric<IShrapnelType>.Get(AssetSHRP.GetValidShrpTypes(game));
                    return ok ? AssetSHRP.CreateEntry(type, game) : null;
                },
                "UIMCommand" => () => {
                    (var type, bool ok) = ChooseGeneric<UIMCommandType>.Get();
                    return ok ? AssetUIM.CreateEntry(type) : null;
                },
                _ => CreateNewInstanceDefault,
            };

            Text = GetFormTitle();

            listBoxItems.BeginUpdate();
            try
            {
                listBoxItems.Items.Clear();
                if (items != null)
                    foreach (var item in items)
                        allItems.Add(WrapItemIfNeeded(item, isGenericAssetData));
                if (allItems.Count > 0)
                    listBoxItems.Items.AddRange(allItems.ToArray());
            }
            finally
            {
                listBoxItems.EndUpdate();
            }
        }

        private bool programaticallyChangingSelection = false;
        private bool OK = false;

        private Func<object> CreateNewInstance;

        private void UpdatePropertyGridSelection()
        {
            propertyGridItem.SelectedObjects = listBoxItems.SelectedItems.Cast<object>().ToArray();
        }

        private void buttonAdd_Click(object sender, EventArgs e)
        {
            var newItem = CreateNewInstance();
            if (newItem != null)
            {
                var item = WrapItemIfNeeded(newItem, isGenericAssetData);
                allItems.Add(item);

                if (MatchesFilter(item, textBoxSearch.Text))
                {
                    programaticallyChangingSelection = true;
                    listBoxItems.BeginUpdate();
                    try
                    {
                        listBoxItems.Items.Add(item);
                        listBoxItems.SelectedIndices.Clear();
                        listBoxItems.SelectedIndex = listBoxItems.Items.Count - 1;
                    }
                    finally
                    {
                        listBoxItems.EndUpdate();
                        programaticallyChangingSelection = false;
                    }
                    UpdatePropertyGridSelection();
                }
            }
        }

        private void buttonRemove_Click(object sender, EventArgs e)
        {
            if (listBoxItems.SelectedIndices.Count == 0)
                return;

            var selection = new List<int>(listBoxItems.SelectedIndices.Count);
            foreach (int v in listBoxItems.SelectedIndices)
                selection.Add(v);
            selection.Sort();
            int firstSelected = selection[0];

            var removedItems = new HashSet<object>(ReferenceEqualityComparer.Instance);

            programaticallyChangingSelection = true;
            listBoxItems.BeginUpdate();
            try
            {
                listBoxItems.ClearSelected();
                for (int i = selection.Count - 1; i >= 0; i--)
                {
                    int index = selection[i];
                    removedItems.Add(listBoxItems.Items[index]);
                    listBoxItems.Items.RemoveAt(index);
                }

                allItems.RemoveAll(removedItems.Contains);

                if (listBoxItems.Items.Count > 0)
                    listBoxItems.SelectedIndex = Math.Min(firstSelected, listBoxItems.Items.Count - 1);
            }
            finally
            {
                listBoxItems.EndUpdate();
                programaticallyChangingSelection = false;
            }

            UpdatePropertyGridSelection();
        }

        private void buttonCopy_Click(object sender, EventArgs e)
        {
            Clipboard.SetText(SerializeItemsForClipboard(type, listBoxItems.SelectedItems.Cast<object>()));
        }

        private void buttonPaste_Click(object sender, EventArgs e)
        {
            try
            {
                var pastedItems = DeserializeItemsFromClipboard(type, game, Clipboard.GetText());
                if (pastedItems.Count == 0)
                    return;

                allItems.AddRange(pastedItems);
                var visiblePasted = FilterItems(pastedItems, textBoxSearch.Text);
                if (visiblePasted.Count == 0)
                    return;

                programaticallyChangingSelection = true;
                listBoxItems.BeginUpdate();
                try
                {
                    listBoxItems.SelectedIndices.Clear();
                    int startIndex = listBoxItems.Items.Count;
                    listBoxItems.Items.AddRange(visiblePasted.ToArray());
                    for (int i = startIndex; i < listBoxItems.Items.Count; i++)
                        listBoxItems.SetSelected(i, true);
                }
                finally
                {
                    listBoxItems.EndUpdate();
                    programaticallyChangingSelection = false;
                }

                UpdatePropertyGridSelection();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Unable to paste items: " + ex.Message + " Are you sure you have items of the correct type copied?");
            }
        }

        private void listBoxItems_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (programaticallyChangingSelection)
                return;
            UpdatePropertyGridSelection();
        }

        public void SwapItems(int index1, int index2)
        {
            if (index1 < 0 || index1 >= listBoxItems.Items.Count || index2 < 0 || index2 >= listBoxItems.Items.Count)
                return;

            // the visible items may not be adjacent in allItems when filtered, so swap their positions there too
            int all1 = IndexInAllItems(listBoxItems.Items[index1]);
            int all2 = IndexInAllItems(listBoxItems.Items[index2]);
            (allItems[all2], allItems[all1]) = (allItems[all1], allItems[all2]);

            (listBoxItems.Items[index2], listBoxItems.Items[index1]) = (listBoxItems.Items[index1], listBoxItems.Items[index2]);
        }

        private int IndexInAllItems(object item) => allItems.FindIndex(x => ReferenceEquals(x, item));

        internal readonly record struct ReorderResult(bool Changed, IReadOnlyList<int> NewSelectedIndices);

        internal static bool MatchesFilter(object item, string searchText)
        {
            string search = searchText?.Trim() ?? string.Empty;
            return search.Length == 0 || (item?.ToString()?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false);
        }

        internal static List<object> FilterItems(IReadOnlyList<object> items, string searchText)
        {
            var filtered = new List<object>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (MatchesFilter(item, searchText))
                    filtered.Add(item);
            }
            return filtered;
        }

        internal static List<int> AddItemsWithFilter(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<object> itemsToAdd,
            string searchText)
        {
            ArgumentNullException.ThrowIfNull(allItems);
            ArgumentNullException.ThrowIfNull(visibleItems);

            var addedVisibleIndices = new List<int>();
            if (itemsToAdd == null)
                return addedVisibleIndices;

            foreach (var item in itemsToAdd)
            {
                allItems.Add(item);
                if (MatchesFilter(item, searchText))
                {
                    addedVisibleIndices.Add(visibleItems.Count);
                    visibleItems.Add(item);
                }
            }

            return addedVisibleIndices;
        }

        internal static ReorderResult ReorderItems(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<int> selectedVisibleIndices,
            bool moveUp)
        {
            ArgumentNullException.ThrowIfNull(allItems);
            ArgumentNullException.ThrowIfNull(visibleItems);

            if (selectedVisibleIndices == null || visibleItems.Count == 0)
                return new ReorderResult(false, []);

            var selectedSet = new SortedSet<int>();
            foreach (int index in selectedVisibleIndices)
            {
                if (index >= 0 && index < visibleItems.Count)
                    selectedSet.Add(index);
            }

            if (selectedSet.Count == 0)
                return new ReorderResult(false, []);

            var selected = new List<int>(selectedSet);

            // Build an O(N) index map from item reference to its index(es) in allItems.
            var indexMap = new Dictionary<object, Queue<int>>(allItems.Count, ReferenceEqualityComparer.Instance);
            for (int i = 0; i < allItems.Count; i++)
            {
                var item = allItems[i];
                if (item == null)
                    continue;

                if (!indexMap.TryGetValue(item, out var queue))
                {
                    queue = new Queue<int>();
                    indexMap[item] = queue;
                }
                queue.Enqueue(i);
            }

            int[] visibleToAll = new int[visibleItems.Count];
            for (int i = 0; i < visibleItems.Count; i++)
            {
                var item = visibleItems[i];
                if (item != null && indexMap.TryGetValue(item, out var queue) && queue.Count > 0)
                    visibleToAll[i] = queue.Dequeue();
                else
                    visibleToAll[i] = -1;
            }

            bool changed = false;
            var newSelected = new List<int>(selected.Count);

            if (moveUp)
            {
                int minMovable = 0;
                foreach (int i in selected)
                {
                    if (i > minMovable)
                    {
                        int target = i - 1;
                        (visibleItems[target], visibleItems[i]) = (visibleItems[i], visibleItems[target]);
                        int allTarget = visibleToAll[target];
                        int allCurrent = visibleToAll[i];
                        if (allTarget >= 0 && allCurrent >= 0)
                            (allItems[allTarget], allItems[allCurrent]) = (allItems[allCurrent], allItems[allTarget]);

                        newSelected.Add(target);
                        minMovable = target + 1;
                        changed = true;
                    }
                    else
                    {
                        newSelected.Add(i);
                        minMovable = i + 1;
                    }
                }
            }
            else
            {
                int maxMovable = visibleItems.Count - 1;
                for (int s = selected.Count - 1; s >= 0; s--)
                {
                    int i = selected[s];
                    if (i < maxMovable)
                    {
                        int target = i + 1;
                        (visibleItems[target], visibleItems[i]) = (visibleItems[i], visibleItems[target]);
                        int allTarget = visibleToAll[target];
                        int allCurrent = visibleToAll[i];
                        if (allTarget >= 0 && allCurrent >= 0)
                            (allItems[allTarget], allItems[allCurrent]) = (allItems[allCurrent], allItems[allTarget]);

                        newSelected.Add(target);
                        maxMovable = target - 1;
                        changed = true;
                    }
                    else
                    {
                        newSelected.Add(i);
                        maxMovable = i - 1;
                    }
                }
                newSelected.Reverse();
            }

            return new ReorderResult(changed, newSelected);
        }

        private void textBoxSearch_TextChanged(object sender, EventArgs e)
        {
            var selected = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var item in listBoxItems.SelectedItems)
                selected.Add(item);

            var filtered = FilterItems(allItems, textBoxSearch.Text);

            programaticallyChangingSelection = true;
            listBoxItems.BeginUpdate();
            try
            {
                listBoxItems.Items.Clear();
                if (filtered.Count > 0)
                    listBoxItems.Items.AddRange(filtered.ToArray());
                if (selected.Count > 0)
                {
                    for (int i = 0; i < filtered.Count; i++)
                        if (selected.Contains(filtered[i]))
                            listBoxItems.SetSelected(i, true);
                }
            }
            finally
            {
                listBoxItems.EndUpdate();
                programaticallyChangingSelection = false;
            }

            UpdatePropertyGridSelection();
        }

        // pressing Enter in the search box shouldn't trigger the OK button and close the dialog
        private void textBoxSearch_Enter(object sender, EventArgs e) => AcceptButton = null;
        private void textBoxSearch_Leave(object sender, EventArgs e) => AcceptButton = buttonOK;

        private void MoveSelectedItems(bool moveUp)
        {
            if (listBoxItems.SelectedIndices.Count == 0)
                return;

            var visibleItems = listBoxItems.Items.Cast<object>().ToList();
            var selectedIndices = listBoxItems.SelectedIndices.Cast<int>().ToList();
            ReorderResult result = ReorderItems(allItems, visibleItems, selectedIndices, moveUp);
            if (!result.Changed)
                return;

            programaticallyChangingSelection = true;
            listBoxItems.BeginUpdate();
            try
            {
                listBoxItems.ClearSelected();
                for (int i = 0; i < visibleItems.Count; i++)
                {
                    if (!ReferenceEquals(listBoxItems.Items[i], visibleItems[i]))
                        listBoxItems.Items[i] = visibleItems[i];
                }
                foreach (int i in result.NewSelectedIndices)
                    listBoxItems.SetSelected(i, true);
            }
            finally
            {
                listBoxItems.EndUpdate();
                programaticallyChangingSelection = false;
            }

            UpdatePropertyGridSelection();
        }

        private void buttonArrowUp_Click(object sender, EventArgs e) => MoveSelectedItems(moveUp: true);

        private void buttonArrowDown_Click(object sender, EventArgs e) => MoveSelectedItems(moveUp: false);

        private void buttonCancel_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void buttonOK_Click(object sender, EventArgs e)
        {
            OK = true;
            Close();
        }

        private void propertyGridItem_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (listBoxItems.SelectedIndices.Count == 0)
                return;

            var selectedIndices = listBoxItems.SelectedIndices.Cast<int>().ToList();
            programaticallyChangingSelection = true;
            listBoxItems.BeginUpdate();
            try
            {
                listBoxItems.SelectedIndices.Clear();
                foreach (int i in selectedIndices)
                    listBoxItems.Items[i] = listBoxItems.Items[i];
                foreach (var i in selectedIndices)
                    listBoxItems.SetSelected(i, true);
            }
            finally
            {
                listBoxItems.EndUpdate();
                programaticallyChangingSelection = false;
            }
        }

        private string GetFormTitle()
        {
            var result = type.ToString().Replace("IndustrialPark.", "");
            if (result == "AssetIdWrapper")
                result = "Asset ID";
            return result + " Collection Editor";
        }

        internal static object CreateDefaultItem(Type type, GameVersion game)
        {
            if (type == typeof(PipeInfo))
                return PipeInfo.Create(game);

            bool isGenericAssetData = typeof(GenericAssetDataContainer).IsAssignableFrom(type);
            ConstructorInfo constructor = isGenericAssetData
                ? type.GetConstructor([typeof(GameVersion)]) ?? type.GetConstructor(Type.EmptyTypes)
                : type.GetConstructor(Type.EmptyTypes);
            if (constructor != null)
            {
                object[] args = constructor.GetParameters().Length == 0 ? [] : [game];
                return constructor.Invoke(args);
            }

            if (!isGenericAssetData)
            {
                ConstructorInfo optionalCtor = type.GetConstructors()
                    .FirstOrDefault(c => c.GetParameters().All(p => p.HasDefaultValue));
                if (optionalCtor != null)
                {
                    object[] args = optionalCtor.GetParameters().Select(p => p.DefaultValue).ToArray();
                    return optionalCtor.Invoke(args);
                }
            }

            if (type.IsValueType)
                return Activator.CreateInstance(type);

            throw new ArgumentException("Unable to create new item of type.");
        }

        internal static object WrapItemIfNeeded(object item, bool isGenericAssetData) =>
            isGenericAssetData && item != null ? DynamicTypeDescriptor.Create(item) : item;

        internal static object UnwrapItemIfNeeded(object item) =>
            item is DynamicTypeDescriptor descriptor ? descriptor.Component : item;

        internal static Array BuildResultArray(Type type, IReadOnlyList<object> items)
        {
            Array result = Array.CreateInstance(type, items.Count);
            for (int i = 0; i < items.Count; i++)
                result.SetValue(UnwrapItemIfNeeded(items[i]), i);
            return result;
        }

        internal static string SerializeItemsForClipboard(Type type, IEnumerable<object> selectedItems)
        {
            bool isGenericAssetData = typeof(GenericAssetDataContainer).IsAssignableFrom(type);
            object[] items = isGenericAssetData
                ? selectedItems.Select(x => ((GenericAssetDataContainer)UnwrapItemIfNeeded(x)).Serialize(Endianness.Little)).ToArray()
                : selectedItems.Select(UnwrapItemIfNeeded).ToArray();
            return JsonConvert.SerializeObject(items);
        }

        internal static List<object> DeserializeItemsFromClipboard(Type type, GameVersion game, string clipboardText)
        {
            bool isGenericAssetData = typeof(GenericAssetDataContainer).IsAssignableFrom(type);
            var pastedItems = new List<object>();
            if (isGenericAssetData)
            {
                var clipboard = JsonConvert.DeserializeObject<byte[][]>(clipboardText);
                if (clipboard == null)
                    throw new InvalidOperationException("Clipboard does not contain valid items.");
                foreach (var item in clipboard)
                    pastedItems.Add(WrapItemIfNeeded(CreatePastedInstance(type, game, item), true));
            }
            else
            {
                var clipboard = (IEnumerable)JsonConvert.DeserializeObject(clipboardText, typeof(IEnumerable<>).MakeGenericType(type));
                if (clipboard == null)
                    throw new InvalidOperationException("Clipboard does not contain valid items.");
                foreach (var item in clipboard)
                    pastedItems.Add(item);
            }
            return pastedItems;
        }

        private object CreateNewInstanceDefault() => CreateDefaultItem(type, game);

        private static object CreatePastedInstance(Type type, GameVersion game, byte[] item)
        {
            using (var reader = new EndianBinaryReader(item, Endianness.Little))
            {
                if (type == typeof(PipeInfo))
                    return PipeInfo.Read(reader, game);
                ConstructorInfo constructor = type.GetConstructor([typeof(EndianBinaryReader), typeof(GameVersion)]);
                if (constructor != null)
                    return constructor.Invoke([reader, game]);

                constructor = type.GetConstructor([typeof(EndianBinaryReader)]);
                if (constructor != null)
                    return constructor.Invoke([reader]);
            }
            throw new InvalidOperationException("Unable to create pasted item of type.");
        }
    }
}