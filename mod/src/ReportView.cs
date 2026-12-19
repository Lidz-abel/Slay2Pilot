using Godot;

namespace StsLab;

internal sealed class ReportView
{
    private readonly VBoxContainer report;
    private readonly Label title, subtitle, duration, ai, note;
    private readonly Label[] values = new Label[6];
    internal bool Open { get => report.Visible; set => report.Visible = value; }
    internal ReportView(VBoxContainer parent)
    {
        report = new VBoxContainer { Visible=false };
        report.AddThemeConstantOverride("separation",6);
        parent.AddChild(report);
        PanelArt.Rule(report);
        var heading = new HBoxContainer(); report.AddChild(heading);
        PanelArt.Medallion(heading,true);
        var group = new VBoxContainer { SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
            SizeFlagsVertical=Control.SizeFlags.ShrinkCenter };
        heading.AddChild(group);
        title=PanelArt.Text(group,"",23,PanelArt.Gold);
        subtitle=PanelArt.Text(group,"",14,PanelArt.Quiet);
        duration=PanelArt.Text(heading,"",19,PanelArt.Ivory);
        duration.VerticalAlignment=VerticalAlignment.Center;
        var fieldNames=new[]{"精英击杀","小怪击杀","首领击杀","累计获得金币","剩余金币","剩余生命"};
        for (int row=0;row<2;++row)
        {
            var band=new HBoxContainer();
            band.AddThemeConstantOverride("separation",6);
            report.AddChild(band);
            for (int col=0;col<3;++col)
            {
                int i=row*3+col;
                var tile=new PanelContainer { SizeFlagsHorizontal=Control.SizeFlags.ExpandFill };
                var bg=new StyleBoxFlat { BgColor=new Color("1d353a"), BorderColor=new Color(i<3?"49645f":"796244"),
                    BorderWidthTop=2, ContentMarginTop=6,ContentMarginBottom=6 };
                bg.SetCornerRadiusAll(4);
                tile.AddThemeStyleboxOverride("panel",bg); band.AddChild(tile);
                var cell=new VBoxContainer(); tile.AddChild(cell);
                var label=PanelArt.Text(cell,fieldNames[i],14,PanelArt.Quiet);
                label.HorizontalAlignment=HorizontalAlignment.Center;
                values[i]=PanelArt.Text(cell,"—",21,i<3?PanelArt.Ivory:i==5?PanelArt.Red:PanelArt.Gold);
                values[i].HorizontalAlignment=HorizontalAlignment.Center;
            }
        }
        PanelArt.Rule(report);
        PanelArt.Text(report,"助手表现",15,PanelArt.Mint);
        ai=PanelArt.Text(report,"",15,PanelArt.Ivory,true);
        note=PanelArt.Text(report,"",13,PanelArt.Quiet,true);
    }

    internal void Load(RunSummary s)
    {
        title.Text=s.Abandoned ? "中途离塔" : s.Victory ? "登塔成功" : "止步高塔";
        title.AddThemeColorOverride("font_color",s.Victory?PanelArt.Gold:PanelArt.Red);
        subtitle.Text=$"A{s.Ascension}  ·  第 {s.Floor} 层"+(s.Practice?"  ·  练习":"");
        duration.Text=$"{s.Seconds/3600:00}:{s.Seconds/60%60:00}:{s.Seconds%60:00}";
        string[] stats={s.EliteKills.ToString(),s.MonsterKills.ToString(),s.BossKills.ToString(),
            s.GoldGained.ToString("N0"),s.Gold.ToString("N0"),$"{s.Hp}/{s.MaxHp}"};
        for (int i=0;i<stats.Length;++i) values[i].Text=stats[i];
        ai.Text=$"建议 {s.Decisions} 次    自动出手 {s.AutoActions} 次\n"+
            $"{s.ModelPrecision.ToUpperInvariant()} · 平均 {s.MeanInferenceMs:0} 毫秒    接管 {s.Interventions} 次";
        note.Text=(s.Partial?"本局部分击杀或助手数据未记录。\n":"")+"累计获得金币不含初始金币。";
    }
}
