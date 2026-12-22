using EvilHop.Assets;
using EvilHop.Serialization;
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
        public static Array Get(GameVersion game, Type type, Array items, AssetPropertyCollectionOptionsAttribute options, IWin32Window owner = null) =>
            Get(game, null, type, items, options, owner, null);

        public static Array Get(GameVersion game, Platform? platform, Type type, Array items, AssetPropertyCollectionOptionsAttribute options, IWin32Window owner = null) =>
            Get(game, platform, type, items, options, owner, null);

        public static Array Get(GameVersion game, Platform? platform, Type type, Array items, AssetPropertyCollectionOptionsAttribute options, IWin32Window owner, FormatProfile formatProfile)
        {
            using var editor = new CollectionEditor(game, platform, type, items, options, formatProfile);
            editor.ShowDialog(ModalOwnerResolver.Resolve(owner));

            if (editor.OK)
                return BuildResultArray(editor.type, editor.allItems);
            return null;
        }

        private readonly GameVersion game;
        private readonly Type type;
        private readonly bool isGenericAssetData;
        private readonly FormatProfile formatProfile;

        internal const int SearchDebounceIntervalMs = 150;

        // all items, including those hidden by the search filter; listBoxItems only shows the filtered ones
        private readonly List<object> allItems = new List<object>();
        private readonly CollectionEditorDisplayTextCache displayTextCache = new();
        private readonly System.Windows.Forms.Timer searchDebounceTimer;
        private readonly CollectionEditorSearchDebouncer searchDebouncer;
        private bool isClosing;

        private CollectionEditor(GameVersion game, Platform? platform, Type type, Array items, AssetPropertyCollectionOptionsAttribute options, FormatProfile formatProfile = null)
        {
            InitializeComponent();

            searchDebounceTimer = new System.Windows.Forms.Timer(components) { Interval = SearchDebounceIntervalMs };
            searchDebouncer = new CollectionEditorSearchDebouncer(
                new WinFormsSearchDebounceTimer(searchDebounceTimer),
                ApplySearchFilter,
                CanApplySearchFilter);
            textBoxSearch.KeyDown += textBoxSearch_KeyDown;

            if (propertyGridItem is AssetReferencePropertyGrid refGrid)
            {
                refGrid.PropertyChangeNotifier = CreatePropertyChangeNotifier(
                    RefreshSelectedListBoxItems,
                    () =>
                    {
                        if (!IsDisposed && !Disposing && propertyGridItem != null && !propertyGridItem.IsDisposed && !propertyGridItem.Disposing)
                            propertyGridItem.Refresh();
                    });
            }

            this.game = game;
            this.type = type;
            this.formatProfile = formatProfile;
            AssetMetadataRegistration.EnsureRegistered();
            AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(type);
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

            CreateNewInstance = CollectionEditorCoordinator.CreateItemFactory(type, game, ChooseEnumValue, platform, items);

            Text = GetFormTitle();

            listBoxItems.BeginUpdate();
            try
            {
                listBoxItems.Items.Clear();
                if (items != null)
                    foreach (var item in items)
                        allItems.Add(WrapItemIfNeeded(item, isGenericAssetData, formatProfile));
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
            try
            {
                FlushPendingSearch();

                var newItem = CreateNewInstance();
                if (newItem != null)
                {
                    var item = WrapItemIfNeeded(newItem, isGenericAssetData, formatProfile);
                    allItems.Add(item);

                    if (CollectionEditorListOperations.MatchesFilter(item, textBoxSearch.Text, displayTextCache))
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
            catch (Exception ex)
            {
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Unable to add item: " + ex.Message);
            }
        }

        private List<object> CopyVisibleItems()
        {
            var items = listBoxItems.Items;
            var result = new List<object>(items.Count);
            for (int i = 0; i < items.Count; i++)
                result.Add(items[i]);
            return result;
        }

        private int[] CopySelectedIndices()
        {
            var selected = listBoxItems.SelectedIndices;
            var result = new int[selected.Count];
            for (int i = 0; i < selected.Count; i++)
                result[i] = selected[i];
            return result;
        }

        private void buttonRemove_Click(object sender, EventArgs e)
        {
            if (listBoxItems.SelectedIndices.Count == 0)
                return;

            var visibleItems = CopyVisibleItems();
            var selectedIndices = CopySelectedIndices();
            var removedItems = new List<object>(selectedIndices.Length);
            for (int i = 0; i < selectedIndices.Length; i++)
            {
                int idx = selectedIndices[i];
                if ((uint)idx < (uint)visibleItems.Count)
                    removedItems.Add(visibleItems[idx]);
            }

            CollectionEditorCoordinator.RemoveResult result = RemoveItems(allItems, visibleItems, selectedIndices);
            if (!result.Changed)
                return;

            displayTextCache.InvalidateRange(removedItems);

            programaticallyChangingSelection = true;
            listBoxItems.BeginUpdate();
            try
            {
                listBoxItems.ClearSelected();
                listBoxItems.Items.Clear();
                if (visibleItems.Count > 0)
                    listBoxItems.Items.AddRange(visibleItems.ToArray());

                if (result.NewSelectedIndex >= 0 && result.NewSelectedIndex < listBoxItems.Items.Count)
                    listBoxItems.SelectedIndex = result.NewSelectedIndex;
            }
            finally
            {
                listBoxItems.EndUpdate();
                programaticallyChangingSelection = false;
            }

            UpdatePropertyGridSelection();
            FlushPendingSearch();
        }

        private void buttonCopy_Click(object sender, EventArgs e)
        {
            try
            {
                if (TrySerializeItemsForClipboard(type, listBoxItems.SelectedItems.Cast<object>(), out string serialized))
                    Clipboard.SetText(serialized);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Unable to copy items: " + ex.Message);
            }
        }

        private void buttonPaste_Click(object sender, EventArgs e)
        {
            try
            {
                FlushPendingSearch();

                var pastedItems = DeserializeItemsFromClipboard(type, game, Clipboard.GetText(), formatProfile);
                if (pastedItems.Count == 0)
                    return;

                allItems.AddRange(pastedItems);
                var visiblePasted = CollectionEditorListOperations.FilterItems(pastedItems, textBoxSearch.Text, displayTextCache);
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
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Unable to paste items: " + ex.Message + " Are you sure you have items of the correct type copied?");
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
            var visibleItems = CopyVisibleItems();
            if (!CollectionEditorCoordinator.TrySwapItems(allItems, visibleItems, index1, index2))
                return;

            listBoxItems.Items[index1] = visibleItems[index1];
            listBoxItems.Items[index2] = visibleItems[index2];
            FlushPendingSearch();
        }

        internal readonly record struct ReorderResult(bool Changed, IReadOnlyList<int> NewSelectedIndices);

        internal static bool MatchesFilter(object item, string searchText) =>
            CollectionEditorCoordinator.MatchesFilter(item, searchText);

        internal static List<object> FilterItems(IReadOnlyList<object> items, string searchText) =>
            CollectionEditorCoordinator.FilterItems(items, searchText);

        internal static List<int> AddItemsWithFilter(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<object> itemsToAdd,
            string searchText) =>
            CollectionEditorCoordinator.AddItemsWithFilter(allItems, visibleItems, itemsToAdd, searchText);

        internal static CollectionEditorCoordinator.RemoveResult RemoveItems(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<int> selectedVisibleIndices) =>
            CollectionEditorCoordinator.RemoveItems(allItems, visibleItems, selectedVisibleIndices);

        internal static ReorderResult ReorderItems(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<int> selectedVisibleIndices,
            bool moveUp) =>
            CollectionEditorCoordinator.ReorderItems(allItems, visibleItems, selectedVisibleIndices, moveUp);

        internal bool CanApplySearchFilter() =>
            !IsDisposed &&
            !Disposing &&
            !isClosing &&
            allItems != null &&
            textBoxSearch is { IsDisposed: false, Disposing: false } &&
            listBoxItems is { IsDisposed: false, Disposing: false } &&
            propertyGridItem is { IsDisposed: false, Disposing: false };

        internal void StopSearchDebounceTimer()
        {
            searchDebouncer?.CancelPending();
            searchDebounceTimer?.Stop();
        }

        internal void FlushPendingSearch()
        {
            searchDebouncer?.FlushPending();
        }

        internal void DisposeSearchResources()
        {
            isClosing = true;
            searchDebounceTimer?.Stop();
            searchDebouncer?.Dispose();
            displayTextCache?.Clear();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            isClosing = true;
            StopSearchDebounceTimer();
            base.OnFormClosing(e);
        }

        internal void textBoxSearch_TextChanged(object sender, EventArgs e)
        {
            if (!CanApplySearchFilter())
            {
                StopSearchDebounceTimer();
                return;
            }

            if (searchDebouncer != null)
                searchDebouncer.NotifySearchTextChanged(textBoxSearch.Text);
            else
                ApplySearchFilter();
        }

        private void textBoxSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                FlushPendingSearch();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        internal void ApplySearchFilter()
        {
            if (!CanApplySearchFilter())
                return;

            var selected = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var item in listBoxItems.SelectedItems)
                selected.Add(item);

            var filtered = CollectionEditorListOperations.FilterItems(allItems, textBoxSearch.Text, displayTextCache);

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
        private void textBoxSearch_Leave(object sender, EventArgs e)
        {
            FlushPendingSearch();
            AcceptButton = buttonOK;
        }

        private void MoveSelectedItems(bool moveUp)
        {
            if (listBoxItems.SelectedIndices.Count == 0)
                return;

            var visibleItems = CopyVisibleItems();
            var selectedIndices = CopySelectedIndices();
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
            FlushPendingSearch();
        }

        private void buttonArrowUp_Click(object sender, EventArgs e) => MoveSelectedItems(moveUp: true);

        private void buttonArrowDown_Click(object sender, EventArgs e) => MoveSelectedItems(moveUp: false);

        private void buttonCancel_Click(object sender, EventArgs e)
        {
            isClosing = true;
            StopSearchDebounceTimer();
            Close();
        }

        private void buttonOK_Click(object sender, EventArgs e)
        {
            isClosing = true;
            StopSearchDebounceTimer();
            OK = true;
            Close();
        }

        internal static IAssetPropertyChangeNotifier CreatePropertyChangeNotifier(
            Action refreshSelectedItems,
            Action refreshGrid) =>
            new CollectionItemPropertyChangeNotifier(refreshSelectedItems, refreshGrid);

        private sealed class CollectionItemPropertyChangeNotifier(
            Action refreshSelectedItems,
            Action refreshGrid) : IAssetPropertyChangeNotifier
        {
            public void NotifyPropertyChanged()
            {
                refreshSelectedItems?.Invoke();
                refreshGrid?.Invoke();
            }
        }

        private void RefreshSelectedListBoxItems()
        {
            if (IsDisposed || Disposing || listBoxItems == null || listBoxItems.IsDisposed || listBoxItems.Disposing || listBoxItems.SelectedIndices.Count == 0)
                return;

            var selectedIndices = listBoxItems.SelectedIndices.Cast<int>().ToList();
            programaticallyChangingSelection = true;
            listBoxItems.BeginUpdate();
            try
            {
                listBoxItems.SelectedIndices.Clear();
                foreach (int i in selectedIndices)
                {
                    object item = listBoxItems.Items[i];
                    displayTextCache?.Invalidate(item);
                    listBoxItems.Items[i] = item;
                }
                foreach (var i in selectedIndices)
                    listBoxItems.SetSelected(i, true);
            }
            finally
            {
                listBoxItems.EndUpdate();
                programaticallyChangingSelection = false;
            }

            FlushPendingSearch();
        }

        private void propertyGridItem_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            RefreshSelectedListBoxItems();
        }

        private string GetFormTitle() => CollectionEditorCoordinator.GetFormTitle(type);

        internal static object CreateDefaultItem(Type type, GameVersion game) =>
            CollectionEditorCoordinator.CreateDefaultItem(type, game);

        internal static object WrapItemIfNeeded(object item, bool isGenericAssetData) =>
            CollectionEditorCoordinator.WrapItemIfNeeded(item, isGenericAssetData);

        internal static object WrapItemIfNeeded(object item, bool isGenericAssetData, FormatProfile formatProfile) =>
            CollectionEditorCoordinator.WrapItemIfNeeded(item, isGenericAssetData, formatProfile);

        internal static object UnwrapItemIfNeeded(object item) =>
            CollectionEditorCoordinator.UnwrapItemIfNeeded(item);

        internal static Array BuildResultArray(Type type, IReadOnlyList<object> items) =>
            CollectionEditorCoordinator.BuildResultArray(type, items);

        internal static bool TrySerializeItemsForClipboard(Type type, IEnumerable<object> selectedItems, out string json) =>
            CollectionEditorCoordinator.TrySerializeItemsForClipboard(type, selectedItems, out json);

        internal static string SerializeItemsForClipboard(Type type, IEnumerable<object> selectedItems) =>
            CollectionEditorCoordinator.SerializeItemsForClipboard(type, selectedItems);

        internal static List<object> DeserializeItemsFromClipboard(Type type, GameVersion game, string clipboardText) =>
            CollectionEditorCoordinator.DeserializeItemsFromClipboard(type, game, clipboardText);

        internal static List<object> DeserializeItemsFromClipboard(Type type, GameVersion game, string clipboardText, FormatProfile formatProfile) =>
            CollectionEditorCoordinator.DeserializeItemsFromClipboard(type, game, clipboardText, formatProfile);

        private (object selected, bool ok) ChooseEnumValue(Type enumType, IEnumerable allowedValues)
        {
            if (enumType == typeof(ParticleCommandType))
            {
                var (selected, ok) = ChooseGeneric<ParticleCommandType>.Get(allowedValues.Cast<ParticleCommandType>(), this);
                return (selected, ok);
            }

            if (enumType == typeof(ShrapnelAsset.FragmentKind))
            {
                var (selected, ok) = ChooseGeneric<ShrapnelAsset.FragmentKind>.Get(allowedValues.Cast<ShrapnelAsset.FragmentKind>(), this);
                return (selected, ok);
            }

            if (enumType == typeof(UIMotionCommand.Command))
            {
                var (selected, ok) = ChooseGeneric<UIMotionCommand.Command>.Get(allowedValues.Cast<UIMotionCommand.Command>(), this);
                return (selected, ok);
            }

            if (enumType == typeof(Platform))
            {
                var (selected, ok) = ChooseGeneric<Platform>.Get(allowedValues.Cast<Platform>(), this);
                return (selected, ok);
            }

            return (null, false);
        }
    }
}