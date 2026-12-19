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
    private DateTime updated;
    private List<RunReport> data = [];

    public IReadOnlyList<RunReport> Read()
    {
        try
        {
            if (!File.Exists(file)) return [];
            DateTime stamp = File.GetLastWriteTimeUtc(file);
            if (updated == stamp) return data;
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length > 512 * 1024) stream.Seek(-512 * 1024, SeekOrigin.End);
            using var reader = new StreamReader(stream);
            var entries = new List<RunReport>();
            while (reader.ReadLine() is string line)
            {
                if (line.Length is < 2 or > 8192) continue;
                try
                {
                    var run = JsonSerializer.Deserialize<RunReport>(line, Storage.Json);
                    if (run is { Floor: >= 0, Seconds: >= 0, MaxHp: > 0, Hp: >= 0 }
                        && DateTimeOffset.TryParse(run.CompletedUtc, out _))
                        entries.Add(run);
                }
                catch (JsonException) { /* Ignore a partial write and retry on the next change. */ }
            }
            data = entries.TakeLast(100).Reverse().ToList();
            updated = stamp;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return data;
    }
}
