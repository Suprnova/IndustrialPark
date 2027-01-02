using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

public static partial class EntityRenderAdapterHelpers
{
    [ThreadStatic]
    private static HashSet<uint> cachedMinfVisited;

    [ThreadStatic]
    private static HashSet<uint> cachedDriverVisited;

    internal static HashSet<uint> RentMinfVisited()
    {
        var set = cachedMinfVisited;
        if (set != null)
        {
            cachedMinfVisited = null;
            return set;
        }

        return new HashSet<uint>();
    }

    internal static void ReturnMinfVisited(HashSet<uint> set)
    {
        if (set == null)
            return;

        set.Clear();
        cachedMinfVisited = set;
    }

    internal static HashSet<uint> RentDriverVisited()
    {
        var set = cachedDriverVisited;
        if (set != null)
        {
            cachedDriverVisited = null;
            return set;
        }

        return new HashSet<uint>();
    }

    internal static void ReturnDriverVisited(HashSet<uint> set)
    {
        if (set == null)
            return;

        set.Clear();
        cachedDriverVisited = set;
    }
}
