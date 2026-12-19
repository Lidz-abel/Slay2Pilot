namespace StsLab;

// Only aggregate figures go into the Mod's last-result file. No run seed, input
// history, account identifier, or game save is needed to display this panel.
internal sealed record RunSummary
{
    public bool Victory { get; init; }
    public bool Abandoned { get; init; }
    public bool Practice { get; init; }
    public bool Partial { get; init; }
    public int Ascension { get; init; }
    public int Floor { get; init; }
    public int EliteKills { get; init; }
    public int MonsterKills { get; init; }
    public int BossKills { get; init; }
    public int Gold { get; init; }
    public int GoldGained { get; init; }
    public int Hp { get; init; }
    public int MaxHp { get; init; }
    public long Seconds { get; init; }
    public int Decisions { get; init; }
    public int AutoActions { get; init; }
    public string ModelPrecision { get; init; } = "";
    public DateTimeOffset CompletedUtc { get; init; }
    public int Interventions { get; init; }
    public double MeanInferenceMs { get; init; }
}
