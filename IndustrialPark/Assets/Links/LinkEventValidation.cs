using System;
using System.Collections.Generic;

namespace IndustrialPark.Assets;

public static class LinkEventValidation
{
    public static bool TryGetEventCount(GameVersion? game, out int eventCount)
    {
        eventCount = 0;
        if (!game.HasValue)
            return false;

        try
        {
            int count = GameEvents.CountOf(game.Value);
            if (count <= 0)
                return false;

            eventCount = count;
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    public static bool IsValidEventId(GameVersion game, long eventId) =>
        TryGetEventCount(game, out int eventCount) && IsValidEventId(eventId, eventCount);

    public static bool IsValidEventId(long eventId, int eventCount) =>
        eventId >= 1 && eventId < eventCount;

    public static void VerifyReceiveEvent(GameVersion? game, long eventId, List<string> result)
    {
        if (result == null || !TryGetEventCount(game, out int eventCount))
            return;

        if (!IsValidEventId(eventId, eventCount))
            result.Add("Link receives event of unknown type: " + eventId.ToString());
    }

    public static void VerifySendEvent(GameVersion? game, long eventId, List<string> result)
    {
        if (result == null || !TryGetEventCount(game, out int eventCount))
            return;

        if (!IsValidEventId(eventId, eventCount))
            result.Add("Link sends event of unknown type: " + eventId.ToString());
    }
}
