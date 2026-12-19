using Godot;
using Sts2Headless;
namespace StsLab;

// Keep the percentage in its own column. Long card and target names wrap on
// the left and never separate a number from its percent sign.
internal sealed class AdviceView
{
    private sealed record Row(HBoxContainer Line, Label Name, Label Score);
    private readonly Row[] rows;
    private readonly Label header, column;
    private readonly ProgressBar confidence;
    private PolicyReply? reply;

    private static StyleBoxFlat Round(string hex, int r)
    {
        var style = new StyleBoxFlat { BgColor = new Color(hex) };
        style.SetCornerRadiusAll(r);
        return style;
    }

    public static void StyleButton(Button button, bool primary = false) => PanelArt.ButtonStyle(button, primary);

    public AdviceView(VBoxContainer parent)
    {
        var heading = new HBoxContainer();
        parent.AddChild(heading);
        header = new Label { Text = "推荐操作", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        header.AddThemeFontSizeOverride("font_size", 14);
        heading.AddChild(header);
        column = new Label { Text = "策略概率", TooltipText = "模型选择该动作的概率，与通关率不同。" };
        column.AddThemeFontSizeOverride("font_size", 14);
        heading.AddChild(column);
        heading.Modulate = new Color("bbcbc0");
        confidence = new ProgressBar { ShowPercentage = false, MaxValue = 1, Step = 0.00001,
            CustomMinimumSize = new Vector2(0, 4), MouseFilter = Control.MouseFilterEnum.Ignore };
        confidence.AddThemeStyleboxOverride("background", Round("294347", 2));
        confidence.AddThemeStyleboxOverride("fill", Round("e9b960", 2));
        rows = new Row[3];
        for (int i = 0; i < rows.Length; ++i)
        {
            var line = new HBoxContainer { Modulate = new Color(i == 0 ? "ffdb8b" : "d8e1d6") };
            var name = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
            var score = new Label { HorizontalAlignment = HorizontalAlignment.Right,
                CustomMinimumSize = new Vector2(89, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
            name.AddThemeFontSizeOverride("font_size", i == 0 ? 20 : 16);
            score.AddThemeFontSizeOverride("font_size", i == 0 ? 20 : 16);
            line.AddChild(name); line.AddChild(score);
            parent.AddChild(line);
            if (i == 0) parent.AddChild(confidence);
            rows[i] = new(line, name, score);
        }
        Clear("等待游戏中的选项");
    }

    public void Clear(string text)
    {
        reply = null;
        column.Visible = false;
        header.Text = "当前状态";
        rows[0].Name.Text = text;
        rows[0].Score.Text = "";
        rows[1].Line.Visible = rows[2].Line.Visible = confidence.Visible = false;
    }

    public void Show(Decision decision, PolicyReply next)
    {
        reply = next;
        column.Visible = true;
        header.Text = "推荐操作 · 共 " + decision.Choices.Count + " 项";
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            row.Line.Visible = i <= next.Alternatives.Count;
            if (!row.Line.Visible) continue;
            int action = i == 0 ? next.Action : next.Alternatives[i-1].Action;
            row.Name.Text = $"{action + 1}   {ChoiceText.Describe(decision, action)}";
            row.Score.Text = PolicyReply.Percent(next.Probability(action));
        }
        var p = next.Probability(next.Action);
        confidence.Visible = p.HasValue;
        confidence.Value = p ?? 0;
    }

    public string Selected(Decision decision, int index) =>
        $"已选 {index + 1}   {ChoiceText.Describe(decision, index)}   {PolicyReply.Percent(reply?.Probability(index))}";

    public static string Status(string status) => status switch
    {
        "Waiting for a supported stable decision" => "等待单人铁甲战士对局",
        "Unsupported character or multiplayer" => "仅支持单人铁甲战士，助手已暂停",
        "Run ended" => "本局已结束",
        "Game paused: resume the game before requesting advice" => "游戏已暂停，继续游戏后获取建议",
        "Map inspection: close the map before resuming" => "查看地图中，请关掉地图后继续",
        "Waiting for room transition" => "正在进入房间",
        "Waiting for tutorial" => "等待教学提示显示",
        "Waiting for combat settlement" => "等待战斗结算",
        "Waiting for event settlement" => "等待事件结算",
        "Waiting for selection settlement" => "正在确认选择",
        "Waiting for map settlement" => "等待地图加载",
        "Waiting for shop settlement" => "等待商店结算",
        "Waiting for rest settlement" => "等待休息处结算",
        "Waiting for treasure settlement" => "等待宝箱结算",
        "Waiting for reward settlement" => "等待奖励结算",
        "Unsupported overlay: pause and complete manually" => "请手动处理当前弹窗",
        "Room not implemented yet: complete manually, then resume" => "此房间需手动操作",
        "Card selection: pause and complete manually (not implemented yet)" => "请手动完成本次选牌",
        _ => "等待可操作的游戏画面"
    };
}
