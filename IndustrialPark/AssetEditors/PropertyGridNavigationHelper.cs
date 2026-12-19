using System.Collections.Generic;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public static class PropertyGridNavigationHelper
{
    public static string[] GetPropertyPath(GridItem item)
    {
        var path = new List<string>();
        while (item != null)
        {
            if (item.GridItemType == GridItemType.Property && item.PropertyDescriptor != null)
                path.Add(item.PropertyDescriptor.Name);
            item = item.Parent;
        }
        path.Reverse();
        return path.ToArray();
    }

    public static void SelectFirstProperty(GridItem gridItem)
    {
        if (gridItem == null)
            return;

        var root = gridItem;
        while (root.Parent != null)
            root = root.Parent;
        FindFirstPropertyRecursive(root)?.Select();
    }

    public static GridItem FindFirstPropertyRecursive(GridItem item)
    {
        if (item?.GridItems == null)
            return null;

        foreach (GridItem child in item.GridItems)
        {
            if (child.GridItemType == GridItemType.Property)
                return child;
            if (child.GridItemType == GridItemType.Category && child.GridItems != null && child.GridItems.Count > 0)
            {
                var nested = FindFirstPropertyRecursive(child);
                if (nested != null)
                    return nested;
            }
        }
        return null;
    }
}
