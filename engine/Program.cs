using Slay2Pilot.Bridge;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;

var argsMap = new Dictionary<string, string>();
for (int i = 0; i + 1 < args.Length; i += 2)
    argsMap.Add(args[i], args[i + 1]);
if (args.Length != 6 || !int.TryParse(argsMap.GetValueOrDefault("--port"), out int port)
    || port is < 1024 or > 65535 || !argsMap.TryGetValue("--model", out var file)
    || !argsMap.TryGetValue("--precision", out var precision) || precision is not ("fp32" or "int8"))
    throw new ArgumentException("Expected --port PORT --model FILE --precision fp32|int8");

const string Checkpoint = "328976d62343fa4defb523791283fe5056fdffd569499238ec42616cd8f4df59";
const string Game = "395dc11003ea6abed934d9ce13cec62c151715b30399a0d7805978a4e3bdbbf0";
const string Vocab = "8be1a9926206798344896d5830ff55dc54200ca1d67a7c9794dd6119a5890903";
const string Aliases = "9d76e3b2eacbeb2dba032553c3f53b4532ea8b2aa2f2cb6e273cdd874a3dce78";
const string Protocol = "stslab-policy-v1", GameVersion = "v0.115.0";
var modelBytes = File.ReadAllBytes(file);
string modelHash = Convert.ToHexStringLower(SHA256.HashData(modelBytes));
using var options = new Microsoft.ML.OnnxRuntime.SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1 };
options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
using var session = new InferenceSession(modelBytes, options);
modelBytes = [];
var meta = session.ModelMetadata.CustomMetadataMap;
if (meta["checkpoint_sha256"] != Checkpoint || meta["game_version"] != GameVersion ||
    meta["precision"] != precision || meta["obs_format"] != "29" ||
    !session.InputNames.SequenceEqual(Frame.InputNames) || !session.OutputNames.SequenceEqual(["probabilities"]))
    throw new InvalidDataException("Incompatible model identity or observation contract.");

var builder = WebApplication.CreateSlimBuilder();
builder.Configuration.Sources.Clear();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(server => {
    server.Listen(IPAddress.Loopback, port);
    server.Limits.MaxRequestBodySize = 3_000_000;
    server.Limits.MaxConcurrentConnections = 8;
    server.AddServerHeader = false;
});
var app = builder.Build();
var instance = new EngineSession(Guid.NewGuid());
using var lifetime = instance.Hold();
using var queue = new SemaphoreSlim(1, 1);
long requests = 0;
app.Use(async (context, next) =>
{
    if (context.Request.Headers.ContainsKey("Origin") ||
        context.Request.Host.Host != "127.0.0.1" || context.Request.Host.Port != port)
    {
        context.Response.StatusCode = 403;
        return;
    }
    await next();
});
app.MapGet("/health", () => new {
    engine_instance = instance.Id, status = "ready", protocol = Protocol, game_version = GameVersion, obs_format = 29,
    character = "IRONCLAD", mode = "run", tier = "fast", device = "cpu", threads = 1,
    weights = "ema", checkpoint_version = 9799, checkpoint_sha256 = Checkpoint,
    game_assembly_sha256 = Game, vocab_sha256 = Vocab, aliases_sha256 = Aliases,
    model_precision = precision, model_sha256 = modelHash, requests = Interlocked.Read(ref requests),
    search_enabled = false, search_workers = 0, search_scope = "none"
});

app.MapPost("/recommend", async (HttpRequest request, CancellationToken cancellation) =>
{
    if (!request.HasJsonContentType()) return Results.StatusCode(415);
    if (!await queue.WaitAsync(0, cancellation)) return Results.StatusCode(429);
    try
    {
        var clock = Stopwatch.StartNew();
        using var document = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellation);
        var body = document.RootElement;
        string? Text(string key) => body.GetProperty(key).GetString();
        if (Text("protocol") != Protocol || Text("game_version") != GameVersion ||
            Text("game_assembly_sha256") != Game || Text("vocab_sha256") != Vocab ||
            Text("aliases_sha256") != Aliases || Text("tier") != "fast" ||
            !body.GetProperty("request_id").TryGetInt64(out var id) || id < 0)
            return Results.BadRequest("Incompatible request");
        var raw = body.GetProperty("frame_base64").GetBytesFromBase64();
        var state = Convert.ToHexStringLower(SHA256.HashData(raw));
        if (Text("state_id") != state) return Results.BadRequest("State mismatch");
        var probabilities = Frame.Predict(raw, session);
        var best = Enumerable.Range(0, probabilities.Length)
            .OrderByDescending(i => probabilities[i]).Take(3)
            .Select(i => new { action = i, policy_probability = probabilities[i] }).ToArray();
        Interlocked.Increment(ref requests);
        return Results.Json(new {
            engine_instance = instance.Id, request_id = id, state_id = state, action = best[0].action, policy_action = best[0].action,
            checkpoint_sha256 = Checkpoint, model_precision = precision, model_sha256 = modelHash,
            tier = "fast", requested_tier = "fast", search_enabled = false,
            inference_ms = clock.Elapsed.TotalMilliseconds, policy_probabilities = probabilities, alternatives = best
        });
    }
    catch (Exception e) when (e is InvalidDataException or FormatException or JsonException
        or InvalidOperationException or KeyNotFoundException or ArgumentException or OnnxRuntimeException)
    {
        return Results.BadRequest("Invalid public observation");
    }
    finally { queue.Release(); }
});
await app.RunAsync();
