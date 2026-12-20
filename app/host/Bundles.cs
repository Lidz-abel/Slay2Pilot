using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Slay2Pilot;

internal static class Storage
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static readonly string Root = AppContext.BaseDirectory;
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "Slay2Pilot");

    public static string WebViewLoaderFolder(string root)
    {
        // Use only the launcher directory or the x64 SDK layout, never the working directory.
        var app = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        foreach (var folder in new[] { app, Path.Combine(app, "runtimes", "win-x64", "native") })
            if (new FileInfo(Path.Combine(folder, "WebView2Loader.dll")) is { Exists: true, Length: > 0 })
                return folder;
        throw new FileNotFoundException(
            "启动器缺少 WebView2Loader.dll。请将 Windows x64 压缩包完整解压到新文件夹，再打开 Slay2Pilot.exe。");
    }

    public static void WriteJson(string path, object value)
    {
        string stage = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(stage, JsonSerializer.SerializeToUtf8Bytes(value, Json));
            File.Move(stage, path, overwrite: true);
        }
        finally { File.Delete(stage); }
    }

    public static string Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static void Plain(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"请使用实际文件或目录，无法处理链接：{path}");
    }
}

internal sealed record ModelAsset(string Precision, string File, long SizeBytes, string Sha256, string? Url, long Bytes = 0)
{
    public bool Downloadable => Uri.TryCreate(Url, UriKind.Absolute, out var u)
        && u.Scheme == "https" && u.UserInfo == "" && u.Host != "";
}

internal sealed record ModelStatus(string Precision, bool Installed, bool Invalid, long SizeBytes, bool Downloadable);

internal sealed class ModelStore
{
    private sealed record Catalog(ModelAsset[] Models);
    private readonly record struct Stamp(long Length, DateTime Created, DateTime Modified)
    {
        public static Stamp Read(FileInfo f) => new(f.Length, f.CreationTimeUtc, f.LastWriteTimeUtc);
    }
    private readonly ConcurrentDictionary<string, (Stamp Stamp, string Digest)> statusCache = new();
    private readonly string bundle;
    private readonly string cache;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(10) };
    public IReadOnlyList<ModelAsset> Models { get; }

    public ModelStore(string root, string user)
    {
        bundle = Path.Combine(root, "models");
        cache = Path.Combine(user, "models");
        var path = Path.Combine(bundle, "manifest.json");
        if (!File.Exists(path)) throw new FileNotFoundException("找不到 models/manifest.json。请完整解压安装包。");
        var list = JsonSerializer.Deserialize<Catalog>(File.ReadAllBytes(path), Storage.Json)?.Models;
        // The export manifest uses "bytes", while the WebView contract uses "sizeBytes".
        if (list != null)
            list = list.Select(m => m.SizeBytes == 0 ? m with { SizeBytes = m.Bytes } : m).ToArray();
        if (list is not { Length: > 0 and <= 2 } || list.Any(m =>
            m.Precision is not ("fp32" or "int8") || m.SizeBytes is < 1 or > 1_073_741_824 ||
            (m.Bytes != 0 && m.Bytes != m.SizeBytes) ||
            !Regex.IsMatch(m.File, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,120}\z") ||
            !Regex.IsMatch(m.Sha256, @"\A[0-9a-f]{64}\z") || (!string.IsNullOrEmpty(m.Url) && !m.Downloadable)) ||
            list.DistinctBy(m => m.Precision).Count() != list.Length ||
            list.DistinctBy(m => m.File, StringComparer.OrdinalIgnoreCase).Count() != list.Length)
            throw new InvalidDataException("模型清单格式错误。请检查版本与下载文件。");
        Models = list;
    }

    public ModelAsset Get(string precision) => Models.FirstOrDefault(m => m.Precision == precision)
        ?? throw new InvalidOperationException("当前版本不包含此精度的模型。");

    // Only background UI status can reuse a digest. Launch always re-reads the file.
    public ModelStatus Inspect(ModelAsset m)
    {
        var (path, invalid) = Resolve(m, useCache: true);
        return new ModelStatus(m.Precision, path != null, invalid, m.SizeBytes, m.Downloadable);
    }

    public string? Verified(ModelAsset m) => Resolve(m, useCache: false).Path;

    private (string? Path, bool Invalid) Resolve(ModelAsset m, bool useCache)
    {
        bool invalid = false;
        foreach (var folder in new[] { cache, bundle })
        {
            var file = Path.Combine(folder, m.File);
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists)
                {
                    statusCache.TryRemove(file, out _);
                    continue;
                }
                invalid = true;
                Storage.Plain(folder);
                Storage.Plain(file);
                var stamp = Stamp.Read(info);
                if (stamp.Length != m.SizeBytes)
                {
                    statusCache.TryRemove(file, out _);
                    continue;
                }
                if (!useCache || !statusCache.TryGetValue(file, out var previous) || previous.Stamp != stamp)
                {
                    // Allow atomic replacement by import while a background scan is reading.
                    using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    string digest = Convert.ToHexStringLower(SHA256.HashData(stream));
                    info.Refresh();
                    if (!info.Exists || Stamp.Read(info) != stamp) continue;
                    previous = (stamp, digest);
                    statusCache[file] = previous;
                }
                if (previous.Digest == m.Sha256) return (file, false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                statusCache.TryRemove(file, out _);
                invalid = true; // A broken cache must not suppress a working bundled copy.
            }
        }
        return (null, invalid);
    }

    public async Task<string> ImportAsync(ModelAsset m, string path, Action<int> progress, CancellationToken ct)
    {
        await using var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (source.Length != m.SizeBytes) throw new InvalidDataException("模型大小与所选版本不一致。");
        return await SaveAsync(m, source, progress, ct);
    }

    public async Task<string> DownloadAsync(ModelAsset m, Action<int> progress, CancellationToken ct)
    {
        if (!m.Downloadable) throw new InvalidOperationException($"请先导入经过验证的 {m.Precision.ToUpperInvariant()} 模型文件。");
        using var response = await Client.GetAsync(m.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != "https" ||
            response.Content.Headers.ContentLength is long size && size != m.SizeBytes)
            throw new InvalidDataException("下载内容与模型清单不匹配。");
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        return await SaveAsync(m, source, progress, ct);
    }

    private async Task<string> SaveAsync(ModelAsset m, Stream source, Action<int> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(cache);
        Storage.Plain(cache);
        var path = Path.Combine(cache, m.File);
        var stage = path + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            int previous = -1;
            await using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                byte[] buffer = new byte[131072];
                int n;
                while ((n = await source.ReadAsync(buffer, ct)) > 0)
                {
                    total += n;
                    if (total > m.SizeBytes) throw new InvalidDataException("下载超出预期大小。");
                    digest.AppendData(buffer, 0, n);
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                    int percent = (int)(100 * total / m.SizeBytes);
                    if (percent != previous) progress(previous = percent);
                }
            }
            ct.ThrowIfCancellationRequested();
            if (total != m.SizeBytes || Convert.ToHexStringLower(digest.GetHashAndReset()) != m.Sha256)
                throw new InvalidDataException("模型完整性校验失败。已有模型已保留。");
            File.Move(stage, path, overwrite: true);
            statusCache.TryRemove(path, out _);
            return path;
        }
        finally { File.Delete(stage); }
    }
}
