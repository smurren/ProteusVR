using System;
using System.IO;
using System.Reflection;
using System.Threading;

internal static class StandIn
{
    private static void Main(string[] args)
    {
        string path = Path.GetDirectoryName(typeof(StandIn).Assembly.Location);
        if (Directory.GetCurrentDirectory() != path ||
            Environment.Version.Major != 4 ||
            IntPtr.Size != 4 ||
            Thread.CurrentThread.GetApartmentState() != ApartmentState.STA ||
            Assembly.GetEntryAssembly().GetName().Name != "ProteusVR" ||
            !File.ReadAllText("ProteusVR.log").Contains("32-bit | STA"))
            throw new InvalidOperationException("Bootstrap smoke test failed.");

        if (Array.IndexOf(args, "--throw") >= 0)
            throw new InvalidOperationException("Intentional smoke test failure.");

        if (Array.IndexOf(args, "--render") >= 0)
        {
            Type renderer = Assembly.LoadFrom(Path.Combine(path, "Tianxia.dll"))
                .GetType("Tianxia.Drawing.TerrainRenderer", throwOnError: true);
            object instance = Activator.CreateInstance(renderer);
            MethodInfo render = renderer.GetMethod("CameraStartRender");
            render.Invoke(instance, new object[] { 4.5f });
            render.Invoke(instance, new object[] { 10f });
            if (!Equals(renderer.GetField("Total").GetValue(instance), 14.5f))
                throw new InvalidOperationException("Original render method did not run twice.");
        }

        File.WriteAllLines("forwarded-args.txt", args);
    }
}
