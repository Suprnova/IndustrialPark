using System;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.Other.Async;

/// <summary>
/// Narrow lifecycle contract required by update orchestration to stage, cancel, and
/// launch pending update release files without depending on the full form coordinator.
/// </summary>
public interface IPendingUpdateLifecycle
{
    bool IsShutdownRequested { get; }
    ShutdownState State { get; }
    string PendingUpdateReleasePath { get; }
    void StagePendingUpdate(string releasePath);
    void CancelPendingUpdate();
    bool TryLaunchPendingUpdate(Action<string> launchUpdater, Action<Exception> onError = null);
}
