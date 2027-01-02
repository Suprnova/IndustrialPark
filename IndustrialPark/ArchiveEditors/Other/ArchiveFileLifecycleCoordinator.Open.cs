using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed partial class ArchiveFileLifecycleCoordinator
{
    private static readonly HashSet<ErrorReason> ErrorsToIgnore =
        [ErrorReason.NoError, ErrorReason.NoData, ErrorReason.SkipBuildTesting];

    public async Task<bool> OpenArchiveFlowAsync(
        Func<bool> hasUnsavedChanges,
        Func<UnsavedChangesChoice> promptUnsavedChanges,
        Func<Task<bool>> saveAsync,
        Func<string> selectFileToOpen,
        Func<IEnumerable<string>> getOpenArchiveFilePaths,
        Func<string, bool> confirmDuplicateFile,
        Func<string, Task<bool>> openFileAsync,
        Action updateFilesizeStatus)
    {
        ArgumentNullException.ThrowIfNull(selectFileToOpen);
        ArgumentNullException.ThrowIfNull(openFileAsync);

        if (!CanContinueWhenIdle(requireArchive: false))
            return false;

        if (!await ConfirmUnsavedChangesAsync(
                hasUnsavedChanges,
                promptUnsavedChanges,
                saveAsync,
                () => CanContinueWhenIdle(requireArchive: false)))
            return false;

        string fileName = selectFileToOpen();
        if (string.IsNullOrEmpty(fileName) || !CanContinueWhenIdle(requireArchive: false))
            return false;

        bool shouldOpen = ConfirmDuplicateOpenFile(
            fileName,
            getOpenArchiveFilePaths?.Invoke(),
            confirmDuplicateFile,
            () => CanContinueWhenIdle(requireArchive: false));

        if (!CanContinueWhenIdle(requireArchive: false))
            return false;

        bool opened = shouldOpen && await openFileAsync(fileName);
        if (CanContinue(requireArchive: false))
            updateFilesizeStatus?.Invoke();

        return opened;
    }

    public async Task<bool> OpenFileAsync(
        ArchiveOpenFileRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.DisposeArchive);
        ArgumentNullException.ThrowIfNull(request.OpenArchive);
        ArgumentNullException.ThrowIfNull(request.ApplyOpenResult);

        if (asyncOperationHost.IsRunning || !CanContinue(requireArchive: false))
            return false;

        request.DisposeArchive(true);
        IDisposable pauseScope = request.BeginPauseMatrixRecalculation?.Invoke();
        ArchiveOpenResult committedResult = null;

        try
        {
            string displayName = Path.GetFileName(request.FileName);
            AsyncOperationOutcome<ArchiveOpenResult> outcome = await asyncOperationHost.RunWithProgressAsync(
                "Opening " + displayName,
                (progress, ct) => Task.FromResult(request.OpenArchive(request.FileName, progress, ct)),
                cancellable: false,
                initialProgress: OperationProgress.Indeterminate($"Opening {displayName}..."),
                cancellationToken: cancellationToken);

            if (!outcome.Executed || outcome.Canceled)
            {
                ReleaseOpenResult(outcome.Result);
                return false;
            }

            if (outcome.Error != null)
            {
                ReleaseOpenResult(outcome.Result);
                if (request.ShowErrorDialog && CanContinue(requireArchive: false))
                    request.ShowOpenError?.Invoke($"There was an error opening the archive: {outcome.Error.Message}");
                return false;
            }

            if (!CanContinue(requireArchive: false))
            {
                ReleaseOpenResult(outcome.Result);
                return false;
            }

            request.ApplyOpenResult(request.FileName, outcome.Result);
            committedResult = outcome.Result;
        }
        finally
        {
            pauseScope?.Dispose();
            if (request.NotifyEditorUpdate && CanContinue(requireArchive: false))
                request.OnEditorUpdate?.Invoke(EditorUpdateKind.All);
        }

        if (committedResult != null)
        {
            Archive committedArchive = committedResult.Archive;
            if (committedResult.VersionMismatchWarning is { } mismatch &&
                request.ShowVersionMismatchWarning != null &&
                CanContinue(committedArchive))
            {
                request.ShowVersionMismatchWarning(mismatch);
            }

            string textureErrorMessage = FormatTextureDisplayErrors(committedResult.PreDecodedTextures?.Errors);
            if (textureErrorMessage != null &&
                request.ShowTextureDisplayWarning != null &&
                CanContinue(committedArchive))
            {
                request.ShowTextureDisplayWarning(textureErrorMessage);
            }
        }

        return true;
    }

    public Task<bool> OpenFileAsync(
        string fileName,
        bool notifyEditorUpdate,
        bool showErrorDialog,
        Action<bool> disposeArchive,
        Func<IDisposable> beginPauseMatrixRecalculation,
        Func<string, IProgress<OperationProgress>, CancellationToken, ArchiveOpenResult> openArchive,
        Action<string, ArchiveOpenResult> applyOpenResult,
        Action<string> showOpenError,
        Action<EditorUpdateKind> onEditorUpdate,
        Action<ArchiveVersionMismatch> showVersionMismatchWarning = null,
        Action<string> showTextureDisplayWarning = null,
        CancellationToken cancellationToken = default) =>
        OpenFileAsync(
            new ArchiveOpenFileRequest
            {
                FileName = fileName,
                NotifyEditorUpdate = notifyEditorUpdate,
                ShowErrorDialog = showErrorDialog,
                DisposeArchive = disposeArchive,
                BeginPauseMatrixRecalculation = beginPauseMatrixRecalculation,
                OpenArchive = openArchive,
                ApplyOpenResult = applyOpenResult,
                ShowOpenError = showOpenError,
                OnEditorUpdate = onEditorUpdate,
                ShowVersionMismatchWarning = showVersionMismatchWarning,
                ShowTextureDisplayWarning = showTextureDisplayWarning
            },
            cancellationToken);

    public static IReadOnlyList<AssetError> FilterSignificantOpenErrors(IEnumerable<AssetError> errors) =>
        errors?.Where(e => !ErrorsToIgnore.Contains(e.reason)).ToList() ?? [];

    public static string FormatTextureDisplayErrors(IReadOnlyList<TextureDecodeError> textureErrors)
    {
        if (textureErrors == null || textureErrors.Count == 0)
            return null;

        return textureErrors.Count == 1
            ? textureErrors[0].Message
            : $"{textureErrors.Count} texture(s) could not be added to texture display:\n{string.Join("\n", textureErrors.Select(e => e.Message))}";
    }

    private static void ReleaseOpenResult(ArchiveOpenResult result)
    {
        result?.PreDecodedTextures?.ReleaseBuffers();
        result?.Archive?.Dispose();
    }
}
