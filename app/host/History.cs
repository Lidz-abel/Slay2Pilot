using System.IO;
using System.Text.Json;

namespace Slay2Pilot;

internal sealed record RunReport(
    string CompletedUtc, bool Victory, bool Abandoned, bool Practice, bool Partial, int Ascension,
    int Floor, int EliteKills, int MonsterKills, int BossKills, int Gold, int GoldGained,
    int Hp, int MaxHp, long Seconds, int Decisions, int AutoActions, int Interventions,
    double MeanInferenceMs, string ModelPrecision);

internal sealed class History(string home)
{
    private readonly string file = Path.Combine(home, "history.jsonl");
    // Missing fields must not turn into a defeat or invented zero counters.
    private static readonly JsonSerializerOptions ReportJson = new()
    {
        PropertyNameCaseInsensitive = true,
        RespectRequiredConstructorParameters = true
    };
    private (DateTime Updated, long Bytes)? lastRead;
    private List<RunReport> data = [];

    public IReadOnlyList<RunReport> Read()
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists)
            {
                lastRead = null;
                return data = [];
            }
            var stamp = (info.LastWriteTimeUtc, info.Length);
            if (lastRead == stamp) return data;
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length > 512 * 1024) stream.Seek(-512 * 1024, SeekOrigin.End);
            using var reader = new StreamReader(stream);
            var entries = new List<RunReport>();
            while (reader.ReadLine() is string line)
            {
                if (line.Length is < 2 or > 8192) continue;
                try
                {
                    var run = JsonSerializer.Deserialize<RunReport>(line, ReportJson);
                    if (run is { Ascension: >= 0 and <= 10, Floor: >= 0, Seconds: >= 0 and <= 9_007_199_254_740_991,
                            MaxHp: > 0, Hp: >= 0, Gold: >= 0, GoldGained: >= 0, EliteKills: >= 0,
                            MonsterKills: >= 0, BossKills: >= 0, Decisions: >= 0, AutoActions: >= 0,
                            Interventions: >= 0, MeanInferenceMs: >= 0, ModelPrecision: "fp32" or "int8" }
                        && run.Hp <= run.MaxHp && !(run.Victory && run.Abandoned)
                        && double.IsFinite(run.MeanInferenceMs)
                        && DateTimeOffset.TryParse(run.CompletedUtc, out _))
                        entries.Add(run);
                }
                catch (JsonException) { /* Ignore a partial write and retry on the next change. */ }
            }
            data = entries.TakeLast(100).Reverse().ToList();
            lastRead = stamp;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return data;
    }
}
