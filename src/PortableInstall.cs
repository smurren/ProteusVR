using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

internal static class PortableInstall
{
    private const string ChildArgument = "--portable-game";
    private const string GameFolder = "Game";
    private const string WorkFolder = ".proteusvr-preparing";
    private const string WorkMarker = ".proteusvr-work";
    private const string ReadyMarker = ".proteusvr-ready";
    private const string StockBuild = "26897856";
    private const long StockBytes = 96681952;
    private static readonly string[] RuntimeFiles = {
        "ProteusVR.exe", "ProteusVR.Mod.dll", "ProteusVR.VR.dll", "0Harmony.dll", "openvr_api.dll", "LICENSE-OpenVR.txt"
    };
    private static readonly string[] MotionFiles = {
        "actions.json", "bindings_playstation_vr2_sense.json", "bindings_oculus_touch.json", "bindings_frame_controller.json",
        "bindings_knuckles.json", "bindings_vive_controller.json", "bindings_vive_cosmos_controller.json",
        "bindings_holographic_controller.json", "bindings_pico_controller.json", "bindings_vive_focus3_controller.json"
    };
    internal static bool MotionAvailable { get; private set; }
    private static readonly string[] AcceptedSwitches = {
        "PROTEUSVR_SHARP_VEGETATION", "PROTEUSVR_REUSE_PACKED_TILE_BATCHES", "PROTEUSVR_CURRENT_BODY_YAW",
        "PROTEUSVR_FAST_TILE_BILLBOARDS", "PROTEUSVR_VEGETATION_TILE_CATALOG"
    };
    private static string setupLog;

    internal static bool IsGameInvocation(string[] args)
    {
        return args.Length != 0 && args[0] == ChildArgument;
    }

    internal static string[] ConfigureGame(string[] args)
    {
        Environment.SetEnvironmentVariable("PROTEUSVR_MSAA", "4");
        foreach (string name in AcceptedSwitches) Environment.SetEnvironmentVariable(name, "1");
        foreach (string name in new[] {
            "PROTEUSVR_CANOPY_PITCH_STRENGTH", "PROTEUSVR_CANOPY_VIRTUAL_CENTER_STRENGTH",
            "PROTEUSVR_REUSE_VEGETATION", "PROTEUSVR_REUSE_TILE_BATCHES", "PROTEUSVR_TRACE_STALLS"
        }) Environment.SetEnvironmentVariable(name, null);
        var forwarded = new string[args.Length - 1];
        Array.Copy(args, 1, forwarded, 0, forwarded.Length);
        return forwarded;
    }

    internal static void ReportSettings()
    {
        Console.WriteLine("SteamVR motion payload verified=" + MotionAvailable);
        Console.WriteLine("PROTEUSVR_MSAA=" + Environment.GetEnvironmentVariable("PROTEUSVR_MSAA"));
        foreach (string name in AcceptedSwitches)
            Console.WriteLine(name + "=" + Environment.GetEnvironmentVariable(name));
    }

    internal static int Run(string[] args, string directory)
    {
        string root = Normalize(directory);
        CheckPortableRoot(root);
        string source = null;
        bool prepareOnly = false;
        var gameplay = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--prepare-only") prepareOnly = true;
            else if (args[i] == "--game-dir")
            {
                if (source != null || ++i == args.Length || string.IsNullOrWhiteSpace(args[i]))
                    throw new ArgumentException("Use --game-dir \"<Steam Proteus folder>\" once.");
                source = args[i];
            }
            else gameplay.Add(args[i]);
        }

        string target = Path.Combine(root, GameFolder);
        using (new InstallLock(root, "setup", "ProteusVR setup is already running in this folder."))
        {
            CreateSetupLog(root);
            var stock = ReadStockManifest();
            var runtime = ReadPackageManifest(root);
            string stamp = BuildStamp(runtime);
            // Keep the release stamp independent of optional input availability.
            // Never copy unverified defaults or pass a damaged set to SteamVR.
            string problem = CheckMotion(runtime, root, PlainPathExists(target) ? target : null);
            if (problem != null)
            {
                Log("SteamVR motion input unavailable. Extract a fresh ZIP. " + problem);
                runtime.RemoveAll(file => Array.IndexOf(MotionFiles, file.Name) >= 0);
            }
            foreach (ExpectedFile file in runtime) file.Verify(root);

            if (PlainPathExists(target))
            {
                RequireReady(target, stamp);
                foreach (ExpectedFile file in stock) file.Verify(target);
                foreach (ExpectedFile file in runtime) file.Verify(target);
                Log("Reusing verified game copy: " + target);
            }
            else
            {
                string work = Path.Combine(root, WorkFolder);
                RemoveInterruptedCopy(work);
                CheckFreeSpace(root, runtime);
                PrepareFromSteam(root, source, stock, runtime, stamp, work, target);
            }
        }

        if (prepareOnly) return 0;
        bool checkProfile = gameplay.Count == 1 && gameplay[0] == "--check-release-profile";
        gameplay.Insert(0, ChildArgument);
        var launch = new ProcessStartInfo(Path.Combine(target, "ProteusVR.exe")) {
            WorkingDirectory = target,
            Arguments = JoinArguments(gameplay),
            UseShellExecute = false
        };
        try
        {
            using (Process child = Process.Start(launch))
            {
                if (!checkProfile) return 0;
                child.WaitForExit();
                return child.ExitCode;
            }
        }
        catch (Win32Exception error)
        {
            throw new IOException("Could not start the prepared game. Re-extract the ZIP to a writable folder and check the Windows error: " + error.Message, error);
        }
    }

    internal static IDisposable EnterGame(string directory, bool reportOnly)
    {
        string game = Normalize(directory);
        string root = Path.GetDirectoryName(game);
        if (!string.Equals(Path.GetFileName(game), GameFolder, StringComparison.OrdinalIgnoreCase) ||
            root == null || !PlainPathExists(Path.Combine(game, ReadyMarker)))
            throw new InvalidOperationException("Start ProteusVR.exe from the folder where you extracted the ZIP.");
        CheckPortableRoot(root);
        var run = new InstallLock(root, "game", "ProteusVR is already running from this folder. Close it before launching again.");
        try
        {
            var runtime = ReadPackageManifest(root);
            RequireReady(game, BuildStamp(runtime));
            MotionAvailable = CheckMotion(runtime, root, game) == null;
            ReadStockManifest().Find(file => file.Name == "Proteus.exe").Verify(game);
            if (reportOnly) return run;
            // Unlink old logs inside the private directory before the renderer creates them again.
            foreach (string name in new[] { "ProteusVR.log", "ProteusVR-VR.log" })
            {
                string path = Path.Combine(game, name);
                if (PlainPathExists(path)) File.Delete(path);
            }
            return run;
        }
        catch { run.Dispose(); throw; }
    }

    private static void PrepareFromSteam(string root, string source, List<ExpectedFile> stock, List<ExpectedFile> runtime,
        string stamp, string work, string target)
    {
        if (source == null)
        {
            List<string> paths = SteamLibraries.FindProteus(Log);
            if (paths.Count == 1)
            {
                try
                {
                    Prepare(root, paths[0], stock, runtime, stamp, work, target);
                    return;
                }
                catch (UnsupportedGameException error)
                {
                    Log(error.Message);
                    Console.Error.WriteLine(error.Message);
                }
            }
            else if (paths.Count > 1)
                Console.Error.WriteLine("Multiple Steam Proteus installations were found:\n" + string.Join("\n", paths));

            Console.WriteLine("In Steam, open Proteus > Manage > Browse local files. Paste that folder path and press Enter.");
            source = Console.ReadLine();
            if (string.IsNullOrWhiteSpace(source))
                throw new InvalidOperationException("Proteus was not found automatically. Install or verify it in Steam, then run ProteusVR.exe --game-dir \"<Steam Proteus folder>\".");
            source = source.Trim().Trim('"');
        }
        Prepare(root, source, stock, runtime, stamp, work, target);
    }

    private static void Prepare(string root, string source, List<ExpectedFile> stock, List<ExpectedFile> runtime,
        string stamp, string work, string target)
    {
        source = Normalize(source);
        if (Within(root, source) || Within(source, root))
            throw new InvalidOperationException("Extract ProteusVR to a separate writable folder outside the original Proteus installation.");
        if (!PlainPathExists(source) || !Directory.Exists(source))
            throw new UnsupportedGameException("Proteus folder is missing: " + source);
        stock.Find(file => file.Name == "Proteus.exe").Verify(source, true);

        Log("Preparing game from: " + source);
        Console.WriteLine("Preparing your private Proteus copy...");
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, WorkMarker), "ProteusVR preparation");
        try
        {
            foreach (ExpectedFile file in stock) file.CopyAndVerify(source, work, true);
            foreach (ExpectedFile file in runtime) file.CopyAndVerify(root, work, false);
            File.WriteAllText(Path.Combine(work, ReadyMarker), stamp);
            Directory.Move(work, target);
            Log("Prepared and verified game copy: " + target);
        }
        catch (IOException error)
        {
            if ((error.HResult & 0xffff) == 112 || (error.HResult & 0xffff) == 39)
                throw new IOException("Not enough free disk space to prepare ProteusVR. Free at least 110 MiB and try again.", error);
            throw;
        }
        finally
        {
            if (Directory.Exists(work)) RemoveInterruptedCopy(work);
        }
    }

    private static void CheckFreeSpace(string root, List<ExpectedFile> runtime)
    {
        long size = StockBytes + 1048576;
        foreach (ExpectedFile file in runtime) size += new FileInfo(Path.Combine(root, file.Name)).Length;
        if (new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace < size)
            throw new IOException("Not enough free disk space to prepare ProteusVR. Free at least 110 MiB in the extracted drive and try again.");
    }

    private static void RemoveInterruptedCopy(string work)
    {
        if (!PlainPathExists(work)) return;
        string marker = Path.Combine(work, WorkMarker);
        if (Directory.Exists(work))
        {
            using (var contents = Directory.EnumerateFileSystemEntries(work).GetEnumerator())
                if (!contents.MoveNext()) { Directory.Delete(work); return; }
        }
        if (!Directory.Exists(work) || !PlainPathExists(marker) || File.ReadAllText(marker) != "ProteusVR preparation")
            throw new IOException("Setup cannot identify this folder as its temporary copy: " + work +
                ". Move it aside or extract a fresh ZIP to a new folder.");
        CheckPlainTree(work);
        Directory.Delete(work, true);
        Log("Removed interrupted temporary copy: " + work);
    }

    private static void CheckPlainTree(string directory)
    {
        foreach (string child in Directory.EnumerateFileSystemEntries(directory))
        {
            FileAttributes attributes = File.GetAttributes(child);
            RejectReparse(child, attributes);
            if ((attributes & FileAttributes.Directory) != 0) CheckPlainTree(child);
        }
    }

    private static void RequireReady(string target, string stamp)
    {
        string marker = Path.Combine(target, ReadyMarker);
        if (!Directory.Exists(target) || !PlainPathExists(marker) || File.ReadAllText(marker) != stamp)
            throw new IOException("The Game folder is incomplete or belongs to another release. Move it aside or extract a fresh ZIP to a new folder: " + target);
    }

    private static void CheckPortableRoot(string root)
    {
        if (!PlainPathExists(root) || !Directory.Exists(root))
            throw new IOException("Extract the ZIP to an existing writable folder.");
        foreach (string part in root.Split(Path.DirectorySeparatorChar))
            if (string.Equals(part, "steamapps", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Extract ProteusVR outside Steam's steamapps folders.");
        if (File.Exists(Path.Combine(root, "Proteus.exe")))
            throw new InvalidOperationException("Extract ProteusVR into its own folder, away from the original game.");
    }

    private static bool PlainPathExists(string path)
    {
        string parent = Path.GetDirectoryName(path);
        if (parent != null && !PlainPathExists(parent)) return false;
        try
        {
            RejectReparse(path, File.GetAttributes(path));
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static void RejectReparse(string path, FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Choose a local folder without a junction, symbolic link or other reparse point: " + path);
    }

    private static string Normalize(string path)
    {
        string full = Path.GetFullPath(path);
        string drive = Path.GetPathRoot(full);
        if (drive == null || drive.Length != 3 || full.Length <= drive.Length)
            throw new ArgumentException("Choose a folder on a local Windows drive, below the drive root.");
        return full.TrimEnd(Path.DirectorySeparatorChar);
    }

    private static bool Within(string path, string root)
    {
        return string.Equals(path, root, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static List<ExpectedFile> ReadStockManifest()
    {
        using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("SupportedProteus"))
        using (var reader = new StreamReader(resource))
            return ReadManifest(reader);
    }

    private static List<ExpectedFile> ReadPackageManifest(string root)
    {
        string path = Path.Combine(root, "SHA256SUMS.txt");
        if (!PlainPathExists(path)) throw new IOException("Extract all files from the ZIP. SHA256SUMS.txt is missing.");
        using (var reader = File.OpenText(path))
        {
            List<ExpectedFile> entries = ReadManifest(reader);
            var runtime = new List<ExpectedFile>();
            foreach (string name in RuntimeFiles.Concat(MotionFiles))
            {
                ExpectedFile file = entries.Find(entry => entry.Name == name);
                if (file == null) throw new IOException("Re-extract the ZIP. Missing package checksum for " + name);
                runtime.Add(file);
            }
            return runtime;
        }
    }

    private static string CheckMotion(List<ExpectedFile> runtime, string root, string game)
    {
        try
        {
            foreach (ExpectedFile file in runtime)
            {
                if (Array.IndexOf(MotionFiles, file.Name) < 0) continue;
                file.Verify(root);
                if (game != null) file.Verify(game);
            }
            return null;
        }
        catch (IOException error) { return error.Message; }
        catch (UnauthorizedAccessException error) { return error.Message; }
    }

    private static List<ExpectedFile> ReadManifest(TextReader reader)
    {
        var entries = new List<ExpectedFile>();
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length < 66 || line[64] != ' ')
                throw new FormatException("Invalid package checksum list. Extract a fresh ZIP.");
            entries.Add(new ExpectedFile(line.Substring(65), line.Substring(0, 64)));
        }
        return entries;
    }

    private static string BuildStamp(List<ExpectedFile> runtime)
    {
        var stamp = new StringBuilder(StockBuild);
        foreach (ExpectedFile file in runtime) stamp.Append('\n').Append(file.Hash);
        return stamp.ToString();
    }

    private sealed class ExpectedFile
    {
        internal readonly string Name, Hash;
        internal ExpectedFile(string name, string hash) { Name = name; Hash = hash; }

        internal void CopyAndVerify(string source, string target, bool stock)
        {
            string from = ReadPath(source, stock);
            string to = Path.Combine(target, Name);
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            using (FileStream input = File.OpenRead(from))
            using (FileStream output = File.Open(to, FileMode.CreateNew, FileAccess.Write))
                input.CopyTo(output);
            Verify(target, stock);
        }

        private string ReadPath(string root, bool stock)
        {
            string path = Path.Combine(root, Name);
            if (!PlainPathExists(path) || !File.Exists(path))
                throw Failure(path, "File is missing", stock);
            return path;
        }

        internal void Verify(string root, bool stock = false)
        {
            string path = ReadPath(root, stock);
            using (FileStream stream = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
                if (!string.Equals(Hex(sha.ComputeHash(stream)), Hash, StringComparison.OrdinalIgnoreCase))
                    throw Failure(path, "SHA-256 mismatch", stock);
        }

        private static IOException Failure(string path, string reason, bool stock)
        {
            if (stock)
                return new UnsupportedGameException(reason + ": " + path + ". Expected Steam Proteus build " +
                    StockBuild + ". Verify the game files in Steam and retry from a fresh extracted folder.");
            return new IOException(reason + ": " + path + ". Re-extract all files from a verified ProteusVR ZIP into a new folder.");
        }
    }

    private sealed class UnsupportedGameException : IOException
    {
        internal UnsupportedGameException(string message) : base(message) { }
    }

    private sealed class InstallLock : IDisposable
    {
        private readonly Mutex mutex;

        internal InstallLock(string root, string purpose, string error)
        {
            string hash;
            using (SHA256 sha = SHA256.Create()) hash = Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(root.ToUpperInvariant())));
            mutex = new Mutex(false, @"Local\ProteusVR-" + purpose + "-" + hash);
            try
            {
                if (!mutex.WaitOne(0)) throw new IOException(error);
            }
            catch (AbandonedMutexException) { }
            catch { mutex.Dispose(); throw; }
        }

        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }

    private static string Hex(byte[] value) { return BitConverter.ToString(value).Replace("-", ""); }

    // Quote for the Windows CLR command-line parser, including backslashes before quotes and the closing quote.
    private static string JoinArguments(List<string> args)
    {
        var result = new StringBuilder();
        foreach (string arg in args)
        {
            if (result.Length > 0) result.Append(' ');
            result.Append('"');
            int slashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\') { slashes++; continue; }
                result.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
                result.Append(c);
                slashes = 0;
            }
            result.Append('\\', slashes * 2).Append('"');
        }
        return result.ToString();
    }

    private static void CreateSetupLog(string root)
    {
        string path = Path.Combine(root, "ProteusVR-Setup.log");
        try
        {
            if (PlainPathExists(path)) File.Delete(path);
            using (File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { }
            setupLog = path;
            Log("ProteusVR portable setup");
        }
        catch (UnauthorizedAccessException error)
        {
            throw new IOException("Extract ProteusVR to a writable folder outside Steam and Program Files: " + root, error);
        }
        catch (IOException error)
        {
            throw new IOException("Could not create the setup log. Check free space and extract ProteusVR to a writable folder: " + path, error);
        }
    }

    private static void Log(string message)
    {
        if (setupLog != null) File.AppendAllText(setupLog, DateTime.Now.ToString("O") + " | " + message + Environment.NewLine);
    }

    internal static void ShowFailure(string message, string directory, string[] args)
    {
        try { Log(message); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        if (Environment.UserInteractive && !Console.IsInputRedirected && !Console.IsOutputRedirected &&
            GetConsoleProcessList(new uint[2], 2) == 1)
        {
            string log = IsGameInvocation(args) ? Path.Combine(directory, "ProteusVR-VR.log") : setupLog;
            MessageBoxW(IntPtr.Zero, message + (log == null ? "" : "\n\nLog: " + log), "ProteusVR", 0x10);
        }
    }

    [DllImport("kernel32.dll")] private static extern uint GetConsoleProcessList([Out] uint[] processes, uint count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr window, string text, string title, uint flags);
}
