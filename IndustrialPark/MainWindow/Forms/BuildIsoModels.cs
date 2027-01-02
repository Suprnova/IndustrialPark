using System;
using System.Collections.Generic;

namespace IndustrialPark.MainWindow.Forms
{
    public enum BuildIsoCloseAction
    {
        AllowClose,
        CancelBuildAndDeferClose,
        CancelBuildAndAllowClose,
    }

    internal sealed record BuildIsoEntry(string FullPath, string RelativePath);

    internal sealed record BuildIsoRequest(
        string RootDirectory,
        string OutputPath,
        string VolumeIdentifier,
        IReadOnlyList<BuildIsoEntry> Entries);

    internal enum BuildIsoOutcome
    {
        Succeeded,
        Canceled,
        Failed,
        Busy,
        OutputPathInUse,
    }

    internal sealed record BuildIsoResult(
        BuildIsoOutcome Outcome,
        string OutputPath,
        Exception Error = null)
    {
        public bool Succeeded => Outcome == BuildIsoOutcome.Succeeded;
    }

    internal sealed record BuildIsoOutcomeDisplay(
        string StatusText,
        bool TransientStatus,
        string DialogMessage = null,
        string DialogTitle = null);

    internal sealed class BuildIsoFileSnapshot(string name, string relativeKey, string fullPath, string extension, long length)
    {
        public string Name { get; } = name;
        public string RelativeKey { get; } = relativeKey;
        public string FullPath { get; } = fullPath;
        public string Extension { get; } = extension;
        public long Length { get; } = length;
    }

    internal sealed class BuildIsoDirectorySnapshot(
        string name,
        string relativeKey,
        IReadOnlyList<BuildIsoDirectorySnapshot> directories,
        IReadOnlyList<BuildIsoFileSnapshot> files)
    {
        public string Name { get; } = name;
        public string RelativeKey { get; } = relativeKey;
        public IReadOnlyList<BuildIsoDirectorySnapshot> Directories { get; } = directories;
        public IReadOnlyList<BuildIsoFileSnapshot> Files { get; } = files;
    }

    internal sealed class BuildIsoScanResult(
        string rootDirectory,
        BuildIsoDirectorySnapshot root,
        Dictionary<string, long> fileLengths)
    {
        public string RootDirectory { get; } = rootDirectory;
        public BuildIsoDirectorySnapshot Root { get; } = root;
        public Dictionary<string, long> FileLengths { get; } = fileLengths;
    }
}
