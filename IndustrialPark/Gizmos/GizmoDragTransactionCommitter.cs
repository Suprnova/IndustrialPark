using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;

namespace IndustrialPark.Gizmos;

internal static class GizmoDragTransactionCommitter
{
    internal static void CommitMovedHosts(
        Func<IEnumerable<IArchiveSession>> getArchiveSessions,
        IReadOnlyList<AssetHost> movedHosts,
        Action onCommitted,
        Action onFinally)
    {
        List<IArchiveSession> affectedArchives = null;
        int beganCount = 0;
        Exception primaryException = null;
        List<Exception> exceptions = null;

        try
        {
            affectedArchives = CollectAffectedArchives(getArchiveSessions?.Invoke(), movedHosts);

            for (int i = 0; i < affectedArchives.Count; i++)
            {
                affectedArchives[i].BeginTransaction();
                beganCount++;
            }

            if (movedHosts != null && movedHosts.Count > 0)
            {
                for (int i = 0; i < affectedArchives.Count; i++)
                    affectedArchives[i].CommitAssetPropertyChanges(movedHosts, false);

                onCommitted?.Invoke();
            }
        }
        catch (Exception ex)
        {
            primaryException = ex;
        }
        finally
        {
            onFinally?.Invoke();

            for (int i = 0; i < beganCount; i++)
            {
                try
                {
                    affectedArchives[i].EndTransaction();
                }
                catch (Exception endEx)
                {
                    if (primaryException == null && exceptions == null)
                    {
                        primaryException = endEx;
                    }
                    else
                    {
                        exceptions ??= [primaryException];
                        exceptions.Add(endEx);
                    }
                }
            }
        }

        if (exceptions != null)
            throw new AggregateException(exceptions);

        if (primaryException != null)
            ExceptionDispatchInfo.Capture(primaryException).Throw();
    }

    internal static List<IArchiveSession> CollectAffectedArchives(
        IEnumerable<IArchiveSession> sessions,
        IReadOnlyList<AssetHost> movedHosts)
    {
        if (sessions == null)
            return [];

        var affectedArchives = new List<IArchiveSession>();
        var visitedSessions = new HashSet<IArchiveSession>(ReferenceEqualityComparer.Instance);
        bool hasMovedHosts = movedHosts != null && movedHosts.Count > 0;

        foreach (var session in sessions)
        {
            if (session == null || !visitedSessions.Add(session))
                continue;

            if (session.HasSelectedAssets || (hasMovedHosts && ContainsAnyMovedHost(session, movedHosts)))
                affectedArchives.Add(session);
        }

        return affectedArchives;
    }

    private static bool ContainsAnyMovedHost(IArchiveSession session, IReadOnlyList<AssetHost> movedHosts)
    {
        for (int i = 0; i < movedHosts.Count; i++)
        {
            var host = movedHosts[i];
            if (host != null && session.ContainsAsset(host.AssetID))
                return true;
        }

        return false;
    }
}
