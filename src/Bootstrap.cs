using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class Bootstrap
{
    [STAThread]
    private static int Main(string[] args)
    {
        string gameDirectory = AppDomain.CurrentDomain.BaseDirectory;
        string logPath = Path.Combine(gameDirectory, "ProteusVR.log");

        try
        {
            if (args.Length == 1 && args[0] == "--address-space")
            {
                Console.WriteLine(ProteusVR.OpenVrProbe.ProcessAddressSpace.Describe());
                return 0;
            }
#if PORTABLE_RELEASE
            if (!PortableInstall.IsGameInvocation(args))
                return PortableInstall.Run(args, gameDirectory);

            args = PortableInstall.ConfigureGame(args);
            bool reportOnly = args.Length == 1 && args[0] == "--check-release-profile";
            using (PortableInstall.EnterGame(gameDirectory, reportOnly))
            {
                if (reportOnly)
                {
                    ReportReleaseProfile();
                    return 0;
                }
                RunGame(args, gameDirectory, logPath);
            }
#else
            RunGame(args, gameDirectory, logPath);
#endif
            File.AppendAllText(logPath, "Proteus entry point returned." + Environment.NewLine);
            return 0;
        }
        catch (Exception error)
        {
            var invocationError = error as TargetInvocationException;
            Exception cause = invocationError != null && invocationError.InnerException != null
                ? invocationError.InnerException
                : error;
            string message = cause.GetType().Name + ": " + cause.Message;
            Console.Error.WriteLine(message);
#if PORTABLE_RELEASE
            PortableInstall.ShowFailure(message, gameDirectory, args);
#else
            try
            {
                File.AppendAllText(logPath, message + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
#endif

            return 1;
        }
    }

#if PORTABLE_RELEASE
    private static void ReportReleaseProfile()
    {
        bool renderHook, vr, profile, desktopTitle, mute;
        float scale;
        GetGameArguments(new string[0], out renderHook, out vr, out scale, out profile, out desktopTitle, out mute);
        Console.WriteLine(FormatReleaseProfile(vr, scale, desktopTitle, profile, renderHook));
        PortableInstall.ReportSettings();
    }

    private static string FormatReleaseProfile(bool vr, float scale, bool desktopTitle, bool profile, bool renderHook)
    {
        return string.Format(CultureInfo.InvariantCulture,
            "Release profile | VR={0} | scale={1:R} | headset title={2} | profiling={3} | render diagnostic={4}",
            vr, scale, !desktopTitle, profile, renderHook);
    }
#endif

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunGame(string[] args, string gameDirectory, string logPath)
    {
        Directory.SetCurrentDirectory(gameDirectory);
        ProteusVR.Probe.Initialize(logPath);
        bool enableRenderHook, enableVr, profile, desktopTitle, mute;
        float vrScale;
        string[] gameArgs = GetGameArguments(args, out enableRenderHook, out enableVr, out vrScale, out profile, out desktopTitle, out mute);
#if PORTABLE_RELEASE
        File.AppendAllText(logPath, FormatReleaseProfile(enableVr, vrScale, desktopTitle, profile, enableRenderHook) + Environment.NewLine);
#endif
        const string audioDriver = "SDL_AUDIODRIVER";
        string previousAudioDriver = mute ? Environment.GetEnvironmentVariable(audioDriver) : null;
        try
        {
            if (mute)
            {
                // Select SDL's silent device before game or VR code initializes audio.
                Environment.SetEnvironmentVariable(audioDriver, "dummy");
                File.AppendAllText(logPath, "Game audio muted | SDL audio driver: dummy" + Environment.NewLine);
            }

            ControllerMappings.Configure(gameDirectory, logPath);
            Assembly game = Assembly.LoadFrom(Path.Combine(gameDirectory, "Proteus.exe"));
            MethodInfo entryPoint = game.EntryPoint;
            if (entryPoint == null)
                throw new InvalidOperationException("Proteus has no managed entry point.");
            if (enableRenderHook)
                ProteusVR.Probe.TryInstallCameraDiagnostic(gameDirectory, logPath);

            using (enableVr ? StartVr(gameDirectory, vrScale, profile, desktopTitle) : null)
                entryPoint.Invoke(null, new object[] { gameArgs });
        }
        finally
        {
            if (mute)
                Environment.SetEnvironmentVariable(audioDriver, previousAudioDriver);
        }
    }

    private static IDisposable StartVr(string gameDirectory, float scale, bool profile, bool desktopTitle)
    {
        string path = Path.Combine(gameDirectory, "ProteusVR.VR.dll");
        if (!File.Exists(path))
            throw new FileNotFoundException("VR build missing. Build with .\\build.ps1 -VR and deploy the VR files.", path);
        MethodInfo start = Assembly.LoadFrom(path).GetType("ProteusVR.GameVr", true).GetMethod("Start");
        bool enableMotion = true;
#if PORTABLE_RELEASE
        enableMotion = PortableInstall.MotionAvailable;
#endif
        return (IDisposable)start.Invoke(null, new object[] { scale, profile, desktopTitle, enableMotion });
    }

    private static string[] GetGameArguments(string[] args, out bool enableRenderHook, out bool enableVr, out float vrScale,
        out bool profile, out bool desktopTitle, out bool mute)
    {
#if PORTABLE_RELEASE
        enableRenderHook = false;
        enableVr = true;
        vrScale = 1f;
#else
        enableRenderHook = true;
        enableVr = false;
        vrScale = 0.5f;
#endif
        profile = false;
        desktopTitle = false;
        mute = false;
        bool hasTitleOption = false;
        bool hasVrScale = false;
        var gameArgs = new List<string>(args.Length + 1);
        bool useGameDisplaySetting = false;
        bool hasWindowArgument = false;
        bool hasExplicitWindowFlag = false;

        foreach (string arg in args)
        {
            if (arg == "--mute")
            {
                mute = true;
                continue;
            }
            if (arg == "--vr")
            {
                enableVr = true;
                continue;
            }
            if (arg == "--vr-profile")
            {
                profile = true;
                continue;
            }
            if (arg == "--vr-title" || arg == "--vr-desktop-title")
            {
                desktopTitle = arg == "--vr-desktop-title";
                hasTitleOption = true;
                continue;
            }

            const string scalePrefix = "--vr-scale=";
            if (arg == "--vr-scale")
                throw new ArgumentException("Use --vr-scale=<value> with --vr.");
            if (arg.StartsWith(scalePrefix, StringComparison.Ordinal))
            {
                if (!float.TryParse(arg.Substring(scalePrefix.Length), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out vrScale) || !(vrScale >= 0.25f && vrScale <= 1.15f))
                    throw new ArgumentException("--vr-scale must be between 0.25 and 1.15.");
                hasVrScale = true;
                continue;
            }

            if (arg == "--no-render-hook")
            {
                enableRenderHook = false;
                continue;
            }

            if (arg == "--no-default-window")
            {
                useGameDisplaySetting = true;
                continue;
            }

            // Proteus lowercases each argument and looks for the substring "window".
            string lowerArg = arg.ToLower();
            if (lowerArg == "-window")
            {
                if (hasExplicitWindowFlag)
                    continue;

                hasExplicitWindowFlag = true;
            }

            hasWindowArgument |= lowerArg.Contains("window");
            gameArgs.Add(arg);
        }

        if (!useGameDisplaySetting && !hasWindowArgument)
            gameArgs.Add("-window");

        if ((hasVrScale || profile || hasTitleOption) && !enableVr)
            throw new ArgumentException("VR scale, profiling and title options require --vr.");
        return gameArgs.ToArray();
    }
}
