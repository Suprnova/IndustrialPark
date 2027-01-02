using IndustrialPark.ArchiveEditors;
using IndustrialPark.AssetEditors;
using System;
using System.Drawing;

namespace IndustrialPark.MainWindow.Other;

/// <summary>
/// Injectable host adapter decoupling <see cref="MainWindowDockingCoordinator"/> from WinForms controls and handles.
/// </summary>
internal interface IMainWindowDockHost
{
    bool IsFormLive { get; }
    bool IsFormHandleReady { get; }
    bool IsTabControlLive { get; }
    bool IsTabControlHandleReady { get; }
    bool IsLeftSplitContainerLive { get; }
    bool IsLeftPanelLive { get; }
    bool IsRightSplitContainerLive { get; }
    bool IsRightSplitContainerHandleReady { get; }

    bool IsLeftSplitContainerReadyForSave { get; }
    int LeftSplitterDistance { get; }
    bool IsRightSplitContainerReadyForSave { get; }
    int RightPanelWidth { get; }

    bool IsLeftDockPanelCollapsed { get; }
    bool IsRightDockPanelCollapsed { get; }
    void SetLeftDockPanelCollapsed(bool collapsed);
    void SetRightDockPanelCollapsed(bool collapsed);

    bool TryApplyLeftDockWidth(int desiredWidth);
    bool TryApplyRightDockWidth(int desiredWidth);

    Rectangle GetRightSplitContainerScreenBounds();
    Rectangle GetTabControlScreenBounds();

    Point CursorPosition { get; }
    bool ShowToolbar { get; }
    int DockedEditorsCount { get; }

    void SuspendTabControlLayout();
    void ResumeTabControlLayout(bool performLayout);
    bool TryFindTabIndexAt(Point clientLocation, out int index);
    void CloseDockedEditorAt(int index);

    bool TryGetDockedEditorAt(int index, out object tabToken, out object editorToken);
    void DetachEditorFromTab(int index, object tabToken, object editorToken);
    int GetEditorWidth(object editorToken);
    void ShowFloatingEditor(object editorToken, Point location);
    void RestoreUndockedEditorToTab(object tabToken, object editorToken, int index);
    void DisposeTabToken(object tabToken);
    bool IsEditorHandleReady(object editorToken);
    IntPtr GetEditorHandle(object editorToken);

    bool CanDockEditor(InternalEditor editor);
    bool TryFindTabTokenForEditor(InternalEditor editor, out object tabToken);
    void ActivateAlreadyDockedEditor(InternalEditor editor);
    object AttachEditorToNewTab(InternalEditor editor);
    void TrySelectTabToken(object tabToken);
    bool TryRemoveAndDisposeTabForEditor(InternalEditor editor);
    void EvictOverflowDockedEditors(int maxDockedEditors);
    void CloseDockedEditorsMatching(Func<InternalEditor, bool> shouldKeep);

    void UndockAllDockedArchiveEditors();
    bool TryDockTargetArchiveEditor(ArchiveEditor archiveEditor);
}
