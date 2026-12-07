using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;

namespace ProteusVR
{
    internal static class CameraDiagnostic
    {
        private const string TargetName = "TerrainRenderer.CameraStartRender";
        private static string logPath;
        private static int invocationLogged;

        internal static void TryInstall(string gameDirectory, string diagnosticLogPath)
        {
            logPath = diagnosticLogPath;
            try
            {
                Install(gameDirectory);
            }
            catch (Exception error)
            {
                WriteLog(TargetName + " hook unavailable | " + error.GetType().Name + ": " + error.Message);
                return;
            }

            WriteLog(TargetName + " hook installed.");
        }

        // Keep Harmony resolution inside the guarded call so startup can survive a missing DLL.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Install(string gameDirectory)
        {
            Assembly tianxia = Assembly.LoadFrom(Path.Combine(gameDirectory, "Tianxia.dll"));
            Type renderer = tianxia.GetType("Tianxia.Drawing.TerrainRenderer", throwOnError: true);
            MethodInfo target = renderer.GetMethod("CameraStartRender",
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                null, new[] { typeof(float) }, null);
            if (target == null || target.ReturnType != typeof(void) || target.IsGenericMethod)
                throw new MissingMethodException(renderer.FullName, "void CameraStartRender(float)");

            MethodInfo prefix = typeof(CameraDiagnostic).GetMethod("Observe",
                BindingFlags.NonPublic | BindingFlags.Static);
            new Harmony("ProteusVR.CameraDiagnostic").Patch(target, prefix: new HarmonyMethod(prefix));
        }

        private static void Observe(float __0)
        {
            if (Volatile.Read(ref invocationLogged) != 0 || Interlocked.Exchange(ref invocationLogged, 1) != 0)
                return;

            WriteLog(TargetName + " first invocation | farDist=" + __0.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void WriteLog(string message)
        {
            try
            {
                File.AppendAllText(logPath, message + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
