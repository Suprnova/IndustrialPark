using IndustrialPark.Archives;
using System;

namespace IndustrialPark.ArchiveEditors.Other;

public interface IArchiveDisposalProgress : IDisposable
{
    void Initialize(int totalSteps);
    void Show();
    void PerformStep();
    void Close();
}

public sealed class ArchiveDisposalContext
{
    public bool ShowProgressBar { get; init; }
    public int AssetCount { get; init; }
    public Func<IArchiveDisposalProgress> CreateProgress { get; init; }
    public Action<Action> SubscribeToAssetRemoved { get; init; }
    public Action BeforeDispose { get; init; }
    public Action BeginTextureUpdates { get; init; }
    public Action DisposeArchive { get; init; }
    public Action UnregisterSubscriptions { get; init; }
    public Action EndTextureUpdates { get; init; }
    public Action AfterDisposeCleanup { get; init; }
}

public interface IArchiveDisposalCoordinator
{
    void Dispose(ArchiveDisposalContext context);
}

public sealed class ArchiveDisposalCoordinator : IArchiveDisposalCoordinator
{
    public static ArchiveDisposalCoordinator Instance { get; } = new();

    public static void UnregisterArchiveSubscriptions(Archive archive)
    {
        if (archive == null)
            return;

        IArchiveHost host = archive.Host;
        if (host == null)
            return;

        try
        {
            host.Display?.UnregisterArchiveSubscriptions(archive);
        }
        finally
        {
            host.Workspace?.UnregisterArchiveSubscriptions(archive);
        }
    }

    public void Dispose(ArchiveDisposalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IArchiveDisposalProgress progress = null;
        bool textureUpdatesBegun = false;

        try
        {
            if (context.ShowProgressBar && context.CreateProgress != null)
            {
                progress = context.CreateProgress();
                if (progress != null)
                {
                    progress.Initialize(context.AssetCount);
                    progress.Show();
                    context.SubscribeToAssetRemoved?.Invoke(() => progress.PerformStep());
                }
            }

            context.BeforeDispose?.Invoke();

            if (context.BeginTextureUpdates != null)
            {
                context.BeginTextureUpdates();
                textureUpdatesBegun = true;
            }

            context.DisposeArchive?.Invoke();
        }
        finally
        {
            try
            {
                context.UnregisterSubscriptions?.Invoke();
            }
            finally
            {
                try
                {
                    if (textureUpdatesBegun)
                        context.EndTextureUpdates?.Invoke();
                }
                finally
                {
                    try
                    {
                        context.AfterDisposeCleanup?.Invoke();
                    }
                    finally
                    {
                        if (progress != null)
                        {
                            try
                            {
                                progress.Close();
                            }
                            finally
                            {
                                progress.Dispose();
                            }
                        }
                    }
                }
            }
        }
    }
}
