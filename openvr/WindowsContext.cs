using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace ProteusVR.OpenVrProbe
{
    internal static class WindowsContext
    {
        private const uint QueryLimitedInformation = 0x1000, TokenQuery = 0x0008;
        private const int TokenUser = 1, TokenElevationType = 18, TokenElevation = 20,
            TokenIntegrityLevel = 25, TokenIsAppContainer = 29;
        private const string LayersKey = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";

        internal static void Report(ProbeLog log)
        {
            string user;
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                user = identity.User.Value;
                log.Write("Probe Windows identity: {0}", identity.Name);
            }
            using (Process self = Process.GetCurrentProcess())
                ReportProcess(self, user, log);
            foreach (string name in new[] { "steam", "vrserver", "vrcompositor" })
            {
                Process[] processes = Process.GetProcessesByName(name);
                if (processes.Length == 0)
                    log.Write("{0}: not running", name);
                foreach (Process process in processes)
                    using (process)
                        ReportProcess(process, user, log);
            }

            log.Write("Working directory: {0}", Environment.CurrentDirectory);
            foreach (string name in new[] { "VR_PATHREG_OVERRIDE", "VR_OVERRIDE", "VR_CONFIG_PATH", "VR_LOG_PATH",
                "SteamAppId", "SteamGameId", "SteamPath", "SteamClientLaunch", "__COMPAT_LAYER", "TERMINAL_EMULATOR" })
                log.Write("Environment {0}={1}", name, Environment.GetEnvironmentVariable(name) ?? "(unset)");

            ReportNamespace(log);
        }

        internal static void ReportNamespace(ProbeLog log)
        {
            // Wait for availability without opening a pipe instance or sending a SteamVR message.
            int error = log.Call("WaitNamedPipeW SteamVR_Namespace (1000 ms)",
                () => WaitNamedPipe(@"\\.\pipe\SteamVR_Namespace", 1000) ? 0 : Marshal.GetLastWin32Error(),
                result => result == 0 ? "instance available" : "Win32 " + result + " | " + new Win32Exception(result).Message);
            log.Write("Namespace availability snapshot: {0}", error == 0 ? "available" : "Win32 " + error);
        }

        private static void ReportProcess(Process process, string user, ProbeLog log)
        {
            try
            {
                log.Write("{0} PID={1}, session={2}", process.ProcessName, process.Id, process.SessionId);
                IntPtr handle = OpenProcess(QueryLimitedInformation, false, process.Id);
                if (handle == IntPtr.Zero)
                    throw LastError("OpenProcess");
                try
                {
                    IntPtr token;
                    if (!OpenProcessToken(handle, TokenQuery, out token))
                        throw LastError("OpenProcessToken");
                    try
                    {
                        log.Write("  Token: owner={0}, integrity={1}, elevation={2}, elevationType={3}, restricted={4}, AppContainer={5}",
                            ReadSid(token, TokenUser) == user ? "same as probe" : "different from probe",
                            ReadSid(token, TokenIntegrityLevel), ReadInteger(token, TokenElevation),
                            ReadInteger(token, TokenElevationType), IsTokenRestricted(token), ReadInteger(token, TokenIsAppContainer));
                    }
                    finally { CloseHandle(token); }

                    var image = new StringBuilder(32768);
                    int length = image.Capacity;
                    if (QueryFullProcessImageName(handle, 0, image, ref length))
                        ReportCompatibility(image.ToString(), log);
                }
                finally { CloseHandle(handle); }
            }
            catch (Exception error)
            {
                log.Write("  Process query unavailable: {0}", error.Message);
            }
        }

        private static void ReportCompatibility(string image, ProbeLog log)
        {
            foreach (RegistryHive hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
                    using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
                    using (RegistryKey layers = root.OpenSubKey(LayersKey))
                    {
                        object layer = layers == null ? null : layers.GetValue(image);
                        if (layer != null)
                            log.Write("  Compatibility layer ({0}, {1}) for {2}: {3}", hive, view, image, layer);
                    }
        }

        private static string ReadSid(IntPtr token, int kind)
        {
            int length;
            GetTokenInformation(token, kind, IntPtr.Zero, 0, out length);
            if (length <= 0)
                throw LastError("GetTokenInformation " + kind);
            IntPtr data = Marshal.AllocHGlobal(length);
            try
            {
                if (!GetTokenInformation(token, kind, data, length, out length))
                    throw LastError("GetTokenInformation " + kind);
                return new SecurityIdentifier(Marshal.ReadIntPtr(data)).Value;
            }
            finally { Marshal.FreeHGlobal(data); }
        }

        private static int ReadInteger(IntPtr token, int kind)
        {
            int value, length;
            if (!GetTokenInformationInt(token, kind, out value, sizeof(int), out length))
                throw LastError("GetTokenInformation " + kind);
            return value;
        }

        private static Win32Exception LastError(string operation)
        {
            int error = Marshal.GetLastWin32Error();
            return new Win32Exception(error, operation + " returned Win32 " + error);
        }

        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder image, ref int length);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WaitNamedPipe(string name, uint timeoutMilliseconds);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int kind, IntPtr data, int length, out int required);
        [DllImport("advapi32.dll", EntryPoint = "GetTokenInformation", SetLastError = true)]
        private static extern bool GetTokenInformationInt(IntPtr token, int kind, out int value, int length, out int required);
        [DllImport("advapi32.dll")] private static extern bool IsTokenRestricted(IntPtr token);
    }
}
