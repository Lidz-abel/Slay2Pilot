using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace Slay2Pilot;

// These three game-derived files are not part of the public installer.
internal static class CatalogFiles
{
    private const string BaseUrl = "https://raw.githubusercontent.com/hmty-CHEN/AlphaDefect-Public/" +
        "e7b9e721301563f6058285f637e0052b7708c17e/game-v0.115.0/engine/catalog/";
    internal const string RelicHash = "66a465343a09b5e48675816631a83e31320fa0193d992ffa9f198aead4339935";
    internal static readonly IReadOnlyDictionary<string, string> Hashes = new Dictionary<string, string>
    {
        ["vocab.txt"] = GameInstallation.Vocab,
        ["aliases.txt"] = GameInstallation.Aliases,
        ["no_downside_relics.txt"] = RelicHash
    };

    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 128 * 1024
    };

    private static string? Resolve(string source, string cache, string name)
    {
        foreach (var folder in new[] { source, cache })
        {
            string path = Path.Combine(folder, name);
            if (!File.Exists(path) || new FileInfo(path).Length > 128 * 1024) continue;
            Storage.Plain(folder);
            Storage.Plain(path);
            if (Storage.Digest(path) == Hashes[name]) return path;
        }
        return null;
    }

    public static string Require(string source, string cache, string name) => Resolve(source, cache, name)
        ?? throw new InvalidDataException($"找不到经过验证的 {name}。请重新启动助手或按使用指南离线导入。");

    private static async Task SaveAsync(string cache, string name, byte[] data, CancellationToken ct)
    {
        string path = Path.Combine(cache, name);
        string stage = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(stage, data, ct);
            ct.ThrowIfCancellationRequested();
            File.Move(stage, path, true);
        }
        finally { File.Delete(stage); }
    }

    public static async Task EnsureAsync(string source, string cache, Action<int> progress, CancellationToken ct,
        Func<string?> installedCatalog)
    {
        var missing = Hashes.Keys.Where(name => Resolve(source, cache, name) == null).ToArray();
        if (missing.Length == 0) return;
        Directory.CreateDirectory(cache);
        Storage.Plain(cache);
        if (installedCatalog() is string installed)
        {
            // The game's copy is read-only. Only pinned bytes can enter the local cache.
            foreach (string name in missing)
            {
                string file = Path.Combine(installed, name);
                if (!File.Exists(file) || new FileInfo(file).Length > 128 * 1024) continue;
                Storage.Plain(file);
                var data = await File.ReadAllBytesAsync(file, ct);
                if (Convert.ToHexStringLower(SHA256.HashData(data)) != Hashes[name]) continue;
                await SaveAsync(cache, name, data, ct);
            }
            missing = missing.Where(name => Resolve(source, cache, name) == null).ToArray();
            if (missing.Length == 0) return;
        }
        progress(0);
        for (int i = 0; i < missing.Length; ++i)
        {
            string name = missing[i];
            byte[] data;
            try
            {
                data = await Client.GetByteArrayAsync(BaseUrl + name, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
            {
                throw new IOException($"无法下载 {name}。请检查 GitHub 网络连接，或按使用指南离线导入词表。");
            }
            if (Convert.ToHexStringLower(SHA256.HashData(data)) != Hashes[name])
                throw new InvalidDataException($"词表校验失败：{name}。请检查安装版本。");
            await SaveAsync(cache, name, data, ct);
            progress(100 * (i + 1) / missing.Length);
        }
    }
}
