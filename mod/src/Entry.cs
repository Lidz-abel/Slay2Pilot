using Slay2Pilot.Bridge;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using Sts2Headless;

namespace StsLab;

[ModInitializer("Initialize")]
public static class Entry
{
    private static BridgeController? controller;
    public static void Initialize()
    {
        try
        {
            var directory = Path.GetDirectoryName(typeof(Entry).Assembly.Location)!;
            var settings = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(directory, "bridge-config.json")))!;
            BridgeHealth.ValidateConfig(settings);
            string actual = LiveCapture.Hash(File.ReadAllBytes(typeof(MegaCrit.Sts2.Core.Models.ModelDb).Assembly.Location));
            if (actual != settings["game_assembly_sha256"]) throw new InvalidOperationException("Game DLL mismatch; v0.115.0 build required");
            foreach (var file in new[] { "vocab", "aliases", "no_downside_relics" })
                if (LiveCapture.Hash(File.ReadAllBytes(Path.Combine(directory, file + ".txt"))) != settings[file + "_sha256"])
                    throw new InvalidOperationException(file + " checksum mismatch");
            LiveCapture.Configure(directory);
            // Publicly observable draw-top tracking only; do not install headless/game-rule patches.
            Observation.DrawTop.Install(new Harmony("stslab.drawtop"));
            var tree = (SceneTree)Godot.Engine.GetMainLoop();
            controller = new BridgeController(settings, tree);
            controller.Start();
        }
        catch (Exception e) { LiveCapture.Close(); GD.PrintErr($"[Slay2Pilot] Disabled: {e}"); }
    }
}

public sealed class BridgeController
{
    private readonly Dictionary<string, string> settings;
    private readonly SceneTree tree;
    private readonly DecisionGate gate = new();
    private readonly ConcurrentQueue<Action> completed = new();
    private readonly System.Net.Http.HttpClient http = new(new HttpClientHandler
    {
        UseProxy = false, AllowAutoRedirect = false
    }) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 512 * 1024 };
    private readonly DispatchTracker dispatch = new();
    private readonly CaptureWatchdog captureWatchdog = new();
    private readonly string sessionId = Guid.NewGuid().ToString("N");
    private PanelContainer panel = null!;
    private Label message = null!, selection = null!, mode = null!, practiceText = null!;
    private Button practice = null!, fold = null!, reportButton = null!;
    private VBoxContainer body = null!;
    private PanelLayout layout = null!;
    private ReportView report = null!;
    private int reportRevision;
    private bool showReport, runEnded;
    private AdviceView advice = null!;
    private VBoxContainer runControls = null!;
    private RecommendationMarker? marker;
    private int? ascension;
    private void UpdateMarker() => marker?.Update(current, gate.Shown, healthy && panel.Visible && !gate.Armed);
    private Button automatic = null!, step = null!, previous = null!, next = null!, play = null!;
    private bool healthy;
    private EngineSession engineSession;
    private bool dispatchOverdue;
    private readonly ServicePulse pulse = new();
    private readonly ConcurrentQueue<Action> healthUpdates = new();
    private CancellationTokenSource? pending;
    private LiveFrame? current;
    private object? observedRun;
    private string? lastCaptureStatus;
    private double elapsed;

    public BridgeController(Dictionary<string, string> settings, SceneTree tree)
    {
        this.settings = settings;
        this.tree = tree;
    }

    private static Label TextLine(Container parent, string text = "", int size = 16)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        parent.AddChild(label);
        return label;
    }

    private static Button AddButton(Container row, string caption)
    {
        var button = new Button { Text = caption, FocusMode = Control.FocusModeEnum.None,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 34) };
        button.AddThemeFontSizeOverride("font_size", 16);
        AdviceView.StyleButton(button);
        row.AddChild(button);
        return button;
    }

    // Bind a press to the exact advice visible at pointer-down. Releasing
    // over a replacement observation must not grant permission for that frame.
    private void BindChoice(Button button, Func<DecisionGate.Display, bool> accept)
    {
        DecisionGate.Display? down = null;
        button.ButtonDown += () => down = gate.Shown;
        button.Pressed += () =>
        {
            var ticket = down;
            down = null;
            bool accepted = healthy && ticket is DecisionGate.Display d && d == gate.Shown &&
                d.StateId == current?.ControlId && d.Count == current.Decision.Choices.Count && accept(d);
            if (!accepted) message.Text = "建议已变化，本次点击未执行";
            UpdateControls();
        };
    }

    public void Start()
    {
        var canvas = new CanvasLayer { Layer = 100 };
        try { PracticeRun.Install(new Harmony("stslab.practice115")); }
        catch (Exception ex) { Log("practice_unavailable", new { error = ex.Message }); }
        RunRecap.Install(settings["model_precision"]);
        BuildPanel(canvas, OS.GetUserDataDir());
        BeginListening(canvas);
    }

    internal void BuildPanel(CanvasLayer canvas, string directory)
    {
        panel = PanelArt.Frame();
        panel.Name="TowerAssistant";
        canvas.AddChild(panel);
        try { marker = new RecommendationMarker(tree, canvas); }
        catch (Exception ex) { Log("marker_unavailable", new { error = ex.Message }); }
        var shell = new VBoxContainer(); panel.AddChild(shell);
        shell.AddThemeConstantOverride("separation", 7);
        var title = new HBoxContainer(); shell.AddChild(title);
        title.AddThemeConstantOverride("separation", 6);
        var handle = new HBoxContainer { SizeFlagsHorizontal=Control.SizeFlags.ExpandFill, Name="DragHandle" };
        title.AddChild(handle);
        PanelArt.Medallion(handle);
        var heading=PanelArt.Text(handle,"Slay2Pilot",20,PanelArt.Gold);
        heading.VerticalAlignment=VerticalAlignment.Center;
        layout=new PanelLayout(panel,handle,tree.Root,Path.Combine(directory,"slay2pilot-panel-v1.txt"));
        body = new VBoxContainer();
        body.AddThemeConstantOverride("separation",6); shell.AddChild(body);
        var box = body;
        var precision = PanelArt.Text(title, settings["model_precision"].ToUpperInvariant(), 14, PanelArt.Mint);
        precision.VerticalAlignment = VerticalAlignment.Center;
        precision.TooltipText = "当前使用的本地模型精度";
        var refresh = AddButton(title, "刷新");
        refresh.SizeFlagsHorizontal=Control.SizeFlags.ShrinkCenter;
        fold=AddButton(title,"收起");
        fold.SizeFlagsHorizontal=Control.SizeFlags.ShrinkCenter;
        fold.Pressed+=()=> { body.Visible=!body.Visible; fold.Text=body.Visible?"收起":"展开"; layout.Fit(); };
        refresh.Pressed += () =>
        {
            Pause("正在连接推理服务…", DecisionGate.PauseSource.Refresh);
            CheckService(immediate: true);
        };
        mode = TextLine(box);
        mode.Modulate = PanelArt.Mint;
        practice = AddButton(box, "下一局练习 A10");
        AdviceView.StyleButton(practice,true);
        practiceText = TextLine(box, "", 14);
        practiceText.Modulate = new Color("ffd68c");
        practice.Pressed += () =>
        {
            practiceText.Text = PracticeRun.Toggle();
            UpdateControls();
        };
        reportButton = AddButton(box,"查看上一局战报");
        reportButton.Visible=false;
        reportButton.Pressed+=()=> { showReport=!showReport; UpdateControls(); };
        report = new ReportView(box);
        if (RunRecap.Last is { } previousRun) report.Load(previousRun);
        runControls = new VBoxContainer();
        runControls.AddThemeConstantOverride("separation", 7);
        box.AddChild(runControls);
        box = runControls;
        PanelArt.Rule(box);
        advice = new AdviceView(box);
        message = TextLine(box, "正在连接推理服务…", 14);
        message.Modulate = PanelArt.Quiet;
        var buttons = new HBoxContainer(); box.AddChild(buttons);
        step = AddButton(buttons, "单步执行");
        AdviceView.StyleButton(step, true);
        BindChoice(step, _ => gate.ArmStep());
        automatic = AddButton(buttons, "自动 · 关");
        automatic.ActionMode = BaseButton.ActionModeEnum.Press;
        automatic.Pressed += () =>
        {
            if (gate.Automatic) Pause("已暂停自动操作", DecisionGate.PauseSource.AutoOff);
            else if (healthy && !gate.Armed && gate.Shown is not null)
            {
                gate.StartAutomatic();
                UpdateControls();
            }
        };
        var pause = AddButton(buttons, "暂停");
        pause.ActionMode = BaseButton.ActionModeEnum.Press;
        pause.Pressed += () => Pause("已手动暂停", DecisionGate.PauseSource.PauseButton);
        PanelArt.Rule(box);
        selection = TextLine(box);
        var choices = new HBoxContainer(); box.AddChild(choices);
        previous = AddButton(choices, "上一项");
        next = AddButton(choices, "下一项");
        play = AddButton(choices, "执行所选");
        BindChoice(previous, d => Browse(d, -1));
        BindChoice(next, d => Browse(d, 1));
        BindChoice(play, d => gate.ArmSelection(d));
        PanelArt.Text(body,"拖动标题移动  ·  双击归位      F8 隐藏    Esc 暂停",13,PanelArt.Quiet)
            .HorizontalAlignment=HorizontalAlignment.Center;
    }

    private void BeginListening(CanvasLayer canvas)
    {
        UpdateControls();
        tree.Root.CallDeferred(Node.MethodName.AddChild, canvas);
        tree.ProcessFrame += Tick;
        tree.Root.WindowInput += OnInput;
        tree.Root.TreeExiting += Close;
        CheckService(immediate: true);
    }

    private bool Browse(DecisionGate.Display d, int offset)
    {
        if (current is not { UiOnly: false } || d.Count <= 1) return false;
        return gate.Select(d, ((d.Selection ?? d.Recommended) + d.Count + offset) % d.Count);
    }

    private void UpdateControls()
    {
        automatic.Text = gate.Automatic ? "自动 · 开" : "自动 · 关";
        var display = gate.Shown;
        bool actionable = healthy && !gate.Armed && !gate.Automatic && display.HasValue &&
            display.Value.StateId == current?.ControlId;
        automatic.Disabled = !actionable && !gate.Automatic;
        step.Disabled = !actionable;
        previous.Disabled = next.Disabled = !actionable || current!.UiOnly || display!.Value.Count < 2;
        play.Disabled = previous.Disabled || display?.Selection is null;
        selection.Text = display?.Selection is int i && current is not null
            ? advice.Selected(current.Decision, i) : "用上一项、下一项查看其余动作及概率";
        selection.Visible = previous.Visible = next.Visible = play.Visible =
            current is { UiOnly: false } && display is { Count: > 1 };
        string level = ascension is int a ? $"A{a} · " : "";
        string strategy = healthy ? "本地推理" : "未连接";
        mode.Text = level + (PracticeRun.Active ? "练习 · " : "") +
            (gate.Automatic ? "自动操作" : gate.Armed ? "单步操作" : "仅建议") + " · " + strategy;
        practice.Visible = practiceText.Visible = observedRun is null && PracticeRun.AtMenu;
        bool ended = runEnded;
        reportButton.Visible = RunRecap.Last != null && (observedRun is null || ended || showReport);
        reportButton.Text = showReport ? "收起战报" : "查看上一局战报";
        report.Open = showReport && reportButton.Visible;
        runControls.Visible = observedRun is not null && !ended && !report.Open;
        if (ended) mode.Text = level + "本局已结束";
        if (observedRun is null)
        {
            var ready = PracticeRun.Armed ? "已预约 A10 练习" : "单人铁甲战士";
            mode.Text = (healthy ? "已连接" : "正在重连") + $" · {ready} · F8 隐藏";
        }
        if (practice.Visible)
        {
            practice.Text = PracticeRun.Armed ? "取消下一局 A10 练习" : "下一局练习 A10";
            practice.Disabled = !PracticeRun.Armed && !PracticeRun.CanArm;
            practiceText.Text = PracticeRun.Status;
        }
        UpdateMarker();
        layout.Fit();
    }

    private void CheckService(bool immediate = false)
    {
        if (immediate)
        {
            healthy = false;
            UpdateControls();
        }
        if (pulse.Begin(System.Environment.TickCount64, immediate) is not long id) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var body = await http.GetStringAsync(settings["endpoint"] + "/health");
                using var doc = JsonDocument.Parse(body);
                BridgeHealth.Validate(doc.RootElement, settings);
                var session = EngineSession.Read(doc.RootElement);
                if (!session.IsAlive) throw new InvalidOperationException("The engine already exited");
                healthUpdates.Enqueue(() =>
                {
                    if (!pulse.Finish(id, System.Environment.TickCount64, true)) return;
                    if (healthy && engineSession != session)
                        Pause("推理服务已重启，当前仅显示建议");
                    engineSession = session;
                    DesktopFiles.Handshake(settings);
                    if (healthy) return;
                    healthy = true;
                    message.Text = observedRun == null ? "服务已连接，等待对局" : "服务已连接，当前仅显示建议";
                    UpdateControls();
                });
            }
            catch (Exception ex)
            {
                healthUpdates.Enqueue(() =>
                {
                    if (!pulse.Finish(id, System.Environment.TickCount64, false) || (!healthy && !immediate)) return;
                    healthy = false;
                    Pause("连接失败，已暂停并尝试重连");
                    Log("health_failed", new { error = ex.Message });
                });
            }
        });
    }

    // Pure UI continuations make no HTTP request. Check before taking a
    // grant too, even if the same port has been rebound between heartbeats.
    private bool EngineAvailable()
    {
        if (!healthy) return false;
        if (engineSession.IsAlive) return true;
        pulse.Disconnect(System.Environment.TickCount64);
        healthy = false;
        Pause("推理服务已停止，已暂停并尝试重连");
        return false;
    }

    private void OnInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F8 })
        { panel.Visible = !panel.Visible; UpdateMarker(); tree.Root.SetInputAsHandled(); return; }
        bool pressed = e is InputEventMouseButton { Pressed: true } || e is InputEventKey { Pressed: true, Echo: false }
                       || e is InputEventJoypadButton { Pressed: true } || e is InputEventScreenTouch { Pressed: true }
                       || e is InputEventJoypadMotion motion && Math.Abs(motion.AxisValue) >= 0.4f;
        if (!pressed) return;
        var pointer = e switch { InputEventMouseButton mouse => mouse.Position,
            InputEventScreenTouch touch => touch.Position, _ => (Vector2?)null };
        if (pointer is Vector2 position && PanelPointer.Contains(tree.Root, panel, position)) return;
        if (gate.Automatic || gate.Armed || gate.Shown is not null || pending is not null)
            Pause("检测到手动操作，自动已暂停", DecisionGate.PauseSource.GameInput);
    }

    private void Tick()
    {
        if (!panel.IsInsideTree()) return;
        foreach (var result in dispatch.Poll(DateTimeOffset.UtcNow))
        {
            if (result.Error is not null && !result.PreviousRun)
            {
                Log("settlement_error", new { result.Id, result.Milliseconds, error = result.Error.ToString() });
                Pause("执行失败，请检查游戏状态");
            }
        }
        elapsed += tree.Root.GetProcessDeltaTime();
        if (elapsed < 0.25 && !gate.Armed) { UpdateMarker(); return; }
        elapsed = 0;
        try
        {
            // Keep the desktop handshake alive even at menus and on screens
            // where capturing a gameplay decision is temporarily impossible.
            while (healthUpdates.TryDequeue(out var update)) update();
            if (healthy) EngineAvailable();
            CheckService();
            var manager = MegaCrit.Sts2.Core.Runs.RunManager.Instance;
            object? run = manager.IsInProgress ? manager.DebugOnlyGetState() : null;
            runEnded = run != null && (manager.HasRunEnded || run is MegaCrit.Sts2.Core.Runs.RunState { IsGameOver: true });
            RunRecap.Observe(run as MegaCrit.Sts2.Core.Runs.RunState);
            if (!ReferenceEquals(run, observedRun))
            {
                observedRun = run;
                ascension = (run as MegaCrit.Sts2.Core.Runs.RunState)?.AscensionLevel;
                if (run != null) showReport = false;
                captureWatchdog.Reset();
                LiveCapture.NewRun();
                dispatch.NewRun();
                gate.Observe(null);
                Pause(run is null ? "本局已结束" : "新对局，当前仅显示建议");
            }
            if (reportRevision != RunRecap.Revision && RunRecap.Last is { } summary)
            {
                reportRevision = RunRecap.Revision;
                report.Load(summary);
                showReport = true;
                body.Visible = true; fold.Text = "收起";
                current = null;
                dispatch.NewRun();
                dispatchOverdue = false;
                gate.Observe(null);
                Pause("本局战报已生成");
            }
            string status;
            if (runEnded)
            {
                current = null;
                status = "Run ended";
            }
            else if (run is MegaCrit.Sts2.Core.Runs.RunState state &&
                (state.Players.Count != 1 || state.Players[0].Character.Id.Entry != "IRONCLAD"))
            {
                current = null;
                status = "Unsupported character or multiplayer";
            }
            else current = LiveCapture.Capture(out status);
            message.Modulate = PanelArt.Quiet;
            lastCaptureStatus = status;
            if (captureWatchdog.Observe(gate.Automatic || gate.Armed, current is not null, DateTimeOffset.UtcNow))
                Pause("等待超过 30 秒，已暂停。" + AdviceView.Status(status));
            if (gate.StateId != current?.ControlId)
            {
                gate.Observe(current?.ControlId);
                CancelRequest();
                ClearAdvice();
            }
            bool waiting = dispatch.WaitingForChange(current?.ContentId);
            if (!waiting) dispatchOverdue = false;
            else if (!dispatchOverdue && dispatch.TimedOut(DateTimeOffset.UtcNow))
            {
                dispatchOverdue = true;
                Pause("已发送动作，10 秒内未检测到新局面。已暂停，不会重复执行");
                Log("dispatch_timeout", new { status, decision_kind = current?.Decision.Kind.ToString() });
            }
            // Check both the current run and the latest capture before accepting
            // a response. No previous closure may dispatch into a newer state.
            while (completed.TryDequeue(out var action)) action();
            if (current is null)
            {
                advice.Clear(AdviceView.Status(status));
                if (gate.Automatic && status != "Waiting for combat settlement" && status != "Waiting for selection settlement"
                    && status != "Waiting for reward settlement" && status != "Waiting for map settlement"
                    && status != "Waiting for event settlement" && status != "Waiting for rest settlement"
                    && status != "Waiting for shop settlement" && status != "Waiting for treasure settlement"
                    && status != "Waiting for tutorial" && status != "Waiting for room transition") Pause(AdviceView.Status(status));
                return;
            }
            if (waiting)
            {
                advice.Clear(dispatchOverdue ? "游戏尚未确认局面变化" : "等待上一步完成");
                return;
            }
            if (!EngineAvailable()) { advice.Clear("等待 Slay2Pilot 启动，正在重连"); return; }
            if (gate.Take(current.ControlId, current.Decision.Choices.Count) is { } permission)
            {
                Execute(current, permission);
                ClearAdvice();
                return;
            }
            if (gate.Shown is null && pending is null)
                Request(current);
        }
        catch (Exception e)
        {
            current = null;
            gate.Observe(null);
            CancelRequest();
            marker?.Hide();
            string id = e.GetType().Name + e.Message;
            var failure = captureWatchdog.ObserveFailure(gate.Automatic || gate.Armed, id, DateTimeOffset.UtcNow);
            if (failure.Changed)
                Log("capture_error", new { error = e.ToString(), lastCaptureStatus });
            bool transient = !failure.Expired;
            advice.Clear(transient ? "正在重新读取界面" : "等待可操作的界面");
            if (!transient && (gate.Automatic || gate.Armed)) Pause("读取异常，已暂停");
            string area = e.StackTrace switch {
                string t when t.Contains("LiveShop.") => "商店",
                string t when t.Contains("LiveSelection.") => "选牌",
                string t when t.Contains("LiveEvents.") => "事件",
                _ => "局面" };
            message.Text = transient ? $"{area}切换中，正在重试" : $"{area}读取异常 · 请手动处理后恢复";
            message.Modulate = PanelArt.Red;
        }
        finally { UpdateControls(); }
    }

    private void CancelRequest()
    {
        var source = pending;
        pending = null;
        source?.Cancel();
        source?.Dispose();
    }

    private void ClearAdvice()
    {
        marker?.Hide();
        advice.Clear("等待新建议");
    }

    private void Pause(string reason, DecisionGate.PauseSource source = DecisionGate.PauseSource.System)
    {
        captureWatchdog.StopWaiting();
        if (gate.Pause(source)) RunRecap.Intervention();
        CancelRequest();
        ClearAdvice();
        message.Text = reason;
        UpdateControls();
    }

    private void Request(LiveFrame frame)
    {
        var ticket = gate.Request();
        if (frame.UiOnly)
        {
            if (frame.Decision.Choices.Count != 1) throw new InvalidOperationException("UI continuation must be unambiguous");
            if (!gate.Accept(ticket.requestId, ticket.revision, frame.ControlId, 0, 1))
                throw new InvalidOperationException("Stale continuation");
            advice.Clear(ChoiceText.Describe(frame.Decision, 0));
            message.Text = frame.DecisionSource == "default" ? "默认操作 · 无模型概率" : "界面操作 · 无模型概率";
            return;
        }
        int legalCount = frame.Decision.Choices.Count;
        var payload = new Dictionary<string, object>
        {
            ["protocol"] = "stslab-policy-v1", ["game_version"] = "v0.115.0", ["tier"] = "fast",
            ["request_id"] = ticket.requestId, ["state_id"] = frame.StateId,
            ["frame_base64"] = Convert.ToBase64String(frame.Raw), ["include_probabilities"] = true,
            ["vocab_sha256"] = settings["vocab_sha256"], ["aliases_sha256"] = settings["aliases_sha256"],
            ["game_assembly_sha256"] = settings["game_assembly_sha256"]
        };
        var session = engineSession;
        var source = pending = new CancellationTokenSource();
        var token = source.Token;
        advice.Clear("正在计算建议…");
        message.Text = "正在等待本地模型";
        _ = Task.Run(async () =>
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var body = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
                using var response = await http.PostAsync(settings["endpoint"].TrimEnd('/') + "/recommend", body, token);
                var text = await response.Content.ReadAsStringAsync(token);
                response.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(text);
                if (EngineSession.Read(doc.RootElement) != session)
                    throw new InvalidOperationException("The local engine changed during inference");
                var reply = PolicyReply.Parse(doc.RootElement, settings, legalCount);
                if (reply.RequestId != ticket.requestId || reply.StateId != frame.StateId)
                    throw new InvalidOperationException("Response does not match this request");
                completed.Enqueue(() =>
                {
                    if (pending != source) return;
                    pending = null;
                    source.Dispose();
                    if (!gate.Accept(reply.RequestId, ticket.revision, frame.ControlId, reply.Action, frame.Decision.Choices.Count))
                    {
                        Pause("建议已过期，正在更新");
                        return;
                    }
                    LabelChoice(frame, reply);
                    RunRecap.Advice(reply);
                });
            }
            catch (Exception e)
            {
                var duration = timer.Elapsed.TotalMilliseconds;
                completed.Enqueue(() =>
                {
                    if (pending != source) return;
                    Log("request_failed", new { request_id = ticket.requestId, state_id = frame.StateId,
                        elapsed_ms = duration, error = e.ToString() });
                    pulse.Disconnect(System.Environment.TickCount64);
                    healthy = false;
                    Pause("推理服务不可用，已暂停并尝试重连");
                });
            }
        });
    }

    private void LabelChoice(LiveFrame frame, PolicyReply reply)
    {
        advice.Show(frame.Decision, reply);
        message.Text = $"本地推理 · {reply.InferenceMs:0} 毫秒";
    }

    private void Execute(LiveFrame frame, DecisionGate.Permission grant)
    {
        try
        {
            int index = grant.Action;
            if (grant.Source == "player")
            {
                if (frame.UiOnly || gate.Automatic || frame.Decision.Choices.Count <= 1)
                    throw new InvalidOperationException("Manual selection requires a policy choice");
            }
            var started = DateTimeOffset.UtcNow;
            Task task;
            try { task = frame.Decision.Choices[index].Run(); }
            catch (Exception e) { task = Task.FromException(e); }
            dispatch.Begin(frame.ContentId, task, started);
            bool tutorialOpened = !frame.UiOnly && LiveTransitions.OpenedRewardTutorial(frame.Decision, index);
            if (grant.Source == "auto" && !frame.UiOnly && !tutorialOpened && !task.IsFaulted && !task.IsCanceled)
                RunRecap.AutomaticDispatch();
            LiveCapture.Steps++;
        }
        catch (Exception e)
        {
            Pause("执行失败，请检查游戏状态");
            Log("execution_error", new { error = e.ToString() });
        }
    }

    private void Log(string kind, object data)
    {
        try
        {
            var path = Path.Combine(OS.GetUserDataDir(), "slay2pilot-errors.jsonl");
            if (File.Exists(path) && new FileInfo(path).Length > 1_048_576)
                File.Move(path, path+".previous", overwrite: true);
            File.AppendAllText(path, JsonSerializer.Serialize(new { time = DateTimeOffset.UtcNow, session_id = sessionId, kind, data }) + "\n");
        }
        catch (Exception e) { GD.PrintErr($"[Slay2Pilot] Logging failed: {e}"); }
    }

    private void Close()
    {
        layout.Close();
        RunRecap.Close();
        marker?.Dispose();
        pulse.Close();
        gate.Pause();
        CancelRequest();
        http.Dispose();
        LiveCapture.Close();
        tree.ProcessFrame -= Tick;
        tree.Root.WindowInput -= OnInput;
        tree.Root.TreeExiting -= Close;
    }
}
