using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    internal sealed class CollectionEditorDisplayTextCache
    {
        private readonly Dictionary<object, string> displayTextByItem = new(ReferenceEqualityComparer.Instance);

        public int Count => displayTextByItem.Count;

        public string GetDisplayText(object item)
        {
            if (item == null)
                return string.Empty;

            ref string cached = ref CollectionsMarshal.GetValueRefOrAddDefault(displayTextByItem, item, out bool exists);
            if (!exists)
                cached = item.ToString() ?? string.Empty;

            return cached;
        }

        public bool Invalidate(object item)
        {
            if (item == null)
                return false;

            return displayTextByItem.Remove(item);
        }

        public void InvalidateRange(IEnumerable<object> items)
        {
            if (items == null)
                return;

            foreach (object item in items)
            {
                if (item != null)
                    displayTextByItem.Remove(item);
            }
        }

        public void Clear() => displayTextByItem.Clear();
    }
}
