using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Serialization;
using System;
using System.Collections.Generic;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Default <see cref="IFormatProfileSchemaProvider"/> backed by EvilHop's
/// <see cref="Serializer.Create(GameVersion, Platform)"/> and <see cref="FieldPaths"/> APIs.
/// </summary>
internal sealed class EvilHopFieldPathSchemaProvider : IFormatProfileSchemaProvider
{
    internal static EvilHopFieldPathSchemaProvider Instance { get; } = new();

    public IReadOnlyList<FormatProfile> GetCanonicalProfiles()
    {
        var canonicalProfiles = new List<FormatProfile>();
        foreach (GameVersion game in Enum.GetValues<GameVersion>())
        {
            foreach (Platform platform in Enum.GetValues<Platform>())
            {
                try
                {
                    canonicalProfiles.Add(Serializer.Create(game, platform).Profile);
                }
                catch (NotSupportedException)
                {
                }
                catch (ArgumentException)
                {
                }
            }
        }

        return canonicalProfiles;
    }

    public IReadOnlyList<Type> GetAssetClasses(FormatProfile profile) =>
        FieldPaths.ClassesOf(profile);

    public IReadOnlyList<FieldPath> GetFieldPaths(Type assetType, FormatProfile profile) =>
        FieldPaths.Of(assetType, profile);
}
