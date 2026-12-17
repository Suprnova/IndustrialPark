using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public static class TemplateMenuBuilder
{
    public static ToolStripMenuItem GetTemplateMenuItem(AssetTemplate template, EventHandler eventHandler)
    {
        var item = new ToolStripMenuItem(template.GetName()) { Tag = template };
        item.Click += eventHandler;
        return item;
    }

    public static List<ToolStripMenuItem> PopulateTemplateMenusAt(ToolStripMenuItem menu, EventHandler eventHandler, bool pasteClipboard)
    {
        foreach (var entry in AssetFactoryService.GetTemplateMenuTree(pasteClipboard))
            menu.DropDownItems.Add(BuildToolStripItem(entry, eventHandler));

        var result = new List<ToolStripMenuItem>();
        foreach (var i in menu.DropDownItems)
            if (i is ToolStripMenuItem item)
                result.AddRange(GetAllItems(item));

        return result;
    }

    private static ToolStripItem BuildToolStripItem(TemplateMenuEntry entry, EventHandler eventHandler) => entry switch
    {
        TemplateMenuSeparator => new ToolStripSeparator(),
        TemplateMenuItem item => GetTemplateMenuItem(item.Template, eventHandler),
        TemplateMenuGroup group => BuildGroupMenuItem(group, eventHandler),
        _ => throw new ArgumentOutOfRangeException(nameof(entry), entry, "Unknown template menu entry.")
    };

    private static ToolStripMenuItem BuildGroupMenuItem(TemplateMenuGroup group, EventHandler eventHandler)
    {
        var menuItem = new ToolStripMenuItem(group.Title);
        foreach (var child in group.Items)
            menuItem.DropDownItems.Add(BuildToolStripItem(child, eventHandler));
        return menuItem;
    }

    private static List<ToolStripMenuItem> GetAllItems(ToolStripMenuItem item)
    {
        var result = new List<ToolStripMenuItem>();
        if (item is ToolStripMenuItem tsmi)
        {
            if (tsmi.Tag is AssetTemplate)
                result.Add(tsmi);
            if (tsmi.HasDropDownItems)
                foreach (var i in tsmi.DropDownItems)
                    if (i is ToolStripMenuItem tsmi2)
                        result.AddRange(GetAllItems(tsmi2));
        }
        return result;
    }
}
