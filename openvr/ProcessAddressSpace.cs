using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;

namespace ProteusVR.OpenVrProbe
{
    internal static class ProcessAddressSpace
    {
        private const uint Commit = 0x1000, Reserve = 0x2000, Free = 0x10000;

        internal static string Describe()
        {
            if (IntPtr.Size != 4)
                throw new InvalidOperationException("The address-space diagnostic expects Win32.");
            SystemInfo system;
            GetSystemInfo(out system);
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            var counters = new ProcessCounters { Size = (uint)Marshal.SizeOf(typeof(ProcessCounters)) };
            if (!GlobalMemoryStatusEx(ref status) || !GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.Size))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            // Represent addresses and range ends without sign extension or wrap at 0xFFFFFFFF.
            ulong minimum = system.MinimumAddress, end = (ulong)system.MaximumAddress + 1;
            ulong reserved = 0, committed = 0, free = 0;
            var largest = new Region[3];
            for (ulong cursor = minimum; cursor < end;)
            {
                Region region;
                var address = new IntPtr(unchecked((int)cursor));
                if (VirtualQuery(address, out region, new UIntPtr(28)).ToUInt32() != 28)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "VirtualQuery at 0x" + cursor.ToString("X8"));
                ulong next = Math.Min(end, (ulong)region.Address + region.Size);
                if (region.Address > cursor || next <= cursor)
                    throw new InvalidOperationException("VirtualQuery did not return a range covering the cursor.");
                uint bytes = (uint)(next - cursor);
                switch (region.State)
                {
                    case Commit: committed += bytes; break;
                    case Reserve: reserved += bytes; break;
                    case Free:
                        free += bytes;
                        region.Address = (uint)cursor;
                        region.Size = bytes;
                        for (int i = 0; i < largest.Length; i++)
                        {
                            if (region.Size <= largest[i].Size)
                                continue;
                            Region displaced = largest[i];
                            largest[i] = region;
                            region = displaced;
                        }
                        break;
                    default: throw new InvalidOperationException("Unexpected VirtualQuery state " + region.State);
                }
                cursor = next;
            }

            return string.Format(CultureInfo.InvariantCulture,
                "x86 VA range=0x{0:X8}–0x{1:X8} | total={2:F1} MiB occupied={3:F1} committed={4:F1} reserved={5:F1} free={6:F1} | OS total={7:F1} available={8:F1} MiB | private={9:F1} MiB | largest free={10}, {11}, {12}",
                minimum, system.MaximumAddress, MiB(end - minimum), MiB(committed + reserved), MiB(committed), MiB(reserved),
                MiB(free), MiB(status.TotalVirtual), MiB(status.AvailableVirtual), MiB(counters.PrivateUsage),
                FormatRegion(largest[0]), FormatRegion(largest[1]), FormatRegion(largest[2]));
        }

        internal static string DescribeOrError()
        {
            try { return Describe(); }
            catch (Win32Exception error) { return "Address-space query failed: " + error.Message; }
            catch (InvalidOperationException error) { return "Address-space query failed: " + error.Message; }
        }

        private static double MiB(ulong bytes) { return bytes / 1048576.0; }
        private static string FormatRegion(Region region)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:F1} MiB at 0x{1:X8}", MiB(region.Size), region.Address);
        }

        // Win32 layouts. The 32-bit fields preserve pointer and SIZE_T bits above 2 GiB.
        [StructLayout(LayoutKind.Sequential)]
        private struct SystemInfo
        {
            internal uint Architecture, PageSize, MinimumAddress, MaximumAddress, ActiveMask,
                ProcessorCount, ProcessorType, AllocationGranularity, ProcessorLevelAndRevision;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Region
        {
            internal uint Address, AllocationBase, AllocationProtect, Size, State, Protect, Type;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            internal uint Length, Load;
            internal ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile,
                TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessCounters
        {
            internal uint Size, PageFaults, PeakWorkingSet, WorkingSet, PeakPagedPool, PagedPool,
                PeakNonPagedPool, NonPagedPool, PagefileUsage, PeakPagefileUsage, PrivateUsage;
        }

        [DllImport("kernel32.dll")] private static extern void GetSystemInfo(out SystemInfo info);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("psapi.dll", SetLastError = true)] private static extern bool GetProcessMemoryInfo(IntPtr process, ref ProcessCounters counters, uint size);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern UIntPtr VirtualQuery(IntPtr address, out Region info, UIntPtr size);
    }
}
