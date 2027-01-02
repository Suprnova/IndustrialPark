using System;
using System.Diagnostics;
using System.IO;

namespace IndustrialPark.MainWindow.Forms
{
    internal sealed record Pcsx2LaunchResult(bool Succeeded, string ErrorMessage = null);

    internal static class Pcsx2LaunchHelper
    {
        public static bool TryCreateStartInfo(
            string pcsx2Path,
            string isoPath,
            string arguments,
            out ProcessStartInfo startInfo,
            out string errorMessage,
            Func<string, bool> fileExists = null)
        {
            startInfo = null;
            errorMessage = null;

            Func<string, bool> existsPredicate = fileExists ?? File.Exists;
            if (string.IsNullOrEmpty(pcsx2Path) || !existsPredicate(pcsx2Path))
            {
                errorMessage = "Invalid PCSX2 path";
                return false;
            }

            startInfo = new ProcessStartInfo()
            {
                FileName = pcsx2Path,
                Arguments = $"\"{isoPath}\" {arguments}",
                UseShellExecute = false,
                RedirectStandardOutput = false,
                RedirectStandardError = false,
                CreateNoWindow = true,
            };
            return true;
        }

        public static Pcsx2LaunchResult Launch(
            string pcsx2Path,
            string isoPath,
            string arguments,
            Func<string, bool> fileExists = null,
            Action<ProcessStartInfo> processStarter = null)
        {
            if (!TryCreateStartInfo(pcsx2Path, isoPath, arguments, out ProcessStartInfo startInfo, out string errorMessage, fileExists))
                return new Pcsx2LaunchResult(false, errorMessage);

            try
            {
                (processStarter ?? StartProcess)(startInfo);
                return new Pcsx2LaunchResult(true);
            }
            catch (Exception ex)
            {
                return new Pcsx2LaunchResult(false, $"Failed to start PCSX2: {ex.Message}");
            }
        }

        private static void StartProcess(ProcessStartInfo startInfo)
        {
            using Process process = new Process() { StartInfo = startInfo };
            process.Start();
        }
    }
}
