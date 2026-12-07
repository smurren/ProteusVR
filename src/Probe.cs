using System;
using System.IO;
using System.Threading;

namespace ProteusVR
{
    public static class Probe
    {
        public static void Initialize(string logPath)
        {
            File.WriteAllText(logPath, string.Format(
                "ProteusVR initialized | CLR {0} | {1}-bit | {2}{3}",
                Environment.Version,
                IntPtr.Size * 8,
                Thread.CurrentThread.GetApartmentState(),
                Environment.NewLine));
        }

        public static void TryInstallCameraDiagnostic(string gameDirectory, string logPath)
        {
            CameraDiagnostic.TryInstall(gameDirectory, logPath);
        }
    }
}
