using System;

namespace IndustrialPark.ArchiveEditors;

public static class InternalEditorDockingHelper
{
    internal const int WM_MOVING = 0x0216;
    internal const int WM_EXITSIZEMOVE = 0x0232;

    internal static bool ProcessDockingWindowMessage(
        int msg,
        bool isDocked,
        bool isMainFormLive,
        ref bool isInDockingZone,
        Func<bool> queryPointerInDockingZone,
        Action onFormDropped)
    {
        if (isDocked || !isMainFormLive)
        {
            isInDockingZone = false;
            return false;
        }

        if (msg == WM_MOVING)
        {
            isInDockingZone = queryPointerInDockingZone();
            return true;
        }

        if (msg == WM_EXITSIZEMOVE)
        {
            if (isInDockingZone)
            {
                isInDockingZone = false;
                onFormDropped?.Invoke();
                return true;
            }
        }

        return false;
    }
}
