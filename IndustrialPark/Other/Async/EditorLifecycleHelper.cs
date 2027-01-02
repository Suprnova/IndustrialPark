using System;
using System.Collections.Generic;

namespace IndustrialPark.Other.Async;

public sealed class EditorLifecycleHelper : IDisposable
{
    private readonly List<AsyncProgressCoordinator> coordinators = new();
    private readonly List<AsyncOperationRunner> runners = new();
    private readonly List<IDisposable> ownedResources = new();
    private readonly List<Action> confirmedCloseCallbacks = new();

    public bool IsClosed { get; private set; }

    public AsyncProgressCoordinator Track(AsyncProgressCoordinator coordinator)
    {
        if (coordinator == null)
            return null;

        if (IsClosed)
        {
            coordinator.Cancel();
            coordinator.Dispose();
            return coordinator;
        }

        coordinators.Add(coordinator);
        return coordinator;
    }

    public AsyncOperationRunner Track(AsyncOperationRunner runner)
    {
        if (runner == null)
            return null;

        if (IsClosed)
        {
            runner.Cancel();
            runner.Dispose();
            return runner;
        }

        runners.Add(runner);
        return runner;
    }

    public T Track<T>(T resource) where T : IDisposable
    {
        if (resource == null)
            return default;

        if (resource is AsyncProgressCoordinator coordinator)
        {
            Track(coordinator);
            return resource;
        }

        if (resource is AsyncOperationRunner runner)
        {
            Track(runner);
            return resource;
        }

        if (IsClosed)
        {
            resource.Dispose();
            return resource;
        }

        ownedResources.Add(resource);
        return resource;
    }

    public void OnConfirmedClose(Action callback)
    {
        if (callback == null)
            return;

        if (IsClosed)
        {
            callback();
            return;
        }

        confirmedCloseCallbacks.Add(callback);
    }

    public void CancelActiveOperations()
    {
        if (IsClosed)
            return;

        foreach (var coordinator in coordinators)
            coordinator.Cancel();

        foreach (var runner in runners)
            runner.Cancel();
    }

    public bool CompleteClose(bool cancelled)
    {
        if (cancelled || IsClosed)
            return false;

        IsClosed = true;

        foreach (var callback in confirmedCloseCallbacks)
            callback();
        confirmedCloseCallbacks.Clear();

        foreach (var coordinator in coordinators)
        {
            coordinator.Cancel();
            coordinator.Dispose();
        }
        coordinators.Clear();

        foreach (var runner in runners)
        {
            runner.Cancel();
            runner.Dispose();
        }
        runners.Clear();

        foreach (var resource in ownedResources)
            resource.Dispose();
        ownedResources.Clear();

        return true;
    }

    public void Dispose()
    {
        CompleteClose(cancelled: false);
    }
}
