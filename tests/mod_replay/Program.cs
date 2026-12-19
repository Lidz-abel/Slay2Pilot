// Load the actual public Mod assembly. No Godot scene, game session, saved
// trajectory, account data or cloud endpoint is required for reply validation.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using StsLab;

static string Digest(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
static void Require(bool ok, string description)
{
    if (!ok) throw new InvalidDataException(description);
}
if (args.Length != 1) throw new ArgumentException("Provide a private directory of frame-*.bin files");
var frames = Directory.GetFiles(args[0], "frame-*.bin").Order(StringComparer.Ordinal).ToArray();
Require(frames.Length > 0, "No v29 frames to replay");
const string bundle = "artifacts/mod/public/StsLabMod/";
var modHash = Digest(File.ReadAllBytes(typeof(PolicyReply).Assembly.Location));
Require(modHash == Digest(File.ReadAllBytes(bundle + "StsLabMod.dll")), "Stale Mod DLL in test output");
var config = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllBytes(bundle + "bridge-config.json"))!;
using var manifest = JsonDocument.Parse(File.ReadAllBytes("artifacts/model/models.json"));
const string engine = "engine/bin/Release/net9.0/Slay2Pilot.Engine.dll";
Require(File.Exists(engine), "Build the local engine in Release mode first");
var results = new List<object>();
string? corpus = null;
foreach (var precision in new[] { "fp32", "int8" })
{
    var model = $"artifacts/model/slay2pilot-v9799-{precision}.onnx";
    var entry = manifest.RootElement.GetProperty("models").EnumerateArray()
        .Single(row => row.GetProperty("precision").GetString() == precision);
    var hash = Digest(File.ReadAllBytes(model));
    Require(hash == entry.GetProperty("sha256").GetString(), "ONNX digest mismatch");
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    config["endpoint"] = $"http://127.0.0.1:{port}";
    config["model_precision"] = precision;
    config["model_sha256"] = hash;
    var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
    foreach (var arg in new[] { engine, "--precision", precision, "--port", port.ToString(), "--model", model })
        start.ArgumentList.Add(arg);
    using var process = Process.Start(start) ?? throw new IOException("Failed to start the CPU engine");
    try
    {
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            { BaseAddress = new(config["endpoint"]), Timeout = TimeSpan.FromSeconds(8) };
        for (int attempt = 0; ; attempt++)
        {
            Require(!process.HasExited, "The local engine exited before the handshake");
            try
            {
                BridgeHealth.Validate(await http.GetFromJsonAsync<JsonElement>("/health"), config);
                break;
            }
            catch (HttpRequestException) when (attempt < 240) { await Task.Delay(100); }
        }
        using var sequence = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int count = 0;
        foreach (var file in frames)
        {
            Require(new FileInfo(file).Length is >= 140 and <= 2_000_000, "Invalid observation length");
            var raw = File.ReadAllBytes(file);
            Require(BinaryPrimitives.ReadInt32LittleEndian(raw) == 29, "Expected v29");
            var legal = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(12));
            var id = Digest(raw);
            sequence.AppendData(Convert.FromHexString(id));
            var request = new
            {
                protocol = "stslab-policy-v1", game_version = "v0.115.0", tier = "fast",
                request_id = ++count, state_id = id, frame_base64 = Convert.ToBase64String(raw),
                include_probabilities = true, vocab_sha256 = config["vocab_sha256"],
                aliases_sha256 = config["aliases_sha256"], game_assembly_sha256 = config["game_assembly_sha256"]
            };
            using var response = await http.PostAsJsonAsync("/recommend", request);
            response.EnsureSuccessStatusCode();
            var result = PolicyReply.Parse(await response.Content.ReadFromJsonAsync<JsonElement>(), config, legal);
            Require(result.StateId == id && result.RequestId == count, $"Stale reply at frame {count}");
        }
        var sequenceHash = Convert.ToHexStringLower(sequence.GetHashAndReset());
        Require(corpus == null || sequenceHash == corpus, "Observations changed between model runs");
        corpus = sequenceHash;
        results.Add(new { precision, accepted_frames = count, model_sha256 = hash });
    }
    finally
    {
        if (!process.HasExited) process.Kill();
        await process.WaitForExitAsync();
    }
}
Console.WriteLine(JsonSerializer.Serialize(new { mod_sha256 = modHash, sequence_sha256 = corpus, results },
    new JsonSerializerOptions { WriteIndented = true }));
