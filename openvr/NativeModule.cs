using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ProteusVR.OpenVrProbe
{
    internal static class NativeModule
    {
        internal static string LoadBesideExecutable(string name)
        {
            string expected = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name);
            // Restrict dependency lookup to the application's DLL directory and trusted system directories.
            IntPtr module = LoadLibraryEx(expected, IntPtr.Zero, 0x0100 | 0x1000);
            if (module == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Loading " + expected);
            IntPtr resolved = GetModuleHandle(name);
            string path = LoadedPath(name);
            if (resolved != module || !string.Equals(expected, path, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected loaded module for " + name + ": " + path);
            // Keep the handle valid for all P/Invokes through process exit.
            return path;
        }

        internal static string LoadedPath(string name)
        {
            IntPtr module = GetModuleHandle(name);
            var path = new StringBuilder(32768);
            return module != IntPtr.Zero && GetModuleFileName(module, path, path.Capacity) != 0
                ? path.ToString() : "(not loaded)";
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetModuleFileName(IntPtr module, StringBuilder path, int capacity);
    }
}
