using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Archives.Container;

public interface IArchiveContainerAdapter
{
    ArchiveContainer Load(string path, GameVersion? knownGame = null, Func<IReadOnlyList<GameVersion>, GameVersion?> resolveAmbiguousGame = null);
    ArchiveContainer Load(Stream stream, GameVersion? knownGame = null, Func<IReadOnlyList<GameVersion>, GameVersion?> resolveAmbiguousGame = null);
    ArchiveContainer Load(string path, ArchiveContainerLoadOptions options) =>
        Load(path, options?.KnownGame, options?.ResolveAmbiguousGame);
    ArchiveContainer Load(Stream stream, ArchiveContainerLoadOptions options) =>
        Load(stream, options?.KnownGame, options?.ResolveAmbiguousGame);
    ArchiveContainer LoadFromIni(string iniPath, Action<ArchiveDiagnostic> onDiagnostic = null);
    void Save(ArchiveContainer container, string path, bool includeHipb = true);
    void Save(ArchiveContainer container, Stream stream, bool includeHipb = true);
    byte[] SaveToBytes(ArchiveContainer container, bool includeHipb = true);
    void ExportToIni(ArchiveContainer container, string unpackFolder, bool multiFolder = true, bool alphabetical = true);
}
