using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32;

internal static class SteamLibraries
{
    internal static List<string> FindProteus(Action<string> log)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ReadRegistry(roots, RegistryHive.CurrentUser, RegistryView.Default, "SteamPath", log);
        ReadRegistry(roots, RegistryHive.LocalMachine, RegistryView.Registry32, "InstallPath", log);
        ReadRegistry(roots, RegistryHive.LocalMachine, RegistryView.Registry64, "InstallPath", log);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrEmpty(programFiles)) roots.Add(Path.Combine(programFiles, "Steam"));

        var libraries = new HashSet<string>(roots, StringComparer.OrdinalIgnoreCase);
        foreach (string root in roots)
        {
            Node folders = Read(Path.Combine(root, "steamapps", "libraryfolders.vdf"), log);
            if (folders == null) continue;
            Node list = folders.Find("libraryfolders");
            if (list == null || list.Children == null) continue;
            foreach (Node child in list.Children)
            {
                int index;
                if (!int.TryParse(child.Key, out index)) continue;
                Node path = child.Find("path") ?? child;
                AddAbsolutePath(libraries, path.Value);
            }
        }

        var games = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string library in libraries)
        {
            string steamApps = Path.Combine(library, "steamapps");
            Node manifest = Read(Path.Combine(steamApps, "appmanifest_219680.acf"), log);
            Node state = manifest == null ? null : manifest.Find("AppState");
            Node dir = state == null ? null : state.Find("installdir");
            if (dir == null || string.IsNullOrWhiteSpace(dir.Value) || dir.Value == "." || dir.Value == ".." ||
                dir.Value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                continue;
            string candidate = Path.Combine(steamApps, "common", dir.Value);
            log("Steam Proteus candidate: " + candidate);
            games.Add(candidate);
        }
        return new List<string>(games);
    }

    private static void ReadRegistry(HashSet<string> roots, RegistryHive hive, RegistryView view, string name, Action<string> log)
    {
        try
        {
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
            using (RegistryKey key = baseKey.OpenSubKey(@"Software\Valve\Steam"))
                if (key != null) AddAbsolutePath(roots, key.GetValue(name) as string);
        }
        catch (UnauthorizedAccessException error) { log("Steam registry: " + error.Message); }
        catch (System.Security.SecurityException error) { log("Steam registry: " + error.Message); }
    }

    private static void AddAbsolutePath(HashSet<string> paths, string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length < 3 || value[1] != ':' ||
            (value[2] != '\\' && value[2] != '/') || value.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            return;
        try { paths.Add(Path.GetFullPath(value)); }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
        catch (PathTooLongException) { }
    }

    private static Node Read(string file, Action<string> log)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists) return null;
            if (info.Length > 4 * 1024 * 1024) throw new FormatException("Steam file is unexpectedly large.");
            var parser = new KeyValues(File.ReadAllText(file));
            return new Node(null, null, parser.ReadList(false, 0));
        }
        catch (IOException error) { log(file + ": " + error.Message); }
        catch (UnauthorizedAccessException error) { log(file + ": " + error.Message); }
        catch (FormatException error) { log(file + ": " + error.Message); }
        return null;
    }

    private sealed class Node
    {
        internal readonly string Key, Value;
        internal readonly List<Node> Children;

        internal Node(string key, string value, List<Node> children)
        {
            Key = key;
            Value = value;
            Children = children;
        }

        internal Node Find(string key)
        {
            if (Children == null) return null;
            return Children.Find(child => string.Equals(child.Key, key, StringComparison.OrdinalIgnoreCase));
        }
    }

    private sealed class KeyValues
    {
        private readonly string text;
        private int position;

        internal KeyValues(string text) { this.text = text; }

        private void SkipWhitespace()
        {
            while (position < text.Length)
            {
                if (char.IsWhiteSpace(text[position])) position++;
                else if (text[position] == '/' && position + 1 < text.Length && text[position + 1] == '/')
                {
                    while (position < text.Length && text[position] != '\n') position++;
                }
                else break;
            }
        }

        private string ReadValue()
        {
            if (position >= text.Length || text[position] == '{' || text[position] == '}')
                throw new FormatException("Expected a Steam KeyValues string.");
            if (text[position] != '"')
            {
                int start = position;
                while (position < text.Length && !char.IsWhiteSpace(text[position]) &&
                    text[position] != '{' && text[position] != '}') position++;
                return text.Substring(start, position - start);
            }

            position++;
            var value = new StringBuilder();
            while (position < text.Length)
            {
                char c = text[position++];
                if (c == '"') return value.ToString();
                if (c == '\\' && position < text.Length && (text[position] == '\\' || text[position] == '"'))
                    c = text[position++];
                value.Append(c);
            }
            throw new FormatException("Unterminated Steam KeyValues string.");
        }

        internal List<Node> ReadList(bool nested, int depth)
        {
            if (depth > 32) throw new FormatException("Steam KeyValues nesting is too deep.");
            var nodes = new List<Node>();
            while (true)
            {
                SkipWhitespace();
                if (position == text.Length)
                {
                    if (nested) throw new FormatException("Unclosed Steam KeyValues section.");
                    return nodes;
                }
                if (text[position] == '}' && nested)
                {
                    position++;
                    return nodes;
                }
                string key = ReadValue();
                SkipWhitespace();
                if (position < text.Length && text[position] == '{')
                {
                    position++;
                    nodes.Add(new Node(key, null, ReadList(true, depth + 1)));
                }
                else nodes.Add(new Node(key, ReadValue(), null));
            }
        }
    }
}
