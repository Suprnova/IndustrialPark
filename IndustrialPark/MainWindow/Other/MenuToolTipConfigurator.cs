using System;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Other;

public static class MenuToolTipConfigurator
{
    public const int DefaultAutoPopDelay = 20000;
    public const int DefaultInitialDelay = 200;
    public const int DefaultReshowDelay = 100;

    private static readonly PropertyInfo ToolStripToolTipProperty =
        typeof(ToolStrip).GetProperty("ToolTip", BindingFlags.NonPublic | BindingFlags.Instance);

    private static readonly PropertyInfo ToolTipHandleProperty =
        typeof(ToolTip).GetProperty("Handle", BindingFlags.NonPublic | BindingFlags.Instance);

    public static bool TryConfigureMenuToolTips(
        MenuStrip menuStrip,
        int autoPopDelay = DefaultAutoPopDelay,
        int initialDelay = DefaultInitialDelay,
        int reshowDelay = DefaultReshowDelay)
    {
        return TryConfigureMenuToolTips(
            menuStrip,
            ResolveToolTip,
            EnsureToolTipHandle,
            autoPopDelay,
            initialDelay,
            reshowDelay);
    }

    internal static bool TryConfigureMenuToolTips(
        MenuStrip menuStrip,
        Func<ToolStripDropDown, ToolTip> resolveToolTip,
        Func<ToolTip, bool> ensureToolTipHandle,
        int autoPopDelay = DefaultAutoPopDelay,
        int initialDelay = DefaultInitialDelay,
        int reshowDelay = DefaultReshowDelay)
    {
        if (menuStrip == null || resolveToolTip == null || ensureToolTipHandle == null)
            return false;

        bool allSucceeded = true;

        void ConfigureDropDowns(ToolStripItemCollection items)
        {
            foreach (ToolStripMenuItem menuItem in items.OfType<ToolStripMenuItem>())
            {
                if (!menuItem.HasDropDownItems)
                    continue;

                ToolStripDropDown dropDown = menuItem.DropDown;
                try
                {
                    ToolTip toolTip = resolveToolTip(dropDown);
                    if (toolTip != null && ensureToolTipHandle(toolTip))
                    {
                        toolTip.AutoPopDelay = autoPopDelay;
                        toolTip.InitialDelay = initialDelay;
                        toolTip.ReshowDelay = reshowDelay;
                    }
                    else
                    {
                        allSucceeded = false;
                    }
                }
                catch
                {
                    allSucceeded = false;
                }

                ConfigureDropDowns(dropDown.Items);
            }
        }

        ConfigureDropDowns(menuStrip.Items);
        return allSucceeded;
    }

    private static ToolTip ResolveToolTip(ToolStripDropDown dropDown)
    {
        if (dropDown == null || ToolStripToolTipProperty == null)
            return null;

        try
        {
            return ToolStripToolTipProperty.GetValue(dropDown) as ToolTip;
        }
        catch
        {
            return null;
        }
    }

    private static bool EnsureToolTipHandle(ToolTip toolTip)
    {
        if (toolTip == null || ToolTipHandleProperty == null)
            return false;

        try
        {
            return ToolTipHandleProperty.GetValue(toolTip) is IntPtr handle && handle != IntPtr.Zero;
        }
        catch
        {
            return false;
        }
    }
}
