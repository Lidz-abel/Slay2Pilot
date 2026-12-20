// Developer-only, offline release test. Inputs are read-only. Never executes game or ZIP contents.
// dotnet run --project tests/host_lifecycle -- <public-win.zip> <owner-win.zip> [game-data-dir] [legacy-trial.zip]
// game-data-dir contains release_info.json, sts2.dll, GodotSharp.dll, and 0Harmony.dll.
using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Slay2Pilot;
using static System.IO.Path;

if (args.Length is < 2 or > 4)
    throw new ArgumentException("Supply public and owner Windows ZIPs, optionally game data and legacy trial ZIP.");
GameInstallation.RequireClosed();
int checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    checks++;
}
void Throws<T>(Action test, string name) where T : Exception
{
    try { test(); }
    catch (T) { checks++; return; }
    throw new Exception(name);
}
static void CopyFlat(string zip, string prefix, string target)
{
    Directory.CreateDirectory(target);
    using var archive = ZipFile.OpenRead(zip);
    foreach (var item in archive.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal)))
    {
        var name = item.FullName[prefix.Length..];
        if (name == "") continue;
        if (name is "." or ".." || name.IndexOfAny(['/', '\\', ':']) >= 0)
            throw new InvalidDataException("Expected a flat payload directory.");
        item.ExtractToFile(Combine(target, name));
    }
}
static string[] Snapshot(string path) => Directory.EnumerateFiles(path)
    .Select(f => GetFileName(f) + " " + Storage.Digest(f)).Order(StringComparer.Ordinal).ToArray();
static void Corrupt(string path)
{
    using var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite);
    file.Position = file.Length / 2;
    var b = file.ReadByte();
    file.Position--;
    file.WriteByte((byte)(b ^ 1));
}
static async Task<bool> NeedsNetwork(ModManager mod)
{
    // The catalog callback fires before the HTTP request. Always abort there.
    try { await mod.EnsureCatalogAsync(_ => throw new NetworkRequested(), CancellationToken.None); }
    catch (NetworkRequested) { return true; }
    return false;
}

var temp = Directory.CreateTempSubdirectory("Slay2Pilot 生命周期 ");
try
{
    string root = temp.FullName, pub = Combine(root, "public"), owner = Combine(root, "owner");
    string user = Combine(root, "profile"), catalog = Combine(user, "catalog");
    string library = Combine(root, "Steam Library 游戏"), vdf = Combine(root, "Steam", "steamapps", "libraryfolders.vdf");
    string game = Combine(library, "steamapps", "common", "Slay the Spire 2");
    string active = Combine(game, "mods", "StsLabMod"), config = Combine(active, "bridge-config.json");
    string backups = Combine(game, "mods-backups"), ownerMod = Combine(owner, "mod", "StsLabMod");
    Directory.CreateDirectory(GetDirectoryName(vdf)!);
    Directory.CreateDirectory(game);
    File.WriteAllText(vdf, $$"""
        "libraryfolders"
        {
          "1"
          {
            "path"  "{{library.Replace("\\", "\\\\")}}"
            "apps"
            {
              "2868840"  "1234"
            }
          }
        }
        """);
    var found = GameInstallation.LibraryPaths(File.ReadAllText(vdf)).Single();
    Check(Combine(found, "steamapps", "common", "Slay the Spire 2") == game, "Steam VDF");
    File.WriteAllText(Combine(game, GameInstallation.Exe), "");
    var metadata = Combine(game, "release_info.json");
    File.WriteAllText(metadata, """{"version":"v0.114.0"}""");
    Check(GameInstallation.Find(game) == game, "saved path");
    Throws<InvalidDataException>(() => GameInstallation.Validate(game), "wrong build accepted");
    if (args.Length >= 3)
    {
        string data = Combine(game, "data_sts2_windows_x86_64");
        Directory.CreateDirectory(data);
        File.Copy(Combine(args[2], "release_info.json"), metadata, true);
        foreach (string file in new[] { "sts2.dll", "GodotSharp.dll", "0Harmony.dll" })
            File.Copy(Combine(args[2], file), Combine(data, file));
        Throws<InvalidDataException>(() => GameInstallation.Validate(game), "missing PCK accepted");
        File.WriteAllText(Combine(game, "SlayTheSpire2.pck"), "");
        GameInstallation.Validate(game);
        var dll = Combine(data, "sts2.dll");
        Corrupt(dll);
        Throws<InvalidDataException>(() => GameInstallation.Validate(game), "tampered game DLL accepted");
        Corrupt(dll);
        GameInstallation.Validate(game);
    }

    foreach (var (zip, bundle) in new[] { (args[0], pub), (args[1], owner) })
    {
        CopyFlat(zip, "models/", Combine(bundle, "models"));
        CopyFlat(zip, "mod/StsLabMod/", Combine(bundle, "mod", "StsLabMod"));
    }
    var mod = new ModManager(game, pub, user);
    var offline = new ModManager(game, owner, Combine(root, "offline-profile"));
    var models = new ModelStore(pub, user);
    var ownerModels = new ModelStore(owner, user);
    var int8 = models.Get("int8");
    var fp32 = models.Get("fp32");
    Check(!await NeedsNetwork(offline), "owner bundle needs network");
    offline.ValidateSource();
    Check(await NeedsNetwork(mod), "public package should require a first catalog import");
    foreach (var name in CatalogFiles.Hashes.Keys)
    {
        Check(!File.Exists(Combine(pub, "mod", "StsLabMod", name)), $"public catalog leak {name}");
        Directory.CreateDirectory(catalog);
        File.Copy(Combine(ownerMod, name), Combine(catalog, name));
    }
    Check(!await NeedsNetwork(mod), "manual catalog import");
    mod.ValidateSource();
    foreach (var m in new[] { int8, fp32 })
    {
        var bundled = m == int8 ? Combine(pub, "models", m.File) : null;
        Check(models.Inspect(m).Installed == (bundled != null) && !models.Inspect(m).Invalid &&
            models.Verified(m) == bundled, "public bundle must supply INT8 only");
        string source = Combine(owner, "models", m.File);
        Check(ownerModels.Verified(m) == source, "owner model mismatch");
        string cache = await models.ImportAsync(m, source, _ => { }, default);
        Check(models.Verified(m) == cache && models.Inspect(m) is { Installed: true, Invalid: false }, "model import");
        Corrupt(cache);
        File.SetLastWriteTimeUtc(cache, DateTime.UtcNow.AddMinutes(-1));
        Check(models.Inspect(m).Installed == (bundled != null) && models.Inspect(m).Invalid == (bundled == null),
            "stale cache should fall back to the bundled copy if present");
        Check(ownerModels.Inspect(m) is { Installed: true, Invalid: false }, "valid bundled model masked by stale cache");
        Check(models.Verified(m) == bundled && ownerModels.Verified(m) == source, "stale model selected");
        string stale = Combine(root, m.File);
        File.Copy(cache, stale);
        await models.ImportAsync(m, source, _ => { }, default);
        Check(models.Inspect(m) is { Installed: true, Invalid: false } && models.Verified(m) == cache, "model repair");
        Throws<InvalidDataException>(() => models.ImportAsync(m, stale, _ => { }, default)
            .GetAwaiter().GetResult(), "same-size corruption accepted");
        using var stop = new CancellationTokenSource();
        Throws<OperationCanceledException>(() => models.ImportAsync(m, source, _ => stop.Cancel(), stop.Token)
            .GetAwaiter().GetResult(), "canceled import accepted");
        Check(models.Verified(m) == cache && !Directory.EnumerateFiles(Combine(user, "models"), "*.part").Any(),
            "failed import changed cache or left partial files");
    }

    string save = Combine(game, "player.save"), neighbor = Combine(game, "mods", "OtherMod", "config");
    Directory.CreateDirectory(GetDirectoryName(neighbor)!);
    File.WriteAllText(save, "save");
    File.WriteAllText(neighbor, "other");
    const string endpoint = "http://127.0.0.1:18772";
    Directory.CreateDirectory(active);
    File.WriteAllText(Combine(active, "foreign"), "sentinel");
    Throws<IOException>(() => mod.Install(int8, endpoint), "replaced unknown mod");
    Check(File.ReadAllText(Combine(active, "foreign")) == "sentinel", "touched unknown mod");
    Directory.Delete(active, true);
    if (args.Length == 4) CopyFlat(args[3], "client/StsLabMod/", active);
    else
    {
        offline.Install(fp32, endpoint);
        Corrupt(Combine(active, "StsLabMod.dll")); // A recognizable but stale install.
    }
    var original = Snapshot(active);
    mod.Install(int8, endpoint);
    Check(mod.Installed && mod.CanRestore && mod.ReconnectPort(int8) == 18772, "upgrade");
    Check(mod.ReconnectPort(fp32) == null, "precision hot-swap");
    Check(Snapshot(Directory.GetDirectories(backups, "Slay2Pilot-previous-*").Single()).SequenceEqual(original),
        "backup did not preserve original");
    foreach (var (name, sha) in CatalogFiles.Hashes)
        Check(Storage.Digest(Combine(active, name)) == sha, "catalog not installed");
    string vocab = Combine(catalog, "vocab.txt");
    Corrupt(vocab);
    File.Delete(Combine(catalog, "aliases.txt"));
    var beforeRecovery = Snapshot(active);
    Check(!await NeedsNetwork(mod) && Storage.Digest(vocab) == GameInstallation.Vocab &&
        Storage.Digest(Combine(catalog, "aliases.txt")) == GameInstallation.Aliases, "offline catalog recovery");
    Check(Snapshot(active).SequenceEqual(beforeRecovery), "catalog repair changed game files");
    File.Delete(vocab);
    Corrupt(Combine(active, "vocab.txt"));
    Check(await NeedsNetwork(mod) && !File.Exists(vocab), "accepted unpinned installed catalog");
    Corrupt(Combine(active, "vocab.txt"));
    Check(!await NeedsNetwork(mod) && Storage.Digest(vocab) == GameInstallation.Vocab, "catalog retry");
    var settings = JsonNode.Parse(File.ReadAllBytes(config))!.AsObject();
    settings["model_sha256"] = new string('0', 64);
    Storage.WriteJson(config, settings);
    Check(mod.ReconnectPort(int8) == null, "stale config accepted");
    mod.Install(fp32, "http://127.0.0.1:18773");
    Check(mod.ReconnectPort(fp32) == 18773 && Directory.GetDirectories(backups, "Slay2Pilot-previous-*").Length == 1,
        "precision change made extra backup or failed to repair config");
    var current = Snapshot(active);
    bool simulatedProcess = OperatingSystem.IsLinux() && File.Exists("/bin/sleep");
    if (simulatedProcess)
    {
        // Exercise the process-name guard without launching Steam or a game binary.
        string sleeper = Combine(root, "SlayTheSpire2");
        File.Copy("/bin/sleep", sleeper);
        using var process = Process.Start(new ProcessStartInfo(sleeper, "10") { UseShellExecute = false })!;
        try
        {
            Check(SpinWait.SpinUntil(GameInstallation.Running, 1500), "process guard detection");
            Throws<InvalidOperationException>(() => mod.Install(int8, endpoint), "live install");
            Throws<InvalidOperationException>(mod.Uninstall, "live uninstall");
            Throws<InvalidOperationException>(mod.Restore, "live restore");
            Check(Snapshot(active).SequenceEqual(current), "live mutation");
        }
        finally
        {
            if (!process.HasExited) process.Kill();
            process.WaitForExit();
        }
    }
    mod.Uninstall();
    Check(!mod.Installed && !Directory.Exists(active) && mod.CanRestore, "uninstall");
    Check(Snapshot(Directory.GetDirectories(backups, "Slay2Pilot-removed-*").Single()).SequenceEqual(current),
        "removed copy changed");
    mod.Restore();
    Check(Snapshot(active).SequenceEqual(original) && !mod.CanRestore, "restore after uninstall");
    offline.Install(int8, endpoint);
    offline.Restore();
    Check(Snapshot(active).SequenceEqual(original), "direct restore from owner installation");
    Check(File.ReadAllText(save) == "save" && File.ReadAllText(neighbor) == "other", "unrelated user files changed");
    Check(!Directory.GetDirectories(backups, "Slay2Pilot-stage-*").Any(), "left stage directories");
    Console.WriteLine(JsonSerializer.Serialize(new {
        checks, gameDlls = args.Length >= 3, legacyTrial = args.Length == 4, simulatedProcess,
        scope = "Release ZIP payloads and linked host source. Temporary Steam layout, no live Steam, game, registry or GUI."
    }));
}
finally { temp.Delete(recursive: true); }

sealed class NetworkRequested : Exception;
