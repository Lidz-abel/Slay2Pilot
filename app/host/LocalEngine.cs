using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;

namespace Slay2Pilot;

internal sealed class LocalEngine(string? root = null, string? home = null) : IDisposable
{
    private readonly string bundle = root ?? Storage.Root;
    private readonly string user = home ?? Storage.Home;
    private Process? child;
    private DateTime startedUtc;
    private string modelSha = "";
    public string Endpoint { get; private set; } = "";
    public bool Ready => Endpoint.Length > 0 && child is { HasExited: false };
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        UseProxy = false, AllowAutoRedirect = false
    }) { Timeout = TimeSpan.FromSeconds(2), MaxResponseContentBufferSize = 65536 };

    public void InvalidateHandshake() => startedUtc = DateTime.UtcNow;

    public bool ModConnected
    {
        get
        {
            if (!Ready) return false;
            string path = Path.Combine(user, "handshake.json");
            try
            {
                var stamp = File.GetLastWriteTimeUtc(path);
                if (stamp < startedUtc || DateTime.UtcNow - stamp > TimeSpan.FromSeconds(20)
                    || new FileInfo(path).Length > 4096)
                    return false;
                using var file = JsonDocument.Parse(File.ReadAllBytes(path));
                return file.RootElement.GetProperty("endpoint").GetString() == Endpoint &&
                    file.RootElement.GetProperty("model_sha256").GetString() == modelSha;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
            { return false; }
        }
    }

    internal static int PickPort(int? requested = null)
    {
        using var listener = new TcpListener(IPAddress.Loopback, requested ?? 0);
        listener.ExclusiveAddressUse = true;
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    internal static void CheckHealth(JsonElement h, ModelAsset model)
    {
        foreach (var (key, expected) in new[] {
            ("protocol", "stslab-policy-v1"), ("status", "ready"), ("game_version", "v0.115.0"),
            ("character", "IRONCLAD"), ("mode", "run"), ("tier", "fast"),
            ("device", "cpu"), ("weights", "ema"), ("search_scope", "none"),
            ("checkpoint_sha256", GameInstallation.Checkpoint), ("aliases_sha256", GameInstallation.Aliases),
            ("game_assembly_sha256", GameInstallation.AssemblyHash), ("vocab_sha256", GameInstallation.Vocab),
            ("model_precision", model.Precision), ("model_sha256", model.Sha256) })
            if (h.GetProperty(key).GetString() != expected)
                throw new InvalidDataException($"本地推理服务不匹配：{key}");
        if (h.GetProperty("checkpoint_version").GetInt32() != 9799 ||
            h.GetProperty("threads").GetInt32() != 1 || h.GetProperty("obs_format").GetInt32() != 29 ||
            h.GetProperty("search_enabled").GetBoolean() || h.GetProperty("search_workers").GetInt32() != 0)
            throw new InvalidDataException("服务未提供本地 CPU 兼容模式。");
    }

    internal static string ExitHint(string runtime, string system, string original)
    {
        if (!File.Exists(Path.Combine(runtime, "onnxruntime.dll")))
            return "缺少 onnxruntime.dll，请完整解压启动器后重试。";
        string[] required = ["MSVCP140.dll", "MSVCP140_1.dll", "VCRUNTIME140.dll", "VCRUNTIME140_1.dll"];
        if (required.Any(name => !File.Exists(Path.Combine(runtime, name)) && !File.Exists(Path.Combine(system, name))))
            return "未找到完整的 Microsoft Visual C++ x64 运行库。请打开「指南」中的运行库下载页，安装或修复后重试。";
        return original;
    }

    public async Task StartAsync(ModelAsset model, string file, int? fixedPort, CancellationToken ct)
    {
        Stop();
        var native = Path.Combine(bundle, "runtime", "Slay2Pilot.Engine.exe");
        if (!File.Exists(native)) throw new FileNotFoundException("缺少本地推理引擎，请完整解压运行包。");
        int port = PickPort(fixedPort);
        var endpoint = $"http://127.0.0.1:{port}";
        var start = new ProcessStartInfo(native)
        {
            WorkingDirectory = bundle, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        foreach (var arg in new[] { "--port", port.ToString(), "--model", file,
                                    "--precision", model.Precision })
            start.ArgumentList.Add(arg);
        start.Environment["OMP_NUM_THREADS"] = "1";
        startedUtc = DateTime.UtcNow;
        var process = new Process { StartInfo = start };
        string lastError = "";
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) Interlocked.Exchange(ref lastError, e.Data[..Math.Min(300, e.Data.Length)]);
        };
        try
        {
            process.Start();
            child = process;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed < TimeSpan.FromSeconds(45))
            {
                ct.ThrowIfCancellationRequested();
                if (process.HasExited)
                {
                    await process.WaitForExitAsync(ct);
                    string detail = OperatingSystem.IsWindows()
                        ? ExitHint(Path.GetDirectoryName(native)!, Environment.SystemDirectory, lastError)
                        : lastError;
                    throw new InvalidOperationException($"推理服务已退出 ({process.ExitCode})。{detail}");
                }
                try
                {
                    using var response = await Http.GetAsync(endpoint + "/health", ct);
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        using var health = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
                        CheckHealth(health.RootElement, model);
                        if (process.HasExited) throw new InvalidOperationException("推理服务已退出。");
                        Endpoint = endpoint;
                        modelSha = model.Sha256;
                        return;
                    }
                }
                catch (HttpRequestException) { }
                catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
                await Task.Delay(180, ct);
            }
            throw new TimeoutException("等待本地推理服务超时。" + lastError);
        }
        catch
        {
            if (child != null) Stop(); else process.Dispose();
            throw;
        }
    }

    public void Stop()
    {
        Endpoint = "";
        var service = Interlocked.Exchange(ref child, null);
        if (service == null) return;
        using (service)
        {
            try
            {
                if (!service.HasExited)
                {
                    service.Kill(entireProcessTree: true);
                    service.WaitForExit(500);
                }
            }
            catch (InvalidOperationException) { }
        }
    }
    public void Dispose() => Stop();
}
