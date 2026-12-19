using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Slay2Pilot;

// An isolated diagnostic with synthetic public v29 inputs. No game state, Steam,
// Mod installation, active engine or player commands participate in the check.
internal static class InferenceCheck
{
    internal static byte[] Fixture(int count)
    {
        if (count is not (1 or 3 or 5)) throw new ArgumentOutOfRangeException(nameof(count));
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        void Row(params int[] fields) { foreach (int field in fields) writer.Write(field); }
        var header = new int[34];
        header[0] = 29;
        header[1] = header[11] = 1;
        header[2] = header[3] = count;
        Row(header);
        for (int i = 0; i < count; i++) Row(i == 0 ? 1 : 2, 10 + i, 0, -1, 0);
        writer.Write(new byte[count * 32 * sizeof(float)]);
        for (int i = 0; i < count; i++) Row(i + 1, i, -1, i + 12, 0);
        writer.Write(new byte[count * 20 * sizeof(float)]);
        var labels = JsonSerializer.SerializeToUtf8Bytes(Enumerable.Range(0, count).Select(i => $"test-{i}"));
        writer.Write(labels.Length);
        writer.Write(labels);
        return stream.ToArray();
    }

    // Values from the release ONNX exports on the synthetic inputs above.
    // Only explicit diagnostics compare these numbers. Launch never depends on them.
    private static double[] Expected(string precision, int count) => (precision, count) switch
    {
        ("fp32" or "int8", 1) => [1.0],
        ("fp32", 3) => [0.1583560, 0.7720966, 0.0695474],
        ("int8", 3) => [0.1569738, 0.7737519, 0.0692743],
        ("fp32", 5) => [0.0032074, 0.0239047, 0.0010043, 0.0005277, 0.9713559],
        ("int8", 5) => [0.0031857, 0.0241434, 0.0010041, 0.0005221, 0.9711447],
        _ => throw new InvalidDataException("无法识别自检模型或样本。")
    };

    internal static void Validate(JsonElement result, ModelAsset model, int count, string state, Guid instance)
    {
        var values = result.GetProperty("policy_probabilities").EnumerateArray().Select(x => x.GetDouble()).ToArray();
        var expected = Expected(model.Precision, count);
        int action = result.GetProperty("action").GetInt32();
        if (instance == Guid.Empty || result.GetProperty("engine_instance").GetGuid() != instance ||
            result.GetProperty("model_precision").GetString() != model.Precision ||
            result.GetProperty("model_sha256").GetString() != model.Sha256 ||
            result.GetProperty("checkpoint_sha256").GetString() != GameInstallation.Checkpoint ||
            result.GetProperty("request_id").GetInt32() != count || result.GetProperty("state_id").GetString() != state ||
            result.GetProperty("search_enabled").GetBoolean() || result.GetProperty("policy_action").GetInt32() != action ||
            values.Length != count || action < 0 || action >= count || values[action] != values.Max() ||
            values.Any(p => !double.IsFinite(p) || p < 0 || p > 1) || Math.Abs(values.Sum() - 1) > 1e-5 ||
            values.Where((p, i) => Math.Abs(p - expected[i]) > 0.0002).Any())
            throw new InvalidDataException("本机自检结果异常，请核对模型与启动器是否匹配。");
    }

    public static async Task RunAsync(ModelAsset model, string file, CancellationToken ct, string? root = null)
    {
        using var probe = new LocalEngine(root);
        await probe.StartAsync(model, file, null, ct);
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        {
            BaseAddress = new Uri(probe.Endpoint), Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 65536
        };
        using var status = JsonDocument.Parse(await http.GetByteArrayAsync("/health", ct));
        LocalEngine.CheckHealth(status.RootElement, model);
        var instance = status.RootElement.GetProperty("engine_instance").GetGuid();
        foreach (int count in new[] { 1, 3, 5 })
        {
            byte[] frame = Fixture(count);
            string state = Convert.ToHexStringLower(SHA256.HashData(frame));
            using var response = await http.PostAsJsonAsync("/recommend", new
            {
                protocol = "stslab-policy-v1", game_version = "v0.115.0", tier = "fast",
                game_assembly_sha256 = GameInstallation.AssemblyHash, vocab_sha256 = GameInstallation.Vocab,
                aliases_sha256 = GameInstallation.Aliases, request_id = count, state_id = state, frame_base64 = frame
            }, ct);
            if (!response.IsSuccessStatusCode) throw new InvalidDataException("本地引擎未能处理自检样本。请完整解压启动器后重试。");
            using var result = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            Validate(result.RootElement, model, count, state, instance);
        }
    }
}
