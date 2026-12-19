using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Slay2Pilot;

internal static class GameInstallation
{
    public const string Exe = "SlayTheSpire2.exe";
    public const string AssemblyHash = "395dc11003ea6abed934d9ce13cec62c151715b30399a0d7805978a4e3bdbbf0";
    public const string Checkpoint = "328976d62343fa4defb523791283fe5056fdffd569499238ec42616cd8f4df59";
    public const string Vocab = "8be1a9926206798344896d5830ff55dc54200ca1d67a7c9794dd6119a5890903";
    public const string Aliases = "9d76e3b2eacbeb2dba032553c3f53b4532ea8b2aa2f2cb6e273cdd874a3dce78";
    public static bool Present(string game) => !string.IsNullOrWhiteSpace(game)
        && File.Exists(Path.Combine(game, Exe)) && File.Exists(Path.Combine(game, "release_info.json"));

    public static bool Running()
    {
        var processes = Process.GetProcessesByName("SlayTheSpire2");
        foreach (var process in processes) process.Dispose();
        return processes.Length != 0;
    }

    public static void RequireClosed()
    {
        if (Running()) throw new InvalidOperationException("请保存进度并完全退出《杀戮尖塔 2》，再执行此操作。");
    }

    public static IEnumerable<string> LibraryPaths(string text)
    {
        foreach (Match match in Regex.Matches(text, @"(?im)^\s*""(?:path|\d+)""\s+""([^""\r\n]+)"""))
        {
            var value = match.Groups[1].Value.Replace(@"\\", @"\");
            if (Path.IsPathFullyQualified(value)) yield return value;
        }
    }

    public static string Find(string? saved)
    {
        if (saved != null && Present(saved)) return saved;
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (OperatingSystem.IsWindows())
        {
            foreach (var record in new[] {
                (@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"),
                (@"HKEY_LOCAL_MACHINE\Software\WOW6432Node\Valve\Steam", "InstallPath"),
                (@"HKEY_LOCAL_MACHINE\Software\Valve\Steam", "InstallPath") })
            {
                try
                {
                    if (Registry.GetValue(record.Item1, record.Item2, null) is string path)
                        roots.Add(path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        }
        foreach (string root in roots.ToArray())
        {
            var libraries = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            try
            {
                if (File.Exists(libraries)) roots.UnionWith(LibraryPaths(File.ReadAllText(libraries)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
            roots.Add(Path.Combine(drive.Name, "SteamLibrary"));
        return roots.Select(root => Path.GetFullPath(Path.Combine(root, "steamapps", "common", "Slay the Spire 2")))
            .FirstOrDefault(Present) ?? "";
    }

    public static void Validate(string game)
    {
        if (!Present(game)) throw new DirectoryNotFoundException("请选择包含 SlayTheSpire2.exe 的游戏安装目录。");
        Storage.Plain(game);
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(game, "release_info.json")));
        var meta = json.RootElement;
        if (meta.GetProperty("version").GetString() != "v0.115.0" ||
            meta.GetProperty("commit").GetString() != "5b7e59a8" ||
            meta.GetProperty("main_assembly_hash").GetInt64() != 241414375)
            throw new InvalidDataException("此版本仅支持 v0.115.0 (5b7e59a8)。未修改游戏文件。");
        var data = Path.Combine(game, "data_sts2_windows_x86_64");
        foreach (var (file, hash) in new[] {
            ("sts2.dll", AssemblyHash),
            ("GodotSharp.dll", "0e4897ecdfb31456a97c7d8028dfb8d7dbdc632e2f73fc9b438d7b266a139289"),
            ("0Harmony.dll", "ef1898322c9f5c86dc1b0758b272a9c440823b4a41ca9a0b82a3aa6b3d206387") })
        {
            string path = Path.Combine(data, file);
            if (!File.Exists(path) || Storage.Digest(path) != hash)
                throw new InvalidDataException($"游戏文件不匹配：{file}。请确认游戏版本。");
        }
        if (!File.Exists(Path.Combine(game, "SlayTheSpire2.pck")))
            throw new InvalidDataException("游戏资源不完整。");
    }
}
