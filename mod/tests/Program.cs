using Slay2Pilot.Bridge;
using System.Text.Json;
using StsLab;

int passed = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    passed++;
}

void Reject(Action action, string name)
{
    try { action(); }
    catch (InvalidOperationException) { passed++; return; }
    throw new Exception("Incorrectly accepted " + name);
}

var cfg = JsonSerializer.Deserialize<Dictionary<string, string>>(
    File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "bridge-config.json")))!;
Reject(() => BridgeHealth.ValidateConfig(cfg), "unbound template");
cfg["model_sha256"] = new string('a', 64);
foreach (string bad in new[] { "https://127.0.0.1:19090", "http://localhost:19090", "http://0.0.0.0:19090",
                               "http://127.0.0.1:80", "http://127.0.0.1:19090/redirect", "http://127.0.0.1:65536" })
    Reject(() => BridgeHealth.ValidateConfig(new Dictionary<string, string>(cfg) { ["endpoint"] = bad }), bad);
foreach (string key in new[] { "checkpoint_sha256", "model_precision", "model_sha256", "primary_tier", "weights" })
    Reject(() => BridgeHealth.ValidateConfig(new Dictionary<string, string>(cfg) { [key] = "unknown" }), key);

object Option(int i, double p) => new { action = i, policy_probability = p };
var state = new string('c', 64);
foreach (string precision in new[] { "fp32", "int8" })
{
    cfg["model_precision"] = precision;
    cfg["model_sha256"] = new string(precision == "fp32" ? 'a' : 'b', 64);
    var health = new Dictionary<string, object>
    {
        ["status"] = "ready", ["protocol"] = "stslab-policy-v1", ["game_version"] = "v0.115.0",
        ["character"] = "IRONCLAD", ["mode"] = "run", ["device"] = "cpu", ["obs_format"] = 29,
        ["threads"] = 1, ["search_workers"] = 0, ["search_scope"] = "none", ["search_enabled"] = false,
        ["checkpoint_version"] = 9799, ["tier"] = "fast", ["weights"] = "ema"
    };
    foreach (string key in new[] { "vocab_sha256", "aliases_sha256", "game_assembly_sha256",
                                   "checkpoint_sha256", "model_precision", "model_sha256" }) health[key] = cfg[key];
    BridgeHealth.Validate(JsonSerializer.SerializeToElement(health), cfg);
    foreach (string key in new[] { "model_sha256", "model_precision", "vocab_sha256", "game_assembly_sha256" })
        Reject(() => BridgeHealth.Validate(JsonSerializer.SerializeToElement(
            new Dictionary<string, object>(health) { [key] = "mismatch" }), cfg), "service " + key);

    var reply = new Dictionary<string, object>
    {
        ["request_id"] = 1, ["state_id"] = state, ["action"] = 1, ["tier"] = "fast",
        ["inference_ms"] = 4.2, ["search_enabled"] = false, ["model_precision"] = precision,
        ["model_sha256"] = cfg["model_sha256"], ["checkpoint_sha256"] = cfg["checkpoint_sha256"],
        ["policy_probabilities"] = new[] { .05, .50, .30, .15 },
        ["alternatives"] = new[] { Option(1, .50), Option(2, .30), Option(3, .15) }
    };
    PolicyReply Read(Dictionary<string, object> value, int n = 4) =>
        PolicyReply.Parse(JsonSerializer.SerializeToElement(value), cfg, n);
    var parsed = Read(reply);
    Check(parsed.Action == 1 && parsed.Probability(0) == .05 &&
          parsed.Alternatives.Select(o => o.Action).SequenceEqual(new[] { 2, 3 }), precision + " ranked alternatives");
    void RejectField(string key, object incorrect) => Reject(() => Read(new(reply) { [key] = incorrect }), key);
    RejectField("action", 0);
    RejectField("model_sha256", new string('0', 64));
    RejectField("search_enabled", true);
    RejectField("inference_ms", -1);
    RejectField("policy_probabilities", new[] { 1d });
    RejectField("policy_probabilities", new[] { -.05, .60, .30, .15 });
    RejectField("policy_probabilities", new[] { .05, .50, .30, .25 });
    RejectField("alternatives", new[] { Option(1, .50), Option(2, .30), Option(0, .05) });
    RejectField("alternatives", new[] { Option(1, .50), Option(2, .30), Option(2, .30) });
    var tie = Read(new(reply) { ["policy_probabilities"] = new[] { .5, .5 },
                                 ["alternatives"] = new[] { Option(1, .5), Option(0, .5) } }, 2);
    Check(tie.Action == 1 && tie.Alternatives.Single().Action == 0, "tied probabilities");
}
Check(PolicyReply.Percent(.83004) == "83.0%" && PolicyReply.Percent(.0001) == "<0.1%" &&
      PolicyReply.Percent(null) == "—", "small vs missing probabilities");

var gate = new DecisionGate();
void Offer(string id)
{
    gate.Observe(id);
    var ticket = gate.Request();
    Check(gate.Accept(ticket.requestId, ticket.revision, id, 1, 3), "accept " + id);
}
Offer(state);
Check(!gate.Automatic && gate.Take(state, 3) == null, "default advice only");
Check(gate.ArmStep() && gate.Take("different", 3) == null && gate.Take(state, 2) == null &&
      gate.Take(state, 3) is { Source: "step", Action: 1 } && gate.Take(state, 3) == null, "step requires fresh state");
Offer("player");
Check(gate.Select(gate.Shown!.Value, 0) && gate.ArmSelection(gate.Shown!.Value)
      && gate.Take("player", 3) is { Source: "player", Action: 0, Recommended: 1 }, "explicit alternative");
Offer("auto");
gate.StartAutomatic();
Check(gate.Take("auto", 3) is { Source: "auto", Action: 1 } && gate.Take("auto", 3) == null, "automatic once");
gate.Observe("waiting");
var pending = gate.Request();
gate.Pause();
Check(!gate.Automatic && !gate.Accept(pending.requestId, pending.revision, pending.stateId, 1, 3), "pause discards reply");
Offer("cancel");
gate.ArmStep();
gate.Pause();
Check(gate.Take("cancel", 3) == null, "pause revokes step");
foreach (var source in new[] { DecisionGate.PauseSource.GameInput, DecisionGate.PauseSource.PauseButton,
                               DecisionGate.PauseSource.AutoOff, DecisionGate.PauseSource.Refresh })
{
    Offer("manual stop " + source);
    gate.StartAutomatic();
    Check(gate.Pause(source) && !gate.Automatic && gate.Shown == null &&
          !gate.Pause(source) && !gate.Pause(DecisionGate.PauseSource.GameInput),
          source + " counts exactly one takeover, subsequent input counts none");
}
Offer("fault");
gate.StartAutomatic();
Check(!gate.Pause() && !gate.Automatic, "system pause never counts as player takeover");
Offer("cancel step");
Check(gate.ArmStep() && !gate.Pause(DecisionGate.PauseSource.PauseButton) && !gate.Armed,
      "revoking a single step is not an autoplay intervention");

var now = DateTimeOffset.UnixEpoch;
var dispatch = new DispatchTracker();
var nested = new TaskCompletionSource();
dispatch.Begin("parent", nested.Task, now);
Check(dispatch.WaitingForChange(null) && dispatch.WaitingForChange("parent") &&
      dispatch.TimedOut(now.AddSeconds(10)), "animation and duplicate suppression");
Check(!dispatch.WaitingForChange("choice") && !dispatch.TimedOut(now.AddSeconds(15)), "nested choice");
dispatch.NewRun();
nested.SetException(new IOException("old run"));
Check(dispatch.Poll(now).Single() is { PreviousRun: true, Error: IOException }, "old completion isolated");
var watchdog = new CaptureWatchdog();
Check(!watchdog.Observe(true, false, now) && watchdog.Observe(true, false, now.AddSeconds(30)) &&
      !watchdog.Observe(true, true, now.AddSeconds(31)), "waiting timeout");
Check(watchdog.ObserveFailure(true, "shop", now) == (false, true) &&
      watchdog.ObserveFailure(true, "shop", now.AddMilliseconds(250)) == (false, false) &&
      watchdog.ObserveFailure(true, "selection", now.AddMilliseconds(750)) == (false, true) &&
      watchdog.ObserveFailure(true, "shop", now.AddMilliseconds(1200)) == (true, true),
      "alternating exceptions cannot extend the 1.2s grace period");
watchdog.StopWaiting();
Check(watchdog.ObserveFailure(false, "shop", now.AddSeconds(2)) == (true, false),
      "pausing retains the error status and suppresses duplicate log entries");
Check(!watchdog.Observe(false, true, now.AddSeconds(3)) &&
      watchdog.ObserveFailure(true, "shop", now.AddSeconds(4)) == (false, true),
      "a recovered decision starts a fresh error streak");
watchdog.Reset();
Check(!watchdog.Observe(true, false, now) &&
      watchdog.ObserveFailure(true, "shop", now.AddSeconds(30)) == (true, true),
      "a first exception at the waiting deadline also expires");
watchdog.Reset();
Check(!watchdog.ObserveFailure(true, "shop", now).Expired &&
      !watchdog.Observe(true, true, now.AddMilliseconds(500)) &&
      !watchdog.ObserveFailure(true, "selection", now.AddSeconds(2)).Expired,
      "new runs and successful reads tolerate brief independent transitions");

// A restarted desktop host rejects the previous process's handshake. Poll
// while idle too, and never bring back a stale approval after a disconnect.
var firstEngine = new EngineSession(Guid.NewGuid());
var secondEngine = new EngineSession(Guid.NewGuid());
Reject(() => EngineSession.Read(JsonSerializer.SerializeToElement(new { })), "missing engine identity");
Reject(() => EngineSession.Read(JsonSerializer.SerializeToElement(new { engine_instance = Guid.Empty })), "empty engine identity");
Check(!firstEngine.IsAlive && !default(EngineSession).IsAlive, "absent session is unavailable");
using (firstEngine.Hold())
{
    var snapshot = EngineSession.Read(JsonSerializer.SerializeToElement(new { engine_instance = firstEngine.Id }));
    Check(snapshot == firstEngine && snapshot.IsAlive && snapshot.IsAlive, "same process stays live across repeated probes");
}
using (secondEngine.Hold())
    Check(secondEngine.IsAlive && !firstEngine.IsAlive, "replacement cannot keep the previous session alive");

var pulse = new ServicePulse();
var firstPing = pulse.Begin(0, true)!.Value;
Check(pulse.Begin(20_000) == null && pulse.Begin(20_000, true) == null, "one outstanding health check");
Check(pulse.Finish(firstPing, 20_010, true) && pulse.Begin(25_009) == null, "healthy interval");
var heartbeat = pulse.Begin(25_010)!.Value;
Check(pulse.Finish(heartbeat, 25_020, false) && pulse.Begin(27_519) == null, "retry interval");
var retry = pulse.Begin(27_520)!.Value;
Check(pulse.Finish(retry, 27_540, true), "automatic reconnect without a gameplay decision");
var stale = pulse.Begin(27_550, true)!.Value;
pulse.Disconnect(27_560);
Check(!pulse.Finish(stale, 27_590, true), "a failed request invalidates the in-flight health reply");
var finalPing = pulse.Begin(30_060)!.Value;
pulse.Close();
Check(!pulse.Finish(finalPing, 30_070, true) && pulse.Begin(40_000, true) == null, "shutdown closes the heartbeat");

var temp = Directory.CreateTempSubdirectory("slay2pilot-test-");
try
{
    string file(string name) => Path.Combine(temp.FullName, "Slay2Pilot", name);
    DesktopFiles.Handshake(cfg, temp.FullName);
    File.SetLastWriteTimeUtc(file("handshake.json"), now.UtcDateTime);
    DesktopFiles.Handshake(cfg, temp.FullName);
    Check(File.GetLastWriteTimeUtc(file("handshake.json")) > now.UtcDateTime.AddMinutes(1),
          "refresh handshake for a new engine at the same endpoint");
    cfg["endpoint"] = "http://127.0.0.1:31711";
    DesktopFiles.Handshake(cfg, temp.FullName);
    var handshake = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(file("handshake.json")))!;
    Check(handshake.Count == 2 && handshake["endpoint"] == cfg["endpoint"] &&
          handshake["model_sha256"] == cfg["model_sha256"], "latest handshake only");
    var result = new RunSummary { Victory = true, Ascension = 10, MaxHp = 80, Hp = 37,
        ModelPrecision = "int8", CompletedUtc = now };
    DesktopFiles.AppendSummary(result, temp.FullName);
    DesktopFiles.AppendSummary(result with { Victory = false }, temp.FullName);
    var history = File.ReadAllLines(file("history.jsonl"));
    Check(history.Length == 2 && JsonSerializer.Deserialize<RunSummary>(history[0]) == result &&
          JsonSerializer.Deserialize<RunSummary>(history[1])!.Victory == false, "aggregate local run history");
    var historyPath = file("history.jsonl");
    var complete = JsonSerializer.Serialize(result);
    var next = result with { CompletedUtc = now.AddMinutes(1), ModelPrecision = "fp32" };
    foreach (string prior in new[] { complete, complete + "\r\n" + complete[..20], complete + "\r" })
    {
        File.WriteAllText(historyPath, prior);
        DesktopFiles.AppendSummary(next, temp.FullName);
        Check(File.ReadAllText(historyPath) == prior + "\n" + JsonSerializer.Serialize(next) + "\n",
            "keep original history and give the new result its own line");
    }
}
finally { temp.Delete(recursive: true); }

Console.WriteLine($"Passed {passed} Slay2Pilot mod checks.");
