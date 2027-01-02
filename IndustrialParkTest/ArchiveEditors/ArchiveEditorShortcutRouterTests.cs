using IndustrialPark.ArchiveEditors;
using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class ArchiveEditorShortcutRouterTests
{
    [Theory]
    [InlineData(Keys.Y, Keys.Control, ArchiveEditorShortcutAction.Redo)]
    [InlineData(Keys.Z, Keys.Control | Keys.Shift, ArchiveEditorShortcutAction.Redo)]
    [InlineData(Keys.Z, Keys.Control, ArchiveEditorShortcutAction.Undo)]
    [InlineData(Keys.N, Keys.Control, ArchiveEditorShortcutAction.NewArchive)]
    [InlineData(Keys.O, Keys.Control, ArchiveEditorShortcutAction.OpenArchive)]
    [InlineData(Keys.W, Keys.Control, ArchiveEditorShortcutAction.CloseArchive)]
    [InlineData(Keys.Delete, Keys.None, ArchiveEditorShortcutAction.RemoveSelectedAssets)]
    [InlineData(Keys.S, Keys.Control, ArchiveEditorShortcutAction.SaveArchive)]
    [InlineData(Keys.I, Keys.Control, ArchiveEditorShortcutAction.ImportAsset)]
    [InlineData(Keys.D, Keys.Control, ArchiveEditorShortcutAction.DuplicateSelectedAssets)]
    [InlineData(Keys.C, Keys.Control, ArchiveEditorShortcutAction.CopySelectedAssets)]
    [InlineData(Keys.V, Keys.Control, ArchiveEditorShortcutAction.PasteAssets)]
    [InlineData(Keys.G, Keys.Control, ArchiveEditorShortcutAction.OpenInternalEditors)]
    [InlineData(Keys.H, Keys.Control, ArchiveEditorShortcutAction.EditHeader)]
    [InlineData(Keys.A, Keys.Control, ArchiveEditorShortcutAction.SelectAllAssets)]
    [InlineData(Keys.F, Keys.Control, ArchiveEditorShortcutAction.FocusFindAsset)]
    public void Resolve_MapsAllSupportedShortcuts_WhenArchiveIsLoaded(
        Keys keyCode,
        Keys modifiers,
        ArchiveEditorShortcutAction expected)
    {
        ArchiveEditorShortcutAction actual = ArchiveEditorShortcutRouter.Resolve(
            keyCode,
            modifiers,
            hasArchive: true,
            isSearchBoxFocused: false,
            isHandled: false);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(Keys.Y, Keys.Control, ArchiveEditorShortcutAction.Redo)]
    [InlineData(Keys.Z, Keys.Control | Keys.Shift, ArchiveEditorShortcutAction.Redo)]
    [InlineData(Keys.Z, Keys.Control, ArchiveEditorShortcutAction.Undo)]
    [InlineData(Keys.N, Keys.Control, ArchiveEditorShortcutAction.NewArchive)]
    [InlineData(Keys.O, Keys.Control, ArchiveEditorShortcutAction.OpenArchive)]
    [InlineData(Keys.W, Keys.Control, ArchiveEditorShortcutAction.CloseArchive)]
    public void Resolve_AllowsGlobalShortcuts_WhenArchiveIsNull(
        Keys keyCode,
        Keys modifiers,
        ArchiveEditorShortcutAction expected)
    {
        ArchiveEditorShortcutAction actual = ArchiveEditorShortcutRouter.Resolve(
            keyCode,
            modifiers,
            hasArchive: false,
            isSearchBoxFocused: false,
            isHandled: false);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(Keys.Delete, Keys.None)]
    [InlineData(Keys.S, Keys.Control)]
    [InlineData(Keys.I, Keys.Control)]
    [InlineData(Keys.D, Keys.Control)]
    [InlineData(Keys.C, Keys.Control)]
    [InlineData(Keys.V, Keys.Control)]
    [InlineData(Keys.G, Keys.Control)]
    [InlineData(Keys.H, Keys.Control)]
    [InlineData(Keys.A, Keys.Control)]
    [InlineData(Keys.F, Keys.Control)]
    public void Resolve_GatesArchiveDependentShortcuts_WhenArchiveIsNull(Keys keyCode, Keys modifiers)
    {
        ArchiveEditorShortcutAction actual = ArchiveEditorShortcutRouter.Resolve(
            keyCode,
            modifiers,
            hasArchive: false,
            isSearchBoxFocused: false,
            isHandled: false);

        Assert.Equal(ArchiveEditorShortcutAction.None, actual);
    }

    [Theory]
    [InlineData(Keys.Z, Keys.Control | Keys.Alt)]
    [InlineData(Keys.Z, Keys.Control | Keys.Shift | Keys.Alt)]
    [InlineData(Keys.Y, Keys.Control | Keys.Shift)]
    [InlineData(Keys.Y, Keys.Control | Keys.Alt)]
    [InlineData(Keys.S, Keys.Control | Keys.Shift)]
    [InlineData(Keys.S, Keys.Control | Keys.Alt)]
    [InlineData(Keys.C, Keys.Control | Keys.Shift)]
    [InlineData(Keys.C, Keys.Control | Keys.Alt)]
    [InlineData(Keys.V, Keys.Control | Keys.Shift)]
    [InlineData(Keys.Delete, Keys.Control)]
    [InlineData(Keys.Delete, Keys.Shift)]
    [InlineData(Keys.Delete, Keys.Alt)]
    [InlineData(Keys.F, Keys.Alt)]
    [InlineData(Keys.ControlKey, Keys.Control)]
    [InlineData(Keys.ShiftKey, Keys.Shift)]
    [InlineData(Keys.Menu, Keys.Alt)]
    [InlineData(Keys.Z, Keys.None)]
    [InlineData(Keys.S, Keys.None)]
    public void Resolve_RejectsExtraOrMismatchedModifiers(Keys keyCode, Keys modifiers)
    {
        ArchiveEditorShortcutAction actual = ArchiveEditorShortcutRouter.Resolve(
            keyCode,
            modifiers,
            hasArchive: true,
            isSearchBoxFocused: false,
            isHandled: false);

        Assert.Equal(ArchiveEditorShortcutAction.None, actual);
    }

    [Fact]
    public void Resolve_IsStatelessAcrossKeyRolloverSequences()
    {
        // Rapid Ctrl+Z -> Ctrl+C -> Ctrl+V -> Ctrl+Shift+Z sequence without intervening key-ups.
        Assert.Equal(
            ArchiveEditorShortcutAction.Undo,
            ArchiveEditorShortcutRouter.Resolve(Keys.Z, Keys.Control, hasArchive: true, isSearchBoxFocused: false, isHandled: false));
        Assert.Equal(
            ArchiveEditorShortcutAction.CopySelectedAssets,
            ArchiveEditorShortcutRouter.Resolve(Keys.C, Keys.Control, hasArchive: true, isSearchBoxFocused: false, isHandled: false));
        Assert.Equal(
            ArchiveEditorShortcutAction.PasteAssets,
            ArchiveEditorShortcutRouter.Resolve(Keys.V, Keys.Control, hasArchive: true, isSearchBoxFocused: false, isHandled: false));
        Assert.Equal(
            ArchiveEditorShortcutAction.Redo,
            ArchiveEditorShortcutRouter.Resolve(Keys.Z, Keys.Control | Keys.Shift, hasArchive: true, isSearchBoxFocused: false, isHandled: false));
    }

    [Theory]
    [InlineData(Keys.Z, Keys.Control)]
    [InlineData(Keys.Z, Keys.Control | Keys.Shift)]
    [InlineData(Keys.Delete, Keys.None)]
    [InlineData(Keys.S, Keys.Control)]
    [InlineData(Keys.C, Keys.Control)]
    [InlineData(Keys.V, Keys.Control)]
    [InlineData(Keys.A, Keys.Control)]
    [InlineData(Keys.F, Keys.Control)]
    public void Resolve_ReturnsNone_WhenSearchBoxIsFocusedOrEventAlreadyHandled(Keys keyCode, Keys modifiers)
    {
        Assert.Equal(
            ArchiveEditorShortcutAction.None,
            ArchiveEditorShortcutRouter.Resolve(keyCode, modifiers, hasArchive: true, isSearchBoxFocused: true, isHandled: false));

        Assert.Equal(
            ArchiveEditorShortcutAction.None,
            ArchiveEditorShortcutRouter.Resolve(keyCode, modifiers, hasArchive: true, isSearchBoxFocused: false, isHandled: true));
    }

    [Theory]
    [InlineData(Keys.None, true)]
    [InlineData(Keys.Alt, true)]
    [InlineData(Keys.Control, false)]
    [InlineData(Keys.Shift, false)]
    [InlineData(Keys.Control | Keys.Shift, false)]
    [InlineData(Keys.Control | Keys.Alt, false)]
    [InlineData(Keys.Shift | Keys.Alt, false)]
    public void ShouldClearOtherEditorsOnSelection_EvaluatesLiveModifiers(Keys liveModifiers, bool expected)
    {
        Assert.Equal(expected, ArchiveEditorShortcutRouter.ShouldClearOtherEditorsOnSelection(liveModifiers));
    }

    [Theory]
    [InlineData(Keys.None, false, "Copy")]
    [InlineData(Keys.Control, false, "Copy")]
    [InlineData(Keys.Alt, false, "Copy")]
    [InlineData(Keys.Shift, true, "Copy + H.")]
    [InlineData(Keys.Control | Keys.Shift, true, "Copy + H.")]
    [InlineData(Keys.Shift | Keys.Alt, true, "Copy + H.")]
    public void CopyHelpers_EvaluateLiveShiftState(Keys liveModifiers, bool expectedCopyHeaders, string expectedButtonText)
    {
        Assert.Equal(expectedCopyHeaders, ArchiveEditorShortcutRouter.ShouldCopyHeaders(liveModifiers));
        Assert.Equal(expectedButtonText, ArchiveEditorShortcutRouter.FormatCopyButtonText(liveModifiers));
    }

    [Fact]
    public async Task ExecuteGuardedSaveAsync_SkipsSave_WhenAsyncGuardBlocks()
    {
        bool saveInvoked = false;
        Exception loggedError = null;

        bool result = await ArchiveEditorShortcutRouter.ExecuteGuardedSaveAsync(
            canContinue: () => ArchiveEditorAsyncGuard.CanContinue(
                isDisposed: false,
                disposing: false,
                isClosing: true,
                requireArchive: true,
                archive: new object()),
            isIoRunning: () => false,
            saveAsync: () =>
            {
                saveInvoked = true;
                return Task.FromResult(true);
            },
            onError: ex => loggedError = ex);

        Assert.False(result);
        Assert.False(saveInvoked);
        Assert.Null(loggedError);
    }

    [Fact]
    public async Task ExecuteGuardedSaveAsync_SkipsSave_WhenIoIsRunning()
    {
        bool saveInvoked = false;

        bool result = await ArchiveEditorShortcutRouter.ExecuteGuardedSaveAsync(
            canContinue: () => ArchiveEditorAsyncGuard.CanContinue(
                isDisposed: false,
                disposing: false,
                isClosing: false,
                requireArchive: true,
                archive: new object()),
            isIoRunning: () => true,
            saveAsync: () =>
            {
                saveInvoked = true;
                return Task.FromResult(true);
            });

        Assert.False(result);
        Assert.False(saveInvoked);
    }

    [Fact]
    public async Task ExecuteGuardedSaveAsync_InvokesSave_WhenGuardsPass()
    {
        bool saveInvoked = false;

        bool result = await ArchiveEditorShortcutRouter.ExecuteGuardedSaveAsync(
            canContinue: () => ArchiveEditorAsyncGuard.CanContinue(
                isDisposed: false,
                disposing: false,
                isClosing: false,
                requireArchive: true,
                archive: new object()),
            isIoRunning: () => false,
            saveAsync: async () =>
            {
                await Task.Yield();
                saveInvoked = true;
                return true;
            });

        Assert.True(result);
        Assert.True(saveInvoked);
    }

    [Fact]
    public async Task ExecuteGuardedSaveAsync_CatchesAndLogsUnexpectedSaveExceptions()
    {
        var expected = new InvalidOperationException("Disk write failed");
        Exception loggedError = null;

        bool result = await ArchiveEditorShortcutRouter.ExecuteGuardedSaveAsync(
            canContinue: () => true,
            isIoRunning: () => false,
            saveAsync: async () =>
            {
                await Task.Yield();
                throw expected;
            },
            onError: ex => loggedError = ex);

        Assert.False(result);
        Assert.Same(expected, loggedError);
    }

    [Fact]
    public async Task ExecuteGuardedSaveAsync_SkipsSaveAs_WhenArchiveIsNull()
    {
        bool saveAsInvoked = false;
        Exception loggedError = null;

        bool result = await ArchiveEditorShortcutRouter.ExecuteGuardedSaveAsync(
            canContinue: () => ArchiveEditorAsyncGuard.CanContinue(
                isDisposed: false,
                disposing: false,
                isClosing: false,
                requireArchive: true,
                archive: null),
            isIoRunning: () => false,
            saveAsync: () =>
            {
                saveAsInvoked = true;
                return Task.FromResult(true);
            },
            onError: ex => loggedError = ex);

        Assert.False(result);
        Assert.False(saveAsInvoked);
        Assert.Null(loggedError);
    }

    [Fact]
    public async Task ExecuteGuardedSaveAsync_CatchesSaveAsException_AndReportsViaOnError()
    {
        var expected = new UnauthorizedAccessException("Access to path denied.");
        Exception loggedError = null;

        bool result = await ArchiveEditorShortcutRouter.ExecuteGuardedSaveAsync(
            canContinue: () => ArchiveEditorAsyncGuard.CanContinue(
                isDisposed: false,
                disposing: false,
                isClosing: false,
                requireArchive: true,
                archive: new object()),
            isIoRunning: () => false,
            saveAsync: async () =>
            {
                await Task.Yield();
                throw expected;
            },
            onError: ex => loggedError = ex);

        Assert.False(result);
        Assert.Same(expected, loggedError);
    }
}
