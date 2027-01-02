using System;
using System.Drawing;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// Pure geometry and state-transition helpers for docked editor splitters, docking zones, and tab drag-to-undock.
/// </summary>
internal static class DockLayoutHelper
{
    internal const int DefaultImaginaryDockZoneMaxWidth = 360;
    internal const int DefaultUndockTitleBarOffset = 15;

    internal readonly record struct TabDragState(
        bool IsDragging,
        Point StartPoint,
        Rectangle InitialBounds)
    {
        public static TabDragState Empty => new(false, Point.Empty, Rectangle.Empty);
    }

    internal static int? TryClampSplitterDistance(
        int desired,
        int totalSize,
        int splitterWidth,
        int panel1MinSize,
        int panel2MinSize)
    {
        int minDistance = Math.Max(0, panel1MinSize);
        int maxDistance = totalSize - splitterWidth - Math.Max(0, panel2MinSize);
        if (maxDistance < minDistance)
            return null;

        return Math.Clamp(desired, minDistance, maxDistance);
    }

    internal static Rectangle ComputeImaginaryDockingZone(
        Rectangle containerScreenBounds,
        int maxWidth = DefaultImaginaryDockZoneMaxWidth)
    {
        int width = Math.Min(Math.Max(0, maxWidth), Math.Max(0, containerScreenBounds.Width));
        return new Rectangle(
            containerScreenBounds.Right - width,
            containerScreenBounds.Top,
            width,
            containerScreenBounds.Height);
    }

    internal static bool IsPointInDockingZone(
        Point pointerPosition,
        bool hasDockedEditors,
        Rectangle dockedTabBounds,
        Rectangle imaginaryDockingZone) =>
        hasDockedEditors
            ? dockedTabBounds.Contains(pointerPosition)
            : imaginaryDockingZone.Contains(pointerPosition);

    internal static bool CanQueryDockingZone(bool formHandleReady, bool tabControlHandleReady) =>
        formHandleReady && tabControlHandleReady;

    internal static bool TryEvaluatePointerInDockingZone(
        bool formHandleReady,
        bool tabControlHandleReady,
        bool hasDockedEditors,
        Func<Point> getCursorPosition,
        Func<Rectangle> getDockedTabScreenBounds,
        Rectangle imaginaryDockingZone)
    {
        if (!CanQueryDockingZone(formHandleReady, tabControlHandleReady))
            return false;

        Rectangle currentBounds = hasDockedEditors
            ? getDockedTabScreenBounds()
            : Rectangle.Empty;

        return IsPointInDockingZone(
            getCursorPosition(),
            hasDockedEditors,
            currentBounds,
            imaginaryDockingZone);
    }

    internal static bool CanCollapseEmptyDockPanel(
        bool formLive,
        bool tabControlLive,
        bool splitContainerLive,
        int dockedEditorsCount) =>
        formLive && tabControlLive && splitContainerLive && dockedEditorsCount == 0;

    internal static bool CanBeginUndock(bool formLive, bool tabControlLive) =>
        formLive && tabControlLive;

    internal static bool CanBeginUndockedWindowDrag(bool formLive, bool editorHandleReady) =>
        formLive && editorHandleReady;

    internal static bool CanMutateAssetListDock(
        bool formLive,
        bool splitContainerLive,
        bool panelLeftLive) =>
        formLive && splitContainerLive && panelLeftLive;

    internal static bool TryUndockEditor(
        bool formLive,
        bool tabControlLive,
        bool collapseEnabled,
        Action detachFromTab,
        Action showFloatingEditor,
        Action restoreToTab,
        Action disposeTabPage,
        Action collapseDockPanelIfEmpty,
        Func<bool> isFormLiveAfterShow,
        Func<bool> isEditorHandleReadyAfterShow,
        Action beginNativeWindowDrag)
    {
        if (!CanBeginUndock(formLive, tabControlLive))
            return false;

        detachFromTab?.Invoke();

        try
        {
            showFloatingEditor?.Invoke();
        }
        catch
        {
            restoreToTab?.Invoke();
            return false;
        }

        disposeTabPage?.Invoke();

        if (collapseEnabled)
            collapseDockPanelIfEmpty?.Invoke();

        if (CanBeginUndockedWindowDrag(
            isFormLiveAfterShow?.Invoke() ?? false,
            isEditorHandleReadyAfterShow?.Invoke() ?? false))
        {
            beginNativeWindowDrag?.Invoke();
        }

        return true;
    }

    internal static bool TryCaptureEmptyDockPanelBounds(
        bool formLive,
        bool tabControlHandleReady,
        bool splitContainerLive,
        int dockedEditorsCount,
        Func<Rectangle> getTabControlScreenBounds,
        out Rectangle capturedDockingZone)
    {
        capturedDockingZone = Rectangle.Empty;
        if (!formLive || !tabControlHandleReady || !splitContainerLive || dockedEditorsCount != 0)
            return false;

        capturedDockingZone = getTabControlScreenBounds();
        return true;
    }

    internal static Point ComputeUndockedWindowLocation(
        Point cursorPosition,
        int editorWidth,
        int titleBarOffset = DefaultUndockTitleBarOffset) =>
        new(cursorPosition.X - (editorWidth / 2), cursorPosition.Y - titleBarOffset);

    internal static TabDragState BeginTabDrag(Point startPoint, Rectangle initialBounds) =>
        new(IsDragging: true, StartPoint: startPoint, InitialBounds: initialBounds);

    internal static TabDragState ResetTabDrag() => TabDragState.Empty;

    internal static bool EvaluateTabDragMove(
        TabDragState currentState,
        bool isLeftButtonPressed,
        Point cursorPosition,
        out TabDragState nextState,
        out Point undockStartPoint)
    {
        undockStartPoint = Point.Empty;

        if (!currentState.IsDragging)
        {
            nextState = currentState;
            return false;
        }

        if (!isLeftButtonPressed)
        {
            nextState = TabDragState.Empty;
            return false;
        }

        if (!currentState.InitialBounds.Contains(cursorPosition))
        {
            undockStartPoint = currentState.StartPoint;
            nextState = TabDragState.Empty;
            return true;
        }

        nextState = currentState;
        return false;
    }
}
