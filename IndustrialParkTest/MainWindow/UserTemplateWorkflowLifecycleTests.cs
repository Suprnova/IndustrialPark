using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class UserTemplateWorkflowLifecycleTests
{
    private sealed class StubWindow(IntPtr handle) : IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

    #region UserTemplateStore CRUD & failure paths

    [Fact]
    public void UserTemplateStore_CrudAndFailurePaths_HandleMissingFilesCollisionsAndInvalidInputs()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_store_lifecycle_{Guid.NewGuid():N}");
        string templatesDir = Path.Combine(tempRoot, "UserTemplates");

        try
        {
            Assert.False(UserTemplateStore.TryEnsureTemplatesDirectory(null).Success);
            Assert.False(UserTemplateStore.TryEnsureTemplatesDirectory("   ").Success);
            Assert.True(UserTemplateStore.TryListTemplateNames("   ").Success);
            Assert.Empty(UserTemplateStore.TryListTemplateNames("   ").Value);

            var ensureList = UserTemplateStore.EnsureAndListTemplateNames(templatesDir);
            Assert.True(ensureList.Success, ensureList.ErrorMessage);
            Assert.True(Directory.Exists(templatesDir));
            Assert.Empty(ensureList.Value);

            Assert.False(UserTemplateStore.TryWriteTemplateText(templatesDir, "   ", "[]").Success);
            Assert.False(UserTemplateStore.TryReadTemplateText(templatesDir, "").Success);
            Assert.False(UserTemplateStore.TryDeleteTemplate(templatesDir, null).Success);
            Assert.False(UserTemplateStore.TryRenameTemplate(templatesDir, "A", "").Success);

            Assert.True(UserTemplateStore.TryWriteTemplateText(templatesDir, "Alpha", "[{\"a\":1}]").Success);
            var readAlpha = UserTemplateStore.TryReadTemplateText(templatesDir, "Alpha");
            Assert.True(readAlpha.Success);
            Assert.Equal("[{\"a\":1}]", readAlpha.Value);

            Assert.True(UserTemplateStore.TryWriteTemplateText(templatesDir, "Beta", "[{\"b\":2}]").Success);
            var collision = UserTemplateStore.TryRenameTemplate(templatesDir, "Alpha", "Beta");
            Assert.False(collision.Success);
            Assert.Contains("already exists", collision.ErrorMessage, StringComparison.OrdinalIgnoreCase);

            var missingRename = UserTemplateStore.TryRenameTemplate(templatesDir, "Missing", "Gamma");
            Assert.False(missingRename.Success);
            Assert.Contains("not found", missingRename.ErrorMessage, StringComparison.OrdinalIgnoreCase);

            Assert.True(UserTemplateStore.TryRenameTemplate(templatesDir, "Alpha", "Gamma").Success);
            Assert.False(File.Exists(Path.Combine(templatesDir, "Alpha")));
            Assert.True(File.Exists(Path.Combine(templatesDir, "Gamma")));

            // Deleting a missing template is a safe no-op.
            Assert.True(UserTemplateStore.TryDeleteTemplate(templatesDir, "NeverExisted").Success);
            Assert.True(UserTemplateStore.TryDeleteTemplate(templatesDir, "Beta").Success);
            Assert.False(File.Exists(Path.Combine(templatesDir, "Beta")));

            // File colliding with directory path fails EnsureAndListTemplateNames cleanly.
            string filePath = Path.Combine(tempRoot, "not_a_directory");
            File.WriteAllText(filePath, "blocker");
            var ensureCollision = UserTemplateStore.EnsureAndListTemplateNames(filePath);
            Assert.False(ensureCollision.Success);
            Assert.False(string.IsNullOrWhiteSpace(ensureCollision.ErrorMessage));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void UserTemplateStore_TrySaveClipboardTemplate_SeparatesValidationAndWritePaths()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_store_paste_{Guid.NewGuid():N}");
        string templatesDir = Path.Combine(tempRoot, "UserTemplates");

        try
        {
            var invalid = UserTemplateStore.TrySaveClipboardTemplate(templatesDir, "not json");
            Assert.False(invalid.Success);
            Assert.True(invalid.IsValidationError);
            Assert.Contains("Are you sure you have assets copied?", invalid.ErrorMessage, StringComparison.Ordinal);

            const string validJson = "[{\"AHDR\":{\"assetType\":\"SIMP\",\"assetName\":\"CRATE_01\",\"data\":\"AQID\"}}]";
            var saved = UserTemplateStore.TrySaveClipboardTemplate(templatesDir, validJson);
            Assert.True(saved.Success, saved.ErrorMessage);
            Assert.False(saved.IsValidationError);

            var readBack = UserTemplateStore.TryReadTemplateText(templatesDir, "[SimpleObject][CRATE_01]");
            Assert.True(readBack.Success, readBack.ErrorMessage);
            Assert.Equal(validJson, readBack.Value);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void UserTemplateStore_TryCopyTemplateText_HandlesClipboardExceptions()
    {
        string captured = null;
        Assert.True(UserTemplateStore.TryCopyTemplateText("payload", s => captured = s, out string error));
        Assert.Equal("payload", captured);
        Assert.Null(error);

        Assert.False(UserTemplateStore.TryCopyTemplateText(string.Empty, _ => throw new InvalidOperationException(), out error));
        Assert.Null(error);

        Assert.False(UserTemplateStore.TryCopyTemplateText("payload", _ => throw new ExternalException("Busy"), out error));
        Assert.Equal("Busy", error);

        Assert.False(UserTemplateStore.TryCopyTemplateText("payload", _ => throw new ThreadStateException("No STA"), out error));
        Assert.Equal("No STA", error);
    }

    #endregion

    #region UserTemplateClipboardParser parity with PR #518 Utf8JsonReader

    [Fact]
    public void UserTemplateClipboardParser_MatchesNewtonsoftBuildTemplateFileName_AndHandlesEdgeCases()
    {
        var items = new List<AssetClipboard>
        {
            new(new AssetRecord("BOX_01", AssetType.SimpleObject, AssetFlags.SourceFile, new byte[1024], GameVersion.BFBB, Platform.GameCube), null, 0x1003FFFF, GameVersion.BFBB),
            new(new AssetRecord("TRIG:02/A", AssetType.Trigger, AssetFlags.SourceFile, new byte[2048], GameVersion.BFBB, Platform.GameCube), null, 0x1003FFFF, GameVersion.BFBB)
        };

        string json = JsonConvert.SerializeObject(items, Formatting.None);
        string expected = UserTemplateClipboardParser.BuildTemplateFileName(items);

        Assert.True(UserTemplateClipboardParser.TryExtractTemplateFileNameFromJson(json, out string actual, out string error), error);
        Assert.Equal(expected, actual);

        // Non-string scalar assetName tokens (number, bool, null) and comments/trailing commas/escaped AHDR.
        const string edgeJson = "/* c */ [{\"ahdr\":{\"assetType\":\"SIMP\",\"assetName\":42,}},{\"\\u0041HDR\":{\"assetType\":\"TRIG\",\"assetName\":true}},{\"AHDR\":{\"assetType\":\"MRKR\",\"assetName\":false}},{\"AHDR\":{\"assetType\":\"PLAT\",\"assetName\":null}}]";
        Assert.True(UserTemplateClipboardParser.TryExtractTemplateFileNameFromJson(edgeJson, out string edgeName, out string edgeError), edgeError);
        Assert.Equal("[SimpleObject][42][Trigger][True][Marker][False][Platform][]", edgeName);

        // Object/array assetName is rejected cleanly.
        const string badAssetName = "[{\"AHDR\":{\"assetType\":\"SIMP\",\"assetName\":{\"nested\":1}}}]";
        Assert.False(UserTemplateClipboardParser.TryExtractTemplateFileNameFromJson(badAssetName, out string badName, out string badError));
        Assert.Equal(string.Empty, badName);
        Assert.Contains("Invalid assetName", badError, StringComparison.Ordinal);

        // Trailing content after root null is rejected cleanly.
        Assert.False(UserTemplateClipboardParser.TryExtractTemplateFileNameFromJson("null extra", out _, out string trailingNullError));
        Assert.Contains("Are you sure you have assets copied?", trailingNullError, StringComparison.Ordinal);
    }

    #endregion

    #region ExclusiveAsyncActionGate re-entrancy & exception capture

    [Fact]
    public async Task ExclusiveAsyncActionGate_RejectsOverlappingCallsAndCapturesUnexpectedExceptions()
    {
        bool disposed = false;
        var gate = new ExclusiveAsyncActionGate(
            isShutdownRequested: () => disposed,
            isClosingOrSaving: () => false,
            getShutdownToken: () => CancellationToken.None);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<WorkspaceActionStatus> first = gate.RunGuardedAsync(async _ =>
        {
            started.TrySetResult();
            await release.Task;
        }, isUiDisposed: () => disposed);

        await started.Task;
        Assert.True(gate.IsRunning);

        // Overlapping call is rejected while busy.
        WorkspaceActionStatus overlapping = await gate.RunGuardedAsync(_ => Task.CompletedTask, isUiDisposed: () => disposed);
        Assert.Equal(WorkspaceActionStatus.RejectedBusy, overlapping);

        release.SetResult();
        Assert.Equal(WorkspaceActionStatus.Completed, await first);
        Assert.False(gate.IsRunning);

        // Unexpected exceptions are captured and never escape.
        Exception captured = null;
        WorkspaceActionStatus failed = await gate.RunGuardedAsync(
            _ => throw new InvalidOperationException("boom"),
            isUiDisposed: () => disposed,
            onError: ex => captured = ex);
        Assert.Equal(WorkspaceActionStatus.Failed, failed);
        Assert.IsType<InvalidOperationException>(captured);
        Assert.False(gate.IsRunning);

        // Cancellation and disposal exceptions are suppressed without invoking onError.
        captured = null;
        Assert.Equal(
            WorkspaceActionStatus.Canceled,
            await gate.RunGuardedAsync(_ => throw new OperationCanceledException(), isUiDisposed: () => disposed, onError: ex => captured = ex));
        Assert.Null(captured);

        Assert.Equal(
            WorkspaceActionStatus.Disposed,
            await gate.RunGuardedAsync(_ => throw new ObjectDisposedException("form"), isUiDisposed: () => disposed, onError: ex => captured = ex));
        Assert.Null(captured);

        // Once disposed, calls are rejected immediately and onError is never invoked.
        disposed = true;
        Assert.Equal(
            WorkspaceActionStatus.RejectedShuttingDown,
            await gate.RunGuardedAsync(_ => Task.CompletedTask, isUiDisposed: () => disposed, onError: ex => captured = ex));
        Assert.Null(captured);
    }

    #endregion

    #region Alert ownership and hidden-form suppression

    [Theory]
    [InlineData(false, false, true, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, true, false, false)]
    public void CanShowUserAlert_RequiresLiveAndVisibleForm(bool isDisposed, bool disposing, bool visible, bool expected)
    {
        Assert.Equal(expected, UserTemplateManager.CanShowUserAlert(isDisposed, disposing, visible));
    }

    [Fact]
    public void TryShowUserAlert_PassesExplicitOwnerWhenVisibleAndSuppressesWhenHiddenOrDisposed()
    {
        var templateWindow = new StubWindow(new IntPtr(1001));
        var activeWindow = new StubWindow(new IntPtr(2002));
        var mainWindow = new StubWindow(new IntPtr(3003));
        var calls = new List<(IWin32Window Owner, string Text, string Caption, MessageBoxButtons? Buttons, MessageBoxIcon? Icon)>();

        using (IndustrialPark.Other.MessageBox.OverrideForTesting(
            (resolvedOwner, text, caption, buttons, icon, _) =>
            {
                calls.Add((resolvedOwner, text, caption, buttons, icon));
                return DialogResult.OK;
            },
            preferred => ModalOwnerResolver.Resolve(preferred, () => activeWindow, () => mainWindow)))
        {
            // Hidden form (HideOnUserClose => true after closing) suppresses alerts completely.
            Assert.False(UserTemplateManager.TryShowUserAlert(
                templateWindow, isDisposed: false, disposing: false, visible: false,
                text: "Hidden alert", caption: "Error", buttons: MessageBoxButtons.OK, icon: MessageBoxIcon.Error));
            Assert.Empty(calls);

            // Disposed or disposing form suppresses alerts completely.
            Assert.False(UserTemplateManager.TryShowUserAlert(
                templateWindow, isDisposed: true, disposing: false, visible: true, text: "Disposed alert"));
            Assert.False(UserTemplateManager.TryShowUserAlert(
                templateWindow, isDisposed: false, disposing: true, visible: true, text: "Disposing alert"));
            Assert.Empty(calls);

            // Visible live form shows alert with explicit owner taking precedence over active/main window.
            Assert.True(UserTemplateManager.TryShowUserAlert(
                templateWindow, isDisposed: false, disposing: false, visible: true,
                text: "Copy failed", caption: "Error", buttons: MessageBoxButtons.OK, icon: MessageBoxIcon.Error));
            Assert.True(UserTemplateManager.TryShowUserAlert(
                templateWindow, isDisposed: false, disposing: false, visible: true,
                text: "Validation failed"));

            Assert.Equal(2, calls.Count);
            Assert.Same(templateWindow, calls[0].Owner);
            Assert.Equal(("Copy failed", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                (calls[0].Text, calls[0].Caption, calls[0].Buttons, calls[0].Icon));
            Assert.Same(templateWindow, calls[1].Owner);
            Assert.Equal(("Validation failed", (string)null, (MessageBoxButtons?)null, (MessageBoxIcon?)null),
                (calls[1].Text, calls[1].Caption, calls[1].Buttons, calls[1].Icon));
        }
    }

    #endregion

    #region MainForm guarded template refresh

    [Fact]
    public async Task MainForm_RunGuardedTemplateRefreshAsync_ObservesExceptionsAndRespectsDisposal()
    {
        bool disposed = false;
        int runs = 0;

        Assert.True(await MainForm.RunGuardedTemplateRefreshAsync(
            () => { runs++; return Task.CompletedTask; },
            () => disposed));
        Assert.Equal(1, runs);

        Exception captured = null;
        Assert.False(await MainForm.RunGuardedTemplateRefreshAsync(
            () => throw new InvalidOperationException("refresh failed"),
            () => disposed,
            ex => captured = ex));
        Assert.IsType<InvalidOperationException>(captured);

        captured = null;
        Assert.False(await MainForm.RunGuardedTemplateRefreshAsync(
            () => throw new OperationCanceledException(),
            () => disposed,
            ex => captured = ex));
        Assert.Null(captured);

        Assert.False(await MainForm.RunGuardedTemplateRefreshAsync(
            () => throw new ObjectDisposedException("combo"),
            () => disposed,
            ex => captured = ex));
        Assert.Null(captured);

        disposed = true;
        Assert.False(await MainForm.RunGuardedTemplateRefreshAsync(
            () => { runs++; return Task.CompletedTask; },
            () => disposed,
            ex => captured = ex));
        Assert.Equal(1, runs);
        Assert.Null(captured);
    }

    #endregion

    #region User template selection reconciliation across refreshes

    [Fact]
    public void ReconcileUserTemplateSelection_PreservesActiveUserTemplateAndRestoresMovedIndex()
    {
        string[] refreshedNames = ["Alpha", "AlphaInserted", "Beta", "Gamma"];

        UserTemplateSelectionState reconciled = MainFormWorkspaceCoordinator.ReconcileUserTemplateSelection(
            refreshedNames,
            AssetTemplate.User_Template,
            "Beta",
            "Template: Beta (User)");

        Assert.Equal(2, reconciled.SelectedIndex);
        Assert.Equal(AssetTemplate.User_Template, reconciled.CurrentAssetTemplate);
        Assert.Equal("Beta", reconciled.CurrentUserTemplate);
        Assert.Equal("Template: Beta (User)", reconciled.StatusLabelText);
    }

    [Fact]
    public void ReconcileUserTemplateSelection_ResetsStaleStateWhenActiveTemplateDeletedOrRenamed()
    {
        string[] afterDelete = ["Alpha", "Gamma"];
        UserTemplateSelectionState deletedState = MainFormWorkspaceCoordinator.ReconcileUserTemplateSelection(
            afterDelete,
            AssetTemplate.User_Template,
            "Beta",
            "Template: Beta (User)");

        Assert.Equal(-1, deletedState.SelectedIndex);
        Assert.Equal(AssetTemplate.Null, deletedState.CurrentAssetTemplate);
        Assert.Equal(string.Empty, deletedState.CurrentUserTemplate);
        Assert.Equal("Template: None", deletedState.StatusLabelText);

        string[] afterRename = ["Alpha", "BetaRenamed", "Gamma"];
        UserTemplateSelectionState renamedState = MainFormWorkspaceCoordinator.ReconcileUserTemplateSelection(
            afterRename,
            AssetTemplate.User_Template,
            "Beta",
            "Template: Beta (User)");

        Assert.Equal(-1, renamedState.SelectedIndex);
        Assert.Equal(AssetTemplate.Null, renamedState.CurrentAssetTemplate);
        Assert.Equal(string.Empty, renamedState.CurrentUserTemplate);
        Assert.Equal("Template: None", renamedState.StatusLabelText);
    }

    [Fact]
    public void ReconcileUserTemplateSelection_ResetsActiveUserTemplateWhenListIsNullOrEmpty()
    {
        UserTemplateSelectionState nullListState = MainFormWorkspaceCoordinator.ReconcileUserTemplateSelection(
            null,
            AssetTemplate.User_Template,
            "Beta",
            "Template: Beta (User)");

        Assert.Equal(-1, nullListState.SelectedIndex);
        Assert.Equal(AssetTemplate.Null, nullListState.CurrentAssetTemplate);
        Assert.Equal(string.Empty, nullListState.CurrentUserTemplate);
        Assert.Equal("Template: None", nullListState.StatusLabelText);

        UserTemplateSelectionState emptyListState = MainFormWorkspaceCoordinator.ReconcileUserTemplateSelection(
            Array.Empty<string>(),
            AssetTemplate.User_Template,
            "Beta",
            "Template: Beta (User)");

        Assert.Equal(-1, emptyListState.SelectedIndex);
        Assert.Equal(AssetTemplate.Null, emptyListState.CurrentAssetTemplate);
        Assert.Equal(string.Empty, emptyListState.CurrentUserTemplate);
        Assert.Equal("Template: None", emptyListState.StatusLabelText);

        UserTemplateSelectionState emptyActiveNameState = MainFormWorkspaceCoordinator.ReconcileUserTemplateSelection(
            ["Alpha", "Beta"],
            AssetTemplate.User_Template,
            string.Empty,
            "Template:  (User)");

        Assert.Equal(-1, emptyActiveNameState.SelectedIndex);
        Assert.Equal(AssetTemplate.Null, emptyActiveNameState.CurrentAssetTemplate);
        Assert.Equal(string.Empty, emptyActiveNameState.CurrentUserTemplate);
        Assert.Equal("Template: None", emptyActiveNameState.StatusLabelText);
    }

    [Fact]
    public void ReconcileUserTemplateSelection_PreservesBuiltInAndNullTemplatesWithoutSelectingComboItem()
    {
        string[] refreshedNames = ["Alpha", "Beta"];

        UserTemplateSelectionState builtInState = MainFormWorkspaceCoordinator.ReconcileUserTemplateSelection(
            refreshedNames,
            AssetTemplate.Boulder,
            "Alpha",
            "Template: Boulder");

        Assert.Equal(-1, builtInState.SelectedIndex);
        Assert.Equal(AssetTemplate.Boulder, builtInState.CurrentAssetTemplate);
        Assert.Equal("Alpha", builtInState.CurrentUserTemplate);
        Assert.Equal("Template: Boulder", builtInState.StatusLabelText);

        UserTemplateSelectionState nullTemplateState = MainFormWorkspaceCoordinator.ReconcileUserTemplateSelection(
            refreshedNames,
            AssetTemplate.Null,
            "Alpha",
            "Template: None");

        Assert.Equal(-1, nullTemplateState.SelectedIndex);
        Assert.Equal(AssetTemplate.Null, nullTemplateState.CurrentAssetTemplate);
        Assert.Equal("Alpha", nullTemplateState.CurrentUserTemplate);
        Assert.Equal("Template: None", nullTemplateState.StatusLabelText);
    }

    [Fact]
    public void ReconcileUserTemplateSelection_PreservesAdjacentTemplateCyclingAfterRefresh()
    {
        string[] refreshedNames = ["Alpha", "Alpha2", "Beta", "Gamma"];

        UserTemplateSelectionState reconciled = MainFormWorkspaceCoordinator.ReconcileUserTemplateSelection(
            refreshedNames,
            AssetTemplate.User_Template,
            "Beta",
            "Template: Beta (User)");

        Assert.Equal(2, reconciled.SelectedIndex);

        int previousIndex = MainFormWorkspaceCoordinator.GetPreviousTemplateIndex(
            reconciled.SelectedIndex,
            refreshedNames.Length);
        int nextIndex = MainFormWorkspaceCoordinator.GetNextTemplateIndex(
            reconciled.SelectedIndex,
            refreshedNames.Length);

        Assert.Equal(1, previousIndex);
        Assert.Equal("Alpha2", refreshedNames[previousIndex]);
        Assert.Equal(3, nextIndex);
        Assert.Equal("Gamma", refreshedNames[nextIndex]);
    }

    #endregion
}
