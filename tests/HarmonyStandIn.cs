using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;

internal static class HarmonyStandIn
{
    private static int originalCalls;
    private static int prefixCalls;
    private static float observedFarDist;

    [STAThread]
    private static void Main()
    {
        if (Environment.Version.Major != 4 || IntPtr.Size != 4 ||
            Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("Expected an x86 CLR 4 STA process.");

        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        MethodInfo original = typeof(HarmonyStandIn).GetMethod("Render", flags);
        MethodInfo prefix = typeof(HarmonyStandIn).GetMethod("Observe", flags);
        var harmony = new Harmony("ProteusVR.HarmonySmoke");

        if (Render(1) != 3 || prefixCalls != 0)
            throw new InvalidOperationException("Unexpected baseline behavior.");

        harmony.Patch(original, prefix: new HarmonyMethod(prefix));
        if (Render(4.5f) != 6.5f || originalCalls != 2 || prefixCalls != 1 || observedFarDist != 4.5f)
            throw new InvalidOperationException("Patch did not preserve the original call and return value.");

        harmony.Unpatch(original, HarmonyPatchType.Prefix, harmony.Id);
        if (Render(8) != 10 || originalCalls != 3 || prefixCalls != 1)
            throw new InvalidOperationException("Unpatch did not restore the baseline.");

        Console.WriteLine("Harmony {0} patch and unpatch passed | CLR {1} | {2}-bit | STA",
            typeof(Harmony).Assembly.GetName().Version, Environment.Version, IntPtr.Size * 8);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float Render(float farDist)
    {
        originalCalls++;
        return farDist + 2;
    }

    private static void Observe(float __0)
    {
        prefixCalls++;
        observedFarDist = __0;
    }
}
