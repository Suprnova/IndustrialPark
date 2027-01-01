using EvilHop.Serialization;
using System;
using System.Collections.Concurrent;

namespace IndustrialPark.Archives;

/// <summary>
/// Thread-safe cache for immutable EvilHop <see cref="Serializer"/> and default
/// <see cref="FormatProfile"/> instances.
/// </summary>
internal static class EvilHopSerializerCache
{
    private static readonly ConcurrentDictionary<FormatProfile, Serializer> SerializersByProfile = new();
    private static readonly ConcurrentDictionary<(GameVersion Game, Platform Platform), FormatProfile> DefaultProfilesByTarget = new();

    internal static Serializer GetSerializer(FormatProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return SerializersByProfile.GetOrAdd(profile, static p => Serializer.Create(p));
    }

    internal static FormatProfile GetDefaultProfile(GameVersion game, Platform platform) =>
        DefaultProfilesByTarget.GetOrAdd((game, platform), static key =>
        {
            var serializer = Serializer.Create(key.Game, key.Platform);
            var profile = serializer.Profile;
            SerializersByProfile.TryAdd(profile, serializer);
            return profile;
        });

    internal static FormatProfile ResolveProfile(FormatProfile formatProfile, GameVersion game, Platform platform)
    {
        if (formatProfile != null && formatProfile.Game == game)
            return formatProfile.Platform == platform
                ? formatProfile
                : formatProfile with { Platform = platform };

        return GetDefaultProfile(game, platform);
    }
}
