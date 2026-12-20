using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Slay2Pilot;

// This package-free fixture never launches Steam or touches a live installation.
var root = Directory.CreateTempSubdirectory("Slay2Pilot host checks ").FullName;
int checks = 0;
void Check(bool value, string problem)
{
    if (!value) throw new InvalidOperationException(problem);
    checks++;
}
void Reject<T>(Action action, string problem) where T : Exception
{
    try { action(); }
    catch (T) { checks++; return; }
    throw new InvalidOperationException(problem);
}
try
{
    var launcher = Directory.CreateDirectory(Path.Combine(root, "启动目录 with spaces")).FullName;
    var x86 = Directory.CreateDirectory(Path.Combine(launcher, "runtimes", "win-x86", "native")).FullName;
    File.WriteAllText(Path.Combine(x86, "WebView2Loader.dll"), "wrong architecture");
    Reject<FileNotFoundException>(() => Storage.WebViewLoaderFolder(launcher), "missing x64 WebView2 loader");
    var x64 = Directory.CreateDirectory(Path.Combine(launcher, "runtimes", "win-x64", "native")).FullName;
    File.WriteAllText(Path.Combine(x64, "WebView2Loader.dll"), "native");
    Check(Storage.WebViewLoaderFolder(launcher) == x64, "SDK loader layout");
    var localLoader = Path.Combine(launcher, "WebView2Loader.dll");
    File.WriteAllText(localLoader, "");
    Check(Storage.WebViewLoaderFolder(launcher) == x64, "empty loader at root");
    File.WriteAllText(localLoader, "local");
    Check(Storage.WebViewLoaderFolder(launcher + Path.DirectorySeparatorChar) == launcher, "prefer app-local loader");
    File.Delete(Path.Combine(x64, "WebView2Loader.dll"));
    Check(Storage.WebViewLoaderFolder(launcher) == launcher, "app-local loader only");
    var dlls = Directory.CreateDirectory(Path.Combine(root, "dll-check")).FullName;
    var system = Directory.CreateDirectory(Path.Combine(root, "system-check")).FullName;
    Check(LocalEngine.ExitHint(dlls, system, "failure").Contains("onnxruntime.dll"), "missing engine library");
    File.WriteAllText(Path.Combine(dlls, "onnxruntime.dll"), "");
    Check(LocalEngine.ExitHint(dlls, system, "failure").Contains("Visual C++"), "missing VC++ guidance");
    foreach (var dll in new[] { "MSVCP140.dll", "MSVCP140_1.dll", "VCRUNTIME140.dll", "VCRUNTIME140_1.dll" })
        File.WriteAllText(Path.Combine(system, dll), "");
    Check(LocalEngine.ExitHint(dlls, system, "failure") == "failure", "preserve unrelated error");
    var lifetime = new SteamLifetime();
    lifetime.Start(false, 0);
    Check(lifetime.Poll(false, 5000) == SteamLifetime.Stage.Waiting, "Steam startup grace");
    Check(lifetime.Poll(false, 180000) == SteamLifetime.Stage.LaunchTimeout, "Steam launch timeout");
    lifetime.Start(true, 1500);
    Check(lifetime.Poll(false, 12000) == SteamLifetime.Stage.Restarting, "allow game restart");
    Check(lifetime.Poll(true, 23000) == SteamLifetime.Stage.Playing, "game relaunched");
    Check(lifetime.Poll(false, 68000) == SteamLifetime.Stage.Exited, "eventual exit");
    lifetime.Start(false, 0);
    lifetime.Poll(false, 60_000);
    Check(!lifetime.HandshakeDelayed, "Steam startup does not count as gameplay");
    lifetime.Poll(true, 61_000);
    lifetime.Poll(true, 90_999);
    Check(!lifetime.HandshakeDelayed, "handshake grace period");
    lifetime.Poll(true, 91_000);
    Check(lifetime.HandshakeDelayed, "show activation advice after 30 seconds");
    lifetime.Poll(true, 92_000, connected: true);
    Check(!lifetime.HandshakeDelayed, "clear activation advice on handshake");
    lifetime.Poll(true, 99_000);
    lifetime.Poll(true, 129_000);
    Check(lifetime.HandshakeDelayed, "show advice after a stale handshake");
    lifetime.Poll(false, 131_000);
    Check(!lifetime.HandshakeDelayed, "hide activation advice during restart");
    lifetime.Poll(true, 135_000);
    Check(!lifetime.HandshakeDelayed, "fresh timer for restarted game");
    lifetime.Start(true, 200_000);
    lifetime.Poll(true, 230_000);
    Check(lifetime.HandshakeDelayed, "reconnect uses a new timer");
    var home = Directory.CreateDirectory(Path.Combine(root, "local user profile")).FullName;
    var bundle = Directory.CreateDirectory(Path.Combine(root, "models")).FullName;
    string modelFile = Path.Combine(bundle, "fp32.onnx");
    File.WriteAllText(modelFile, "model A");
    var fp = new ModelAsset("fp32", "fp32.onnx", 7, Storage.Digest(modelFile), null);
    var int8 = new ModelAsset("int8", "int8.onnx", 7, fp.Sha256, null);
    var catalog = Path.Combine(bundle, "manifest.json");
    void Catalog(params ModelAsset[] selected) => Storage.WriteJson(catalog, new { models = selected });
    Storage.WriteJson(catalog, new { models = new[] { new { fp.Precision, fp.File, bytes = fp.SizeBytes, fp.Sha256 } } });
    Check(new ModelStore(root, home).Get("fp32").SizeBytes == 7, "export manifest size");
    Catalog(fp with { Bytes = fp.SizeBytes + 1 });
    Reject<InvalidDataException>(() => new ModelStore(root, home), "ambiguous model size");
    Catalog(fp, int8);
    var store = new ModelStore(root, home);
    Check(store.Verified(fp) == modelFile && store.Verified(int8) == null, "bundle selection");
    Check(store.Inspect(fp) is { Installed: true, Invalid: false } &&
        store.Inspect(int8) is { Installed: false, Invalid: false }, "model readiness and missing state");
    int percent = 0;
    var imported = await store.ImportAsync(int8, modelFile, x => percent = x, default);
    Check(percent == 100 && store.Verified(int8) == imported, "import and checksum");
    File.WriteAllText(modelFile, "model B");
    File.SetLastWriteTimeUtc(modelFile, DateTime.UtcNow.AddSeconds(-10));
    Check(store.Inspect(fp) is { Installed: false, Invalid: true }, "same-size model corruption");
    File.WriteAllText(modelFile, "model A");
    File.SetLastWriteTimeUtc(modelFile, DateTime.UtcNow.AddMinutes(-1));
    Check(store.Inspect(fp) is { Installed: true, Invalid: false }, "same-size repair");
    // Even if a replacement preserves length and timestamps, launch must never trust the UI cache.
    var savedTime = File.GetLastWriteTimeUtc(modelFile);
    File.WriteAllText(modelFile, "model B");
    File.SetLastWriteTimeUtc(modelFile, savedTime);
    Check(store.Verified(fp) == null && store.Inspect(fp).Invalid, "uncached launch verification");
    File.WriteAllText(Path.Combine(bundle, int8.File), "bad");
    Check(store.Inspect(int8) is { Installed: true, Invalid: false }, "valid cache beats broken bundle");
    File.Delete(Path.Combine(bundle, int8.File));
    try
    {
        await store.ImportAsync(int8, modelFile, _ => { }, default);
        throw new InvalidOperationException("wrong digest unexpectedly accepted");
    }
    catch (InvalidDataException) { checks++; }
    Check(store.Verified(int8) == imported && store.Verified(fp) == null, "import failure preserves cache");
    Catalog(fp with { File = "../secret" });
    Reject<InvalidDataException>(() => new ModelStore(root, home), "model path traversal");
    Catalog(fp with { Url = "http://example.org/file" });
    Reject<InvalidDataException>(() => new ModelStore(root, home), "insecure download");
    Catalog(fp, fp);
    Reject<InvalidDataException>(() => new ModelStore(root, home), "ambiguous model");
    Catalog(fp, int8);
    using var busy = new TcpListener(IPAddress.Loopback, 0);
    busy.Start();
    int port = ((IPEndPoint)busy.LocalEndpoint).Port;
    Check(LocalEngine.PickPort() != port, "port collision");
    Reject<SocketException>(() => LocalEngine.PickPort(port), "claimed endpoint");
    var game = Directory.CreateDirectory(Path.Combine(root, "steamapps", "common", "Slay the Spire 2")).FullName;
    File.WriteAllText(Path.Combine(game, GameInstallation.Exe), "fixture");
    File.WriteAllText(Path.Combine(game, "SlayTheSpire2.pck"), "fixture");
    string release = Path.Combine(game, "release_info.json");
    File.WriteAllText(release, """{"version":"v0.114.0"}""");
    Reject<InvalidDataException>(() => GameInstallation.Validate(game), "wrong game version");
    Check(GameInstallation.Find(game) == game, "saved directory");
    var path = Path.GetFullPath(game);
    var text = $"\t\"path\"\t\"{path.Replace("\\", "\\\\")}\"";
    Check(GameInstallation.LibraryPaths(text).SequenceEqual([path]), "Steam library parser");
    var file = Path.Combine(home, "history.jsonl");
    var history = new History(home);
    Check(history.Read().Count == 0, "no run history yet");
    var first = new RunReport("2026-12-19T12:30:00Z", false, false, false, true, 0, 5, 1, 4, 0,
        123, 98, 0, 80, 40, 8, 5, 1, 3.25, "int8");
    var second = first with { CompletedUtc = "2026-12-19T13:00:00Z", Floor = 19, MaxHp = 72,
        Seconds = 70, Victory = true, Hp = 51, Partial = false, Ascension = 10, ModelPrecision = "fp32" };
    var pascal = JsonSerializer.Serialize(first);
    var camel = JsonSerializer.Serialize(second, Storage.Json);
    File.WriteAllLines(file, [pascal, pascal.Replace("\"Victory\":false,", ""),
        """{"CompletedUtc":"2026-12-19T13:00:00Z","Floor":19,"MaxHp":72,"Seconds":70}""",
        JsonSerializer.Serialize(second with { Abandoned = true }),
        JsonSerializer.Serialize(first with { Hp = 81 }), JsonSerializer.Serialize(first with { Gold = -1 }),
        JsonSerializer.Serialize(first with { ModelPrecision = "unknown" }), """{"invalid":""" ]);
    Check(history.Read().SequenceEqual([first]), "reject missing or inconsistent fields without inventing counters");
    File.AppendAllText(file, camel[..24]);
    var sameStamp = File.GetLastWriteTimeUtc(file);
    Check(history.Read().SequenceEqual([first]), "keep older recaps during a split write");
    File.AppendAllText(file, camel[24..]);
    File.SetLastWriteTimeUtc(file, sameStamp);
    Check(history.Read().SequenceEqual([second, first]), "refresh Pascal and camel recaps without a final newline");
    File.Delete(file);
    Check(history.Read().Count == 0, "removed run history no longer visible");
    var health = JsonSerializer.SerializeToElement(new
    {
        protocol = "stslab-policy-v1", status = "ready", game_version = "v0.115.0",
        character = "IRONCLAD", mode = "run", tier = "fast", device = "cpu", weights = "ema",
        search_scope = "none", checkpoint_sha256 = GameInstallation.Checkpoint,
        game_assembly_sha256 = GameInstallation.AssemblyHash, vocab_sha256 = GameInstallation.Vocab,
        aliases_sha256 = GameInstallation.Aliases, model_precision = "fp32", model_sha256 = fp.Sha256,
        checkpoint_version = 9799, threads = 1, obs_format = 29, search_enabled = false, search_workers = 0
    });
    LocalEngine.CheckHealth(health, fp);
    Reject<InvalidDataException>(() => LocalEngine.CheckHealth(health, int8), "precision mismatch");
    var instance = Guid.NewGuid();
    JsonElement Reply(double[] values, int action = 1) => JsonSerializer.SerializeToElement(new
    {
        engine_instance = instance, model_precision = fp.Precision, model_sha256 = fp.Sha256,
        checkpoint_sha256 = GameInstallation.Checkpoint, request_id = 3, state_id = "sample", search_enabled = false,
        policy_action = action, action, policy_probabilities = values
    });
    double[] expected = [0.158356, 0.7720966, 0.0695474];
    InferenceCheck.Validate(Reply(expected), fp, 3, "sample", instance);
    Reject<InvalidDataException>(() => InferenceCheck.Validate(Reply(expected), fp, 3, "other", instance), "stale state");
    Reject<InvalidDataException>(() => InferenceCheck.Validate(Reply(expected), fp, 3, "sample", Guid.NewGuid()), "replaced service");
    Reject<InvalidDataException>(() => InferenceCheck.Validate(Reply(expected, 0), fp, 3, "sample", instance), "wrong winner");
    Reject<InvalidDataException>(() => InferenceCheck.Validate(Reply([0.5, 0.5]), fp, 3, "sample", instance), "truncated result");
    Reject<InvalidDataException>(() => InferenceCheck.Validate(Reply([0.25, 0.5, 0.25]), fp, 3, "sample", instance), "wrong scores");
    Reject<InvalidDataException>(() => LocalEngine.CheckHealth(health, fp with { Sha256 = "bad" }), "hash mismatch");
    if (OperatingSystem.IsLinux() && File.Exists("/usr/bin/python3"))
    {
        var runtime = Directory.CreateDirectory(Path.Combine(root, "runtime")).FullName;
        var exe = Path.Combine(runtime, "Slay2Pilot.Engine.exe");
        Storage.WriteJson(Path.Combine(root, "fixture.json"), health);
        File.WriteAllText(exe, """
            #!/usr/bin/python3
            import sys, http.server, pathlib
            assert sys.argv[1::2] == ["--port", "--model", "--precision"]
            assert pathlib.Path(sys.argv[4]).is_file() and sys.argv[6]=="fp32"
            class Server(http.server.BaseHTTPRequestHandler):
                def do_GET(self):
                    assert self.path == "/health"
                    self.send_response(200)
                    self.end_headers()
                    self.wfile.write(pathlib.Path("fixture.json").read_bytes())
            http.server.HTTPServer(("127.0.0.1", int(sys.argv[2])), Server).serve_forever()
            """);
        File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        using var engine = new LocalEngine(root, home);
        await engine.StartAsync(fp, imported, null, default);
        Check(engine.Ready && !engine.ModConnected, "separate service and Mod readiness");
        var handshake = Path.Combine(home, "handshake.json");
        Storage.WriteJson(handshake, new { endpoint = engine.Endpoint, model_sha256 = "wrong" });
        Check(!engine.ModConnected, "wrong handshake");
        Storage.WriteJson(handshake, new { endpoint = engine.Endpoint, model_sha256 = fp.Sha256 });
        Check(engine.ModConnected, "valid handshake");
        File.SetLastWriteTimeUtc(handshake, DateTime.UtcNow.AddSeconds(-30));
        Check(!engine.ModConnected, "expired handshake");
        Storage.WriteJson(handshake, new { endpoint = engine.Endpoint, model_sha256 = fp.Sha256 });
        Check(engine.ModConnected, "fresh heartbeat");
        await Task.Delay(20);
        engine.InvalidateHandshake();
        Check(!engine.ModConnected, "game restart invalidates existing handshake");
        engine.Stop();
        Check(!engine.Ready && !engine.ModConnected, "owned engine stopped");
    }
    if (OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("SLAY2PILOT_TEST_ENGINE") is string enginePath &&
        Environment.GetEnvironmentVariable("SLAY2PILOT_TEST_MODELS") is string modelDir)
    {
        var runtime = Directory.CreateDirectory(Path.Combine(root, "runtime")).FullName;
        var exe = Path.Combine(runtime, "Slay2Pilot.Engine.exe");
        File.Delete(exe);
        File.CreateSymbolicLink(exe, Path.GetFullPath(enginePath));
        File.Copy(Path.Combine(modelDir, "models.json"), catalog, true);
        var exported = new ModelStore(root, home);
        foreach (string precision in new[] { "fp32", "int8" })
        {
            var weights = exported.Get(precision);
            File.Copy(Path.Combine(modelDir, weights.File), Path.Combine(bundle, weights.File));
            var modelPath = exported.Verified(weights) ?? throw new InvalidDataException("export hash mismatch");
            using var engine = new LocalEngine(root, home);
            await engine.StartAsync(weights, modelPath, null, default);
            Check(engine.Ready && !engine.ModConnected, "live CPU engine health for " + precision);
            engine.Stop();
            Check(!engine.Ready, "stop CPU engine for " + precision);
            await InferenceCheck.RunAsync(weights, modelPath, default, root);
            Check(!engine.Ready && !engine.ModConnected, "isolated local diagnostic for " + precision);
            using var stop = new CancellationTokenSource();
            stop.Cancel();
            try
            {
                await InferenceCheck.RunAsync(weights, modelPath, stop.Token, root);
                throw new Exception("cancelled diagnostic ran to completion");
            }
            catch (OperationCanceledException) { checks++; }
        }
    }
    if (args.Length == 3)
    {
        var (gameData, modPayload, legacyZip) = (args[0], args[1], args[2]);
        var data = Directory.CreateDirectory(Path.Combine(game, "data_sts2_windows_x86_64")).FullName;
        foreach (var fileName in new[] { "sts2.dll", "GodotSharp.dll", "0Harmony.dll" })
            File.Copy(Path.Combine(gameData, fileName), Path.Combine(data, fileName));
        File.Copy(Path.Combine(gameData, "release_info.json"), release, overwrite: true);
        GameInstallation.Validate(game);
        var source = Directory.CreateDirectory(Path.Combine(root, "mod", "StsLabMod")).FullName;
        foreach (var src in Directory.EnumerateFiles(modPayload))
            File.Copy(src, Path.Combine(source, Path.GetFileName(src)));
        var target = Directory.CreateDirectory(Path.Combine(game, "mods", "StsLabMod")).FullName;
        using (var old = ZipFile.OpenRead(legacyZip))
        {
            foreach (var entry in old.Entries.Where(e => e.FullName.StartsWith("client/StsLabMod/") && e.Name.Length > 0))
                entry.ExtractToFile(Path.Combine(target, entry.Name));
        }
        string dll = Path.Combine(target, "StsLabMod.dll");
        string original = Storage.Digest(dll);
        string save = Path.Combine(game, "current_run.save");
        File.WriteAllText(save, "retain me");
        var mod = new ModManager(game, root, home);
        static void Offline(int progress) => throw new InvalidOperationException("unexpected download");
        await mod.EnsureCatalogAsync(Offline, default);
        var cache = Directory.CreateDirectory(Path.Combine(home, "catalog")).FullName;
        foreach (var name in CatalogFiles.Hashes.Keys)
            File.Move(Path.Combine(source, name), Path.Combine(cache, name));
        await mod.EnsureCatalogAsync(Offline, default);
        mod.ValidateSource();
        Check(CatalogFiles.Hashes.Keys.All(name => CatalogFiles.Require(source, cache, name) == Path.Combine(cache, name)),
            "manually provisioned catalog for public package");
        var tampered = Path.Combine(cache, "aliases.txt");
        var good = File.ReadAllBytes(tampered);
        File.AppendAllText(tampered, "tampered");
        Reject<InvalidDataException>(() => mod.ValidateSource(), "corrupt cache");
        File.WriteAllBytes(tampered, good);
        if (Environment.GetEnvironmentVariable("SLAY2PILOT_TEST_CATALOG") == "1")
        {
            foreach (var name in CatalogFiles.Hashes.Keys) File.Delete(Path.Combine(cache, name));
            int progress = 0;
            var clean = new ModManager(Path.Combine(root, "clean-game"), root, home);
            await clean.EnsureCatalogAsync(p => progress = p, default);
            mod.ValidateSource();
            Check(progress == 100, "online catalog retrieval");
            await mod.EnsureCatalogAsync(Offline, default);
        }
        Check(!mod.Installed && !mod.CanRestore, "legacy state");
        mod.Install(fp, "http://127.0.0.1:18772");
        Check(mod.Installed && mod.CanRestore && mod.ReconnectPort(fp) == 18772, "upgrade");
        File.WriteAllText(tampered, "invalid");
        File.Delete(Path.Combine(cache, "vocab.txt"));
        await mod.EnsureCatalogAsync(Offline, default);
        Check(Storage.Digest(tampered) == GameInstallation.Aliases &&
            Storage.Digest(Path.Combine(cache, "vocab.txt")) == GameInstallation.Vocab, "offline catalog repair");
        Check(mod.ReconnectPort(int8) == null, "different live model");
        mod.Install(int8, "http://127.0.0.1:28888");
        Check(mod.ReconnectPort(int8) == 28888 && mod.ReconnectPort(fp) == null, "settings update");
        mod.Restore();
        Check(!mod.Installed && !mod.CanRestore && Storage.Digest(dll) == original, "restore");
        mod.Install(int8, "http://127.0.0.1:43210");
        mod.Uninstall();
        Check(!Directory.Exists(target) && mod.CanRestore, "uninstall");
        mod.Restore();
        Check(Storage.Digest(dll) == original && File.ReadAllText(save) == "retain me", "preserve prior game files");
        File.WriteAllText(dll, "unknown");
        Reject<IOException>(() => mod.Install(fp, "http://127.0.0.1:18772"), "unknown Mod");
        Check(File.ReadAllText(dll) == "unknown", "unknown installation preserved");
    }
    Console.WriteLine(JsonSerializer.Serialize(new { checks, fullFixture = args.Length == 3,
        scope = "Temporary directories and loopback fixture only. No Steam or real Windows execution." }));
}
finally { Directory.Delete(root, recursive: true); }
