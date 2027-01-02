using Ps2IsoTools.UDF;
using System;
using System.Collections.Concurrent;

namespace IndustrialPark.MainWindow.Forms
{
    internal interface IUdfIsoBuilder
    {
        string VolumeIdentifier { get; set; }
        void AddDirectory(string path);
        void AddFile(string path, string sourcePath);
        void Build(string outputPath);
    }

    internal sealed class Ps2UdfIsoBuilder : IUdfIsoBuilder
    {
        private readonly UdfBuilder inner = new();

        public string VolumeIdentifier
        {
            get => inner.VolumeIdentifier;
            set => inner.VolumeIdentifier = value;
        }

        public void AddDirectory(string path) => inner.AddDirectory(path);

        public void AddFile(string path, string sourcePath) => inner.AddFile(path, sourcePath);

        public void Build(string outputPath) => inner.Build(outputPath);
    }

    internal sealed class ActiveIsoOutputRegistry
    {
        public static ActiveIsoOutputRegistry Shared { get; } = new();

        private readonly ConcurrentDictionary<string, byte> activePaths = new(StringComparer.OrdinalIgnoreCase);

        public bool TryAcquire(string outputPath, out string normalizedPath)
        {
            normalizedPath = NormalizePath(outputPath);
            if (string.IsNullOrEmpty(normalizedPath))
                return false;

            return activePaths.TryAdd(normalizedPath, 0);
        }

        public void Release(string normalizedPath)
        {
            if (string.IsNullOrEmpty(normalizedPath))
                return;

            activePaths.TryRemove(normalizedPath, out _);
        }

        public bool IsActive(string outputPath)
        {
            string normalized = NormalizePath(outputPath);
            return !string.IsNullOrEmpty(normalized) && activePaths.ContainsKey(normalized);
        }

        internal static string NormalizePath(string path)
        {
            return BuildIsoRequestBuilder.TryNormalizePath(path, out string normalizedPath, out _)
                ? normalizedPath
                : string.Empty;
        }
    }
}
