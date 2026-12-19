using System.Globalization;
using System.Text.Json;

namespace StsLab;

public static class BridgeHealth
{
    private const string SourceModel = "328976d62343fa4defb523791283fe5056fdffd569499238ec42616cd8f4df59";

    public static void ValidateConfig(IReadOnlyDictionary<string, string> config)
    {
        if (!Uri.TryCreate(config["endpoint"], UriKind.Absolute, out var uri) ||
            uri.Port is < 1024 or > 65535 || config["endpoint"] != $"http://127.0.0.1:{uri.Port}")
            throw new InvalidOperationException("Expected a local Slay2Pilot endpoint");
        if (config["primary_tier"] != "fast" || config["search_scope"] != "none" ||
            config["threads"] != "1" || config["search_workers"] != "0" ||
            config["weights"] != "ema" || config["checkpoint_version"] != "9799" ||
            config["checkpoint_sha256"] != SourceModel || config["model_precision"] is not ("fp32" or "int8") ||
            config["model_sha256"].Length != 64 || !config["model_sha256"].All(Uri.IsHexDigit))
            throw new InvalidOperationException("Launch the assistant with an installed FP32 or INT8 model");
    }

    internal static void CheckModel(JsonElement response, IReadOnlyDictionary<string, string> config)
    {
        foreach (string key in new[] { "checkpoint_sha256", "model_precision", "model_sha256" })
            if (response.GetProperty(key).GetString() != config[key])
                throw new InvalidOperationException($"Unexpected model ({key})");
    }

    public static void Validate(JsonElement health, IReadOnlyDictionary<string, string> config)
    {
        ValidateConfig(config);
        CheckModel(health, config);
        void Text(string key, string expected)
        {
            if (health.GetProperty(key).GetString() != expected)
                throw new InvalidOperationException($"Service mismatch ({key})");
        }
        Text("status", "ready");
        Text("protocol", "stslab-policy-v1");
        Text("game_version", "v0.115.0");
        Text("character", "IRONCLAD");
        Text("mode", "run");
        Text("tier", "fast");
        Text("device", "cpu");
        foreach (string key in new[] { "vocab_sha256", "aliases_sha256", "game_assembly_sha256", "weights", "search_scope" })
            Text(key, config[key]);
        foreach (string key in new[] { "threads", "search_workers", "checkpoint_version" })
            if (health.GetProperty(key).GetInt32().ToString(CultureInfo.InvariantCulture) != config[key])
                throw new InvalidOperationException($"Service mismatch ({key})");
        if (health.GetProperty("obs_format").GetInt32() != 29 || health.GetProperty("search_enabled").GetBoolean())
            throw new InvalidOperationException("Incompatible local assistant profile");
    }
}

public sealed record PolicyReply(long RequestId, string StateId, int Action, double InferenceMs,
    IReadOnlyList<PolicyReply.Option> Alternatives, IReadOnlyList<double> Probabilities)
{
    public readonly record struct Option(int Action, double Probability);
    public double? Probability(int i) => (uint)i < (uint)Probabilities.Count ? Probabilities[i] : null;

    public static string Percent(double? p) => p switch
    {
        null => "—",
        > 0 and < 0.0005 => "<0.1%",
        > 0.9995 and < 1 => ">99.9%",
        _ => (100 * p.Value).ToString("0.0", CultureInfo.InvariantCulture) + "%"
    };

    public static PolicyReply Parse(JsonElement value, IReadOnlyDictionary<string, string> config, int legalCount)
    {
        BridgeHealth.CheckModel(value, config);
        if (value.GetProperty("tier").GetString() != "fast" || value.GetProperty("search_enabled").GetBoolean()
            || value.TryGetProperty("search", out _))
            throw new InvalidOperationException("Unexpected inference mode");
        long request = value.GetProperty("request_id").GetInt64();
        string state = value.GetProperty("state_id").GetString() ?? "";
        int action = value.GetProperty("action").GetInt32();
        double ms = value.GetProperty("inference_ms").GetDouble();
        if (request < 0 || state.Length != 64 || !state.All(Uri.IsHexDigit) || legalCount is < 1 or > 4096 ||
            action < 0 || action >= legalCount || !double.IsFinite(ms) || ms < 0)
            throw new InvalidOperationException("Malformed recommendation");

        var rows = value.GetProperty("policy_probabilities");
        if (rows.GetArrayLength() != legalCount)
            throw new InvalidOperationException("Candidate count mismatch");
        var p = rows.EnumerateArray().Select(v => v.GetDouble()).ToArray();
        if (p.Any(v => !double.IsFinite(v) || v < 0 || v > 1) || Math.Abs(p.Sum() - 1) > 1e-5 ||
            p[action] < p.Max())
            throw new InvalidOperationException("Invalid distribution or recommended action");

        var top = value.GetProperty("alternatives");
        if (top.GetArrayLength() != Math.Min(3, legalCount))
            throw new InvalidOperationException("Missing ranked recommendations");
        var ranked = new List<Option>(3);
        foreach (var item in top.EnumerateArray())
        {
            int i = item.GetProperty("action").GetInt32();
            double probability = item.GetProperty("policy_probability").GetDouble();
            if ((uint)i >= legalCount || !double.IsFinite(probability) || Math.Abs(p[i]-probability) > 1e-6 ||
                ranked.Any(o => o.Action == i) || (ranked.Count == 0 ? i != action : p[i] > ranked[^1].Probability))
                throw new InvalidOperationException("Inconsistent recommendation ordering");
            ranked.Add(new(i, p[i]));
        }
        if (Enumerable.Range(0, legalCount).Any(i => p[i] > ranked[^1].Probability && !ranked.Any(o => o.Action == i)))
            throw new InvalidOperationException("Missing higher-ranked recommendation");
        return new(request, state, action, ms, ranked.Skip(1).ToArray(), p);
    }
}
