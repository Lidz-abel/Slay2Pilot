using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Slay2Pilot;

/// Only the named Mod directory is managed. Backups are outside the game's loader path.
internal sealed class ModManager(string game, string bundle, string? home = null)
{
    const string Id = "StsLabMod";
    const string Config = "bridge-config.json";
    readonly string source = Path.Combine(bundle, "mod", Id);
    readonly string catalog = Path.Combine(home ?? Storage.Home, "catalog");
    readonly string mods = Path.Combine(game, "mods");
    readonly string active = Path.Combine(game, "mods", Id);
    readonly string backups = Path.Combine(game, "mods-backups");
    static readonly HashSet<string> TrialDlls = [
        "61c57cf52ecb90b61cd2e93a9064e2f22a603bb16e9b6ba1bfe9024200beda56",
        "037aa9a50a4f8cbbf805758ee1feeab79aaba5fcdc6bcf569ac33b843f6ca020",
        "6f209ab98a4eff07eda97964cf1c265dd3ec9d9bdd05afdfe45e2a15b9f98098",
        "c6e6f0833d572b2f48a3f4cbdbe4e39017a877f7555014a40a55a10219d36f1f",
        "cd76e95ac18d2cb003dd96c86f043a34360a738f3f53ec8358ea6884ff11a50e",
        "b45aac8c7383921e75e1c6e0ef7c58b1a0db55b242c88fbda0c7d0d86d4823f8"
    ];
    public bool Installed => !string.IsNullOrEmpty(game) && File.Exists(Path.Combine(active, Id + ".dll"))
        && File.Exists(Path.Combine(active, Config)) && IsLocal(active);
    public bool CanRestore
    {
        get
        {
            try { return !string.IsNullOrEmpty(game) && LatestPrevious() != null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    private static JsonObject Settings(string root) =>
        JsonNode.Parse(File.ReadAllBytes(Path.Combine(root, Config)))?.AsObject()
        ?? throw new InvalidDataException("损坏的助手设置。");

    static bool IsLocal(string path)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(path, Id + ".json")));
            return json.RootElement.GetProperty("id").GetString() == Id &&
                json.RootElement.GetProperty("name").GetString() == "Slay2Pilot";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        { return false; }
    }

    static void RequireOwned(string path, bool allowTrial)
    {
        Storage.Plain(path);
        foreach (var file in Directory.EnumerateFileSystemEntries(path))
        {
            Storage.Plain(file);
            if (Directory.Exists(file)) throw new IOException("Mod 目录含有未知子目录，已保留原安装。");
        }
        var dll = Path.Combine(path, Id + ".dll");
        if (!File.Exists(dll) || !(IsLocal(path) || allowTrial && TrialDlls.Contains(Storage.Digest(dll))))
            throw new IOException("无法确认当前 StsLabMod 的来源。请先手动备份并移出该目录。");
    }

    private void ValidateIdentity()
    {
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException("找不到 mod/StsLabMod，请完整解压。");
        RequireOwned(source, false);
        var cfg = Settings(source);
        if ((string?)cfg["checkpoint_sha256"] != GameInstallation.Checkpoint ||
            (string?)cfg["game_assembly_sha256"] != GameInstallation.AssemblyHash ||
            (string?)cfg["vocab_sha256"] != GameInstallation.Vocab ||
            (string?)cfg["aliases_sha256"] != GameInstallation.Aliases ||
            (string?)cfg["primary_tier"] != "fast" || (string?)cfg["search_scope"] != "none")
            throw new InvalidDataException("Mod 与本地版不匹配。");
        if ((string?)cfg["no_downside_relics_sha256"] != CatalogFiles.RelicHash)
            throw new InvalidDataException("Mod 的遗物数据版本不匹配。");
    }

    public async Task EnsureCatalogAsync(Action<int> progress, CancellationToken token)
    {
        ValidateIdentity();
        await CatalogFiles.EnsureAsync(source, catalog, progress, token, InstalledCatalog);

        string? InstalledCatalog()
        {
            if (!Directory.Exists(active)) return null;
            Storage.Plain(mods);
            RequireOwned(active, allowTrial: true);
            return active;
        }
    }

    public void ValidateSource()
    {
        ValidateIdentity();
        foreach (var name in CatalogFiles.Hashes.Keys)
            _ = CatalogFiles.Require(source, catalog, name);
    }

    private IEnumerable<string> PayloadFiles()
    {
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var name = Path.GetFileName(file);
            if (name != Config && !CatalogFiles.Hashes.ContainsKey(name)) yield return file;
        }
        foreach (string name in CatalogFiles.Hashes.Keys)
            yield return CatalogFiles.Require(source, catalog, name);
    }

    private string? LatestPrevious()
    {
        if (!Directory.Exists(backups)) return null;
        Storage.Plain(backups);
        return Directory.EnumerateDirectories(backups, "Slay2Pilot-previous-*")
            .OrderDescending(StringComparer.Ordinal).FirstOrDefault();
    }

    private string BackupName(string role) => Path.Combine(backups,
        $"Slay2Pilot-{role}-{DateTime.UtcNow:yyyyMMddHHmmssfffffff}-{Guid.NewGuid():N}");

    private void Prepare()
    {
        GameInstallation.RequireClosed();
        Storage.Plain(game);
        Directory.CreateDirectory(mods);
        Storage.Plain(mods);
        Directory.CreateDirectory(backups);
        Storage.Plain(backups);
    }

    private bool SamePayload()
    {
        if (!Installed) return false;
        foreach (var file in PayloadFiles())
        {
            var name = Path.GetFileName(file);
            var target = Path.Combine(active, name);
            if (!File.Exists(target) || Storage.Digest(target) != Storage.Digest(file)) return false;
        }
        return true;
    }

    private JsonObject NewSettings(ModelAsset model, string endpoint)
    {
        var cfg = Settings(source);
        cfg["endpoint"] = endpoint;
        cfg["model_sha256"] = model.Sha256;
        cfg["model_precision"] = model.Precision;
        return cfg;
    }

    // A live game can reconnect only to the exact installation and model it loaded.
    public int? ReconnectPort(ModelAsset model)
    {
        if (!Installed) return null;
        Storage.Plain(mods);
        RequireOwned(active, false);
        if (!SamePayload()) return null;
        var actual = Settings(active);
        if (!Uri.TryCreate((string?)actual["endpoint"], UriKind.Absolute, out var u) || u.Port < 1024)
            return null;
        return JsonNode.DeepEquals(actual, NewSettings(model, $"http://127.0.0.1:{u.Port}")) ? u.Port : null;
    }

    public void Install(ModelAsset model, string endpoint)
    {
        ValidateSource();
        Prepare();
        if (Directory.Exists(active)) RequireOwned(active, true);
        var cfg = NewSettings(model, endpoint);
        if (SamePayload())
        {
            GameInstallation.RequireClosed();
            Storage.WriteJson(Path.Combine(active, Config), cfg);
            return;
        }

        string stage = BackupName("stage");
        Directory.CreateDirectory(stage);
        try
        {
            foreach (var file in PayloadFiles())
            {
                string dest = Path.Combine(stage, Path.GetFileName(file));
                File.Copy(file, dest);
                if (Storage.Digest(dest) != Storage.Digest(file)) throw new IOException("复制 Mod 失败。");
            }
            Storage.WriteJson(Path.Combine(stage, Config), cfg);
            RequireOwned(stage, false);
            Replace(stage, "previous");
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }

    public void Restore()
    {
        Prepare();
        var saved = LatestPrevious() ?? throw new InvalidOperationException("没有找到可恢复的旧版。");
        RequireOwned(saved, true);
        if (Directory.Exists(active)) RequireOwned(active, false);
        Replace(saved, "retired");
    }

    public void Uninstall()
    {
        Prepare();
        RequireOwned(active, false);
        GameInstallation.RequireClosed();
        Directory.Move(active, BackupName("removed"));
    }

    private void Replace(string directory, string role)
    {
        GameInstallation.RequireClosed();
        string? backup = null;
        if (Directory.Exists(active))
        {
            backup = BackupName(role);
            Directory.Move(active, backup);
        }
        try { Directory.Move(directory, active); }
        catch
        {
            if (backup != null && !Directory.Exists(active)) Directory.Move(backup, active);
            throw;
        }
    }
}
