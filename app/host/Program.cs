using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace Slay2Pilot;

internal static class Program
{
    internal static string StartupError(Exception error)
    {
        var cause = error.GetBaseException();
        if (error is WebView2RuntimeNotFoundException || cause is WebView2RuntimeNotFoundException)
            return "本机缺少 Microsoft Edge WebView2 Runtime。请从微软官网安装 x64 版运行库后重新打开启动器。";
        if (cause is DllNotFoundException or BadImageFormatException &&
            cause.Message.Contains("WebView2Loader", StringComparison.OrdinalIgnoreCase))
            return "无法加载 WebView2Loader.dll。请将 Windows x64 压缩包完整解压到新文件夹，并检查安全软件是否拦截了该文件。";
        return cause.Message;
    }

    [STAThread]
    public static int Main()
    {
        using var mutex = new Mutex(true, @"Local\Slay2Pilot-Desktop-v1", out var owner);
        if (!owner)
        {
            MessageBox.Show("Slay2Pilot 已在运行，请切回已打开的窗口。", "Slay2Pilot");
            return 0;
        }
        try
        {
            // Set the loader path before the window creates its first WebView2 control.
            CoreWebView2Environment.SetLoaderDllFolderPath(Storage.WebViewLoaderFolder(Storage.Root));
            Directory.CreateDirectory(Storage.Home);
            var app = new Application();
            return app.Run(new LauncherWindow());
        }
        catch (Exception e)
        {
            MessageBox.Show(StartupError(e), "Slay2Pilot", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}

internal sealed class LauncherWindow : Window
{
    private const string Site = "https://slay2pilot.local";
    private readonly WebView2 view = new() { DefaultBackgroundColor = System.Drawing.Color.FromArgb(17, 23, 29) };
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly History history = new(Storage.Home);
    private readonly ModelStore models = new(Storage.Root, Storage.Home);
    private readonly LocalEngine engine = new();
    private readonly string prefs = Path.Combine(Storage.Home, "settings.json");
    private sealed record Preferences(string GameDir, string Precision);
    private sealed record Command(string Action, string? Precision);
    private CancellationTokenSource? operation;
    private readonly SteamLifetime steam = new();
    private bool closed, handshakeSeen, scanning;
    private ModelStatus[] modelStatus = [];
    private int scanVersion;
    private int percent;
    private string? lastPayload;
    private string gameDir = "", precision = "fp32", phase = "idle", message = "";

    public LauncherWindow()
    {
        Title = "Slay2Pilot";
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(940, area.Width);
        MinHeight = Math.Min(640, area.Height);
        Width = Math.Min(1216, area.Width);
        Height = Math.Min(839, area.Height);
        Background = new SolidColorBrush(Color.FromRgb(17, 23, 29));
        Content = view;
        Loaded += async (_, _) => await InitializeAsync();
        refresh.Tick += async (_, _) => await TickAsync();
        Closing += (_, args) =>
        {
            if (operation != null)
            {
                args.Cancel = true;
                operation.Cancel();
                return;
            }
            if (engine.Ready && GameInstallation.Running() && MessageBox.Show(
                "退出将停止本地 AI 服务，游戏会继续运行。确定退出吗？", Title,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                args.Cancel = true;
        };
        Closed += (_, _) =>
        {
            closed = true;
            refresh.Stop();
            engine.Dispose();
            view.Dispose();
        };
    }

    private async Task InitializeAsync()
    {
        try
        {
            string frontend = Path.Combine(Storage.Root, "frontend");
            if (!File.Exists(Path.Combine(frontend, "index.html")))
                throw new FileNotFoundException("找不到 frontend/index.html。请完整解压安装包。");
            Preferences? saved = null;
            if (File.Exists(prefs))
            {
                try { saved = JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(prefs), Storage.Json); }
                catch (JsonException) { }
            }
            var firstScan = RefreshModelsAsync();
            gameDir = await Task.Run(() => GameInstallation.Find(saved?.GameDir));
            if (closed) return;
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Storage.Home, "WebView"));
            if (closed) return;
            await view.EnsureCoreWebView2Async(env);
            if (closed) return;
            var web = view.CoreWebView2;
            web.SetVirtualHostNameToFolderMapping("slay2pilot.local", frontend, CoreWebView2HostResourceAccessKind.Deny);
            web.Settings.AreDefaultContextMenusEnabled = false;
            web.Settings.AreDevToolsEnabled = false;
            web.Settings.AreHostObjectsAllowed = false;
            web.Settings.IsStatusBarEnabled = false;
            web.Settings.IsZoomControlEnabled = false;
            web.NavigationStarting += (_, e) => e.Cancel = !IsLocal(e.Uri);
            web.NewWindowRequested += (_, e) => e.Handled = true;
            web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            web.NavigationCompleted += (_, _) => Send(force: true);
            web.WebMessageReceived += async (_, e) =>
            {
                if (!IsLocal(e.Source)) return;
                try
                {
                    var command = JsonSerializer.Deserialize<Command>(e.WebMessageAsJson, Storage.Json);
                    if (command != null) await HandleAsync(command);
                }
                catch (Exception error) { Fail(error); }
            };
            await firstScan;
            if (closed) return;
            precision = modelStatus.FirstOrDefault(m => m.Precision == saved?.Precision)?.Precision
                ?? modelStatus.FirstOrDefault(m => m.Installed)?.Precision ?? modelStatus[0].Precision;
            web.Navigate(Site + "/index.html");
            refresh.Start();
        }
        catch (Exception ex)
        {
            if (closed) return;
            MessageBox.Show(Program.StartupError(ex), Title, MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    private static bool IsLocal(string uri) => Uri.TryCreate(uri, UriKind.Absolute, out var u)
        && u.GetLeftPart(UriPartial.Authority).Equals(Site, StringComparison.OrdinalIgnoreCase)
        && u.AbsolutePath == "/index.html";

    private async Task RefreshModelsAsync()
    {
        // An import or repair may finish while the periodic file scan is in flight.
        int version = ++scanVersion;
        var next = await Task.Run(() => models.Models.Select(models.Inspect).ToArray());
        if (version == scanVersion) modelStatus = next;
    }

    private async Task TickAsync()
    {
        if (closed || operation != null) return;
        try
        {
            if (phase == "running")
            {
                bool running = GameInstallation.Running();
                if (!engine.Ready)
                {
                    engine.Stop();
                    phase = "error";
                    message = "本地推理服务意外退出。可以重新连接。";
                }
                else
                {
                    bool connected = running && engine.ModConnected;
                    var life = steam.Poll(running, Environment.TickCount64, connected);
                    if (life is SteamLifetime.Stage.Exited or SteamLifetime.Stage.LaunchTimeout)
                    {
                        engine.Stop();
                        bool timeout = life == SteamLifetime.Stage.LaunchTimeout;
                        phase = timeout ? "error" : "idle";
                        message = timeout ? "未检测到游戏进程。请检查 Steam 登录和启动提示后重试。"
                                          : "本次游戏已退出。本地服务已停止。";
                    }
                    else if (life == SteamLifetime.Stage.Restarting)
                    {
                        if (handshakeSeen) engine.InvalidateHandshake();
                        message = "正在等待游戏重启，若已退出，服务将在 45 秒内自动停止。";
                    }
                    else if (steam.HandshakeDelayed)
                        message = "未连接到助手。请在游戏的模组设置中启用 Slay2Pilot，并按提示重启游戏。";
                    else if (connected != handshakeSeen)
                        message = connected ? "游戏已连接，助手正在运行。" : "助手连接中断，正在等待重新连接。";
                    else if (life == SteamLifetime.Stage.Playing && !connected)
                        message = "推理服务已就绪，等待游戏连接。";
                    handshakeSeen = connected;
                }
            }
            if (!scanning)
            {
                scanning = true;
                try { await RefreshModelsAsync(); }
                finally { scanning = false; }
            }
            Send();
        }
        catch (Exception error) { Fail(error); }
    }

    private void Send(bool force = false)
    {
        if (closed || view.CoreWebView2 == null) return;
        var mod = new ModManager(gameDir, Storage.Root);
        var runs = history.Read();
        var snapshot = new
        {
            type = "state", phase, message, gameDir, gameFound = GameInstallation.Present(gameDir),
            gameRunning = GameInstallation.Running(), modInstalled = mod.Installed,
            serviceReady = engine.Ready, modConnected = engine.Ready && handshakeSeen,
            handshakeDelayed = phase == "running" && engine.Ready && steam.HandshakeDelayed,
            precision, models = modelStatus,
            progress = percent, endpoint = engine.Endpoint,
            recap = runs.FirstOrDefault(), history = runs, canRestore = mod.CanRestore
        };
        string json = JsonSerializer.Serialize(snapshot, Storage.Json);
        if (force || lastPayload != json) view.CoreWebView2.PostWebMessageAsJson(json);
        lastPayload = json;
    }

    private void Fail(Exception error)
    {
        phase = engine.Ready ? "running" : "error";
        message = error.GetBaseException().Message;
        Send(force: true);
    }

    private void Update(string state, string text)
    {
        phase = state;
        message = text;
        percent = 0;
        Send();
    }

    private void Save() => Storage.WriteJson(prefs, new Preferences(gameDir, precision));

    private bool ChooseGame()
    {
        var dialog = new OpenFolderDialog { Title = "选择 Slay the Spire 2 游戏安装目录" };
        if (dialog.ShowDialog(this) != true) return false;
        if (!GameInstallation.Present(dialog.FolderName))
            throw new DirectoryNotFoundException("未找到 SlayTheSpire2.exe 或版本信息。请选择正确的游戏目录。");
        gameDir = dialog.FolderName;
        Save();
        return true;
    }

    private void Progress(int value)
    {
        percent = value;
        Send();
    }

    private async Task HandleAsync(Command command)
    {
        switch (command.Action)
        {
            case "status": Send(force: true); return;
            case "minimize": WindowState = WindowState.Minimized; return;
            case "close": Close(); return;
            case "runtimeHelp":
                Process.Start(new ProcessStartInfo("https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist")
                    { UseShellExecute = true });
                return;
            case "openFolder":
                Process.Start(new ProcessStartInfo(Storage.Home) { UseShellExecute = true });
                return;
            case "stop":
                if (operation != null) { operation.Cancel(); return; }
                engine.Stop();
                Update("idle", "本地服务已停止。");
                return;
        }
        if (operation != null) return;
        if (engine.Ready)
        {
            if (command.Action == "launch") { Send(force: true); return; }
            throw new InvalidOperationException("请先停止本地服务，再修改安装或模型。");
        }
        using var current = new CancellationTokenSource();
        operation = current;
        var ct = current.Token;
        try
        {
            var requested = models.Get(command.Precision ?? precision);
            switch (command.Action)
            {
                case "browse":
                    if (ChooseGame()) Update("idle", "游戏目录已更新。");
                    return;
                case "selectModel":
                    precision = requested.Precision;
                    Save();
                    Update("idle", $"已选择 {precision.ToUpperInvariant()} 模型。");
                    return;
                case "testModel":
                    var label = requested.Precision.ToUpperInvariant();
                    Update("checking", $"正在用 {label} 进行本机 CPU 自检…");
                    var path = await Task.Run(() => models.Verified(requested), ct);
                    if (path == null) throw new InvalidDataException("模型缺失或校验失败。请先下载或导入模型。");
                    await InferenceCheck.RunAsync(requested, path, ct);
                    ct.ThrowIfCancellationRequested();
                    Update("idle", $"{label} 本机自检通过。已验证 1、3、5 个候选动作的推理结果，未启动游戏。");
                    return;
                case "download":
                case "importModel":
                    if (command.Action == "importModel")
                    {
                        var dialog = new OpenFileDialog { Title = $"导入 {requested.Precision.ToUpperInvariant()} 模型",
                            CheckFileExists = true, Filter = "Model files|*.onnx;*.bin;*.ort;*.pt;*.safetensors|All files|*.*" };
                        if (dialog.ShowDialog(this) != true) return;
                        Update("downloading", "正在导入并校验模型…");
                        await models.ImportAsync(requested, dialog.FileName, Progress, ct);
                    }
                    else
                    {
                        Update("downloading", "正在下载并校验模型…");
                        await models.DownloadAsync(requested, Progress, ct);
                    }
                    await RefreshModelsAsync();
                    precision = requested.Precision;
                    Save();
                    Update("idle", "模型已通过 SHA-256 校验。");
                    return;
                case "restore":
                case "uninstall":
                    GameInstallation.RequireClosed();
                    if (!GameInstallation.Present(gameDir)) throw new InvalidOperationException("请先选择游戏目录。");
                    var mod = new ModManager(gameDir, Storage.Root);
                    bool restore = command.Action == "restore";
                    if (MessageBox.Show(restore ? "恢复上次安装前的 Mod，并保留当前副本？" :
                        "将 Slay2Pilot 移至游戏目录内的 mods-backups，保留游戏存档？",
                        Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    await Task.Run(() => { if (restore) mod.Restore(); else mod.Uninstall(); }, ct);
                    Update("idle", restore ? "旧版 Mod 已恢复。" : "已移除助手，原文件保存在 mods-backups。");
                    return;
                case "launch":
                    if (!GameInstallation.Present(gameDir) && !ChooseGame())
                    {
                        Update("idle", "未选择游戏目录。");
                        return;
                    }
                    precision = requested.Precision;
                    Save();
                    await LaunchAsync(requested, ct);
                    return;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            engine.Stop();
            Update("idle", "操作已取消。");
        }
        finally { operation = null; Send(force: true); }
    }

    private async Task LaunchAsync(ModelAsset model, CancellationToken ct)
    {
        Update("checking", "正在校验游戏版本与本地文件…");
        var mod = new ModManager(gameDir, Storage.Root);
        bool reconnect = GameInstallation.Running();
        await Task.Run(() => GameInstallation.Validate(gameDir), ct);
        await mod.EnsureCatalogAsync(p =>
        {
            if (phase != "downloading") Update("downloading", "首次启动，正在获取兼容的游戏词表…");
            Progress(p);
        }, ct);
        int? port = reconnect ? await Task.Run(() => mod.ReconnectPort(model), ct) : null;
        if (reconnect && port == null)
            throw new InvalidOperationException("游戏已运行，当前配置无法直接重连。请保存并退出游戏后重新启动。");
        var file = await Task.Run(() => models.Verified(model), ct);
        if (file == null)
        {
            Update("downloading", "正在准备本地模型…");
            file = await models.DownloadAsync(model, Progress, ct);
        }
        await RefreshModelsAsync();
        Update("starting", "正在启动本地 CPU 推理服务…");
        await engine.StartAsync(model, file, port, ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (!reconnect)
            {
                Update("starting", "正在配置助手并启动 Steam…");
                await Task.Run(() => mod.Install(model, engine.Endpoint), ct);
                ct.ThrowIfCancellationRequested();
                Process.Start(new ProcessStartInfo("steam://rungameid/2868840") { UseShellExecute = true });
            }
            steam.Start(reconnect, Environment.TickCount64);
            handshakeSeen = false;
            Update("running", "推理服务已就绪，等待游戏连接。");
        }
        catch { engine.Stop(); throw; }
    }
}
