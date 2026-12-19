using Godot;
using System.Globalization;

namespace StsLab;

// Original vector ornaments in logical viewport units. No game textures or
// external fonts are copied into the Mod.
internal static class PanelArt
{
    internal static readonly Color Gold = new("f6d38b"), Ivory = new("f6ecd3"), Mint = new("87ddd0"),
        Quiet = new("b0c4c3"), Copper = new("bf9053"), Red = new("ff9a81");
    private static Vector2 V(float x, float y) => new(x,y);
    private static void Line(Control c, Vector2 a, Vector2 b, Color color, float w = 1) =>
        c.DrawLine(a,b,color,w,true);
    private static void Gem(Control c, Vector2 p, float r, Color color)
    {
        c.DrawColoredPolygon(new[] {p+V(-r,0),p+V(0,-r*1.27f),p+V(r,0),p+V(0,r*1.27f)},color);
        c.DrawColoredPolygon(new[] {p+V(-r,0),p+V(0,-r*1.27f),p+V(.25f*r,0)},new Color("ffffff56"));
        c.DrawColoredPolygon(new[] {p+V(-r,0),p+V(r,0),p+V(0,r*1.27f)},new Color("10253352"));
    }

    internal static PanelContainer Frame()
    {
        var panel = new PanelContainer { CustomMinimumSize = V(398,0), MouseFilter = Control.MouseFilterEnum.Stop };
        var style = new StyleBoxFlat { BgColor = new Color("10232af8"), ShadowColor = new Color("050b12a8"),
            ShadowOffset = V(0,5), ShadowSize = 9, ContentMarginLeft=18, ContentMarginRight=18,
            ContentMarginTop=14, ContentMarginBottom=14 };
        style.SetCornerRadiusAll(15);
        panel.AddThemeStyleboxOverride("panel", style);
        panel.Theme = new Theme { DefaultFont = new SystemFont {
            FontNames = new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Noto Sans CJK SC", "SimHei" } },
            DefaultFontSize = 16 };
        panel.Draw += () =>
        {
            var w = panel.Size.X; var h = panel.Size.Y;
            if (w < 80 || h < 50) return;
            void Rim(float pad, float k, Color color, float weight)
            {
                var x=w-pad; var y=h-pad;
                panel.DrawPolyline(new[]{V(k,pad),V(w-k,pad),V(x,k),V(x,h-k),V(w-k,y),
                    V(k,y),V(pad,h-k),V(pad,k),V(k,pad)},color,weight,true);
            }
            panel.DrawRect(new Rect2(8,8,w-16,Math.Min(46,h-16)),new Color("203b40"));
            Rim(1.5f,13,new Color("513e29"),3.8f);
            Rim(2,13, Copper,1.8f);
            Rim(6,17, new Color("65705e"),1);
            for (int i=0; i<4; i++)
            {
                bool right=(i&1)!=0, bottom=(i&2)!=0;
                Vector2 Pt(float a,float b)=>V(right?w-a:a,bottom?h-b:b);
                panel.DrawColoredPolygon(new[]{ Pt(2,14), Pt(14,2), Pt(29,2), Pt(16,6), Pt(6,16),Pt(2,29) },Copper);
                Line(panel, Pt(3,14), Pt(14,3), Gold, 1.5f);
                Gem(panel,Pt(10,10),2.4f,Gold);
            }
            Line(panel,V(28,2),V(w-28,2),new Color("f5d58c"),1);
            Gem(panel,V(w*.5f,h-5),3.6f,Gold);
        };
        return panel;
    }

    internal static Control Medallion(Container parent, bool large=false)
    {
        var crest = new Control { CustomMinimumSize=large ? V(68,62) : V(37,37),
            MouseFilter=Control.MouseFilterEnum.Ignore };
        parent.AddChild(crest);
        crest.Draw += () =>
        {
            float k = large ? 1.65f : 1f;
            Vector2 mid=crest.Size*.5f;
            Vector2 P(float x,float y)=>mid+V(x,y)*k;
            crest.DrawCircle(mid,16*k,new Color("0d2129"),true,-1,true);
            crest.DrawArc(mid,16*k,-1.15f,4.3f,48,Copper,1.45f*k,true);
            crest.DrawColoredPolygon(new[]{P(-12,9),P(-5,-4),P(-3,1),P(2,-12),P(9,5),P(12,9)},
                new Color("4d847b"));
            crest.DrawColoredPolygon(new[]{P(-7,9),P(2,-12),P(1,3),P(5,9)},Gold);
            Line(crest,P(2,-12),P(2,-18),Gold,k);
            crest.DrawColoredPolygon(new[]{P(2,-18),P(11,-15),P(2,-13)},new Color("ec745b"));
            Line(crest,P(-12,9),P(12,9),Gold,1.4f*k);
            Gem(crest,P(0,15),2.4f*k,Gold);
        };
        return crest;
    }

    internal static Label Text(Container parent, string text, int size, Color color, bool wrap=false)
    {
        var label = new Label { Text=text, MouseFilter=Control.MouseFilterEnum.Ignore,
            AutowrapMode=wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off };
        label.AddThemeFontSizeOverride("font_size",size);
        label.AddThemeColorOverride("font_color",color);
        label.AddThemeColorOverride("font_shadow_color",new Color("07161ec0"));
        label.AddThemeConstantOverride("shadow_offset_y",1);
        label.AddThemeConstantOverride("shadow_offset_x",0);
        parent.AddChild(label);
        return label;
    }

    internal static void Rule(Container parent)
    {
        var rule = new Control { CustomMinimumSize = V(0,8), MouseFilter=Control.MouseFilterEnum.Ignore };
        parent.AddChild(rule);
        rule.Draw += () =>
        {
            float center=rule.Size.X/2;
            foreach (int dir in new[]{-1,1})
            {
                Line(rule,V(center+dir*11,4),V(center+dir*(center-3),4),new Color("736848"));
                Line(rule,V(center+dir*10,4),V(center+dir*51,4),Copper,1.5f);
                Gem(rule,V(center+dir*8,4),1.7f,Copper);
            }
            Gem(rule,V(center,4),3.6f,Gold);
        };
    }

    internal static void ButtonStyle(Button button, bool primary=false)
    {
        foreach (string state in new[] { "normal", "hover", "pressed", "disabled" })
        {
            bool down=state=="pressed", hover=state=="hover", dim=state=="disabled";
            var style = new StyleBoxFlat {
                BgColor = new Color(dim ? "192c32" : primary ? down?"13504d":hover?"307f71":"22655e" :
                    down?"23373c":hover?"3b5559":"294047"),
                BorderColor = dim ? new Color("34484a") : hover ? Gold : primary ? Copper : new Color("5e7c78"),
                ContentMarginLeft=7, ContentMarginRight=7, ContentMarginTop=3, ContentMarginBottom=4,
                ShadowColor=new Color("061319bb"), ShadowSize=down||dim?0:2, ShadowOffset=V(0,2)
            };
            style.SetCornerRadiusAll(6);
            style.SetBorderWidthAll(1);
            style.BorderWidthBottom=dim||down?1:2;
            button.AddThemeStyleboxOverride(state,style);
        }
        button.AddThemeColorOverride("font_color",primary ? Gold : Ivory);
        button.AddThemeColorOverride("font_hover_color",new Color("fff3c3"));
        button.AddThemeColorOverride("font_pressed_color",new Color("ffe09e"));
        button.AddThemeColorOverride("font_disabled_color",new Color("77908d"));
    }
}

// Dragging is a GUI gesture, never a game or policy action. Persist a preferred
// normalized top-left point; expanding the body only clamps the rendered position.
internal sealed class PanelLayout
{
    private readonly PanelContainer panel;
    private readonly Window window;
    private readonly string file;
    private Vector2? preferred, grab;
    public bool Dragging => grab.HasValue;
    internal PanelLayout(PanelContainer panel, Control handle, Window window, string file)
    {
        this.panel=panel; this.window=window; this.file=file;
        try
        {
            var parts=File.ReadAllText(file).Split(',');
            if (parts.Length==2 && float.TryParse(parts[0],CultureInfo.InvariantCulture,out var x) &&
                float.TryParse(parts[1],CultureInfo.InvariantCulture,out var y) && x is >= 0 and <=1 && y is >= 0 and <=1)
                preferred=new Vector2(x,y);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        handle.MouseFilter=Control.MouseFilterEnum.Stop;
        handle.MouseDefaultCursorShape=Control.CursorShape.Move;
        handle.TooltipText="按住拖动面板，双击恢复默认位置";
        handle.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } click)
            {
                if (click.Pressed && click.DoubleClick) { grab=null; preferred=null; Fit(); Save(); }
                else if (click.Pressed) grab=handle.GetGlobalTransformWithCanvas()*click.Position-panel.Position;
                else { grab=null; Save(); }
                handle.AcceptEvent();
            }
            else if (e is InputEventMouseMotion motion && grab is Vector2 offset)
            {
                if (!motion.ButtonMask.HasFlag(MouseButtonMask.Left)) { grab=null; return; }
                Move(handle.GetGlobalTransformWithCanvas()*motion.Position-offset);
                handle.AcceptEvent();
            }
        };
        panel.VisibilityChanged += () => { if (!panel.Visible) grab=null; };
        window.FocusExited += End;
    }
    public void Close() => window.FocusExited -= End;
    private void End() { if (grab.HasValue) { grab=null; Save(); } }
    private void Save()
    {
        try
        {
            if (preferred is not Vector2 p) File.Delete(file);
            else File.WriteAllText(file,FormattableString.Invariant($"{p.X:R},{p.Y:R}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { GD.PrintErr("爬塔助手无法保存面板位置"); }
    }
    internal void Move(Vector2 point)
    {
        var size=window.GetVisibleRect().Size;
        if (size.X<=0 || size.Y<=0) return;
        preferred=(point/size).Clamp(Vector2.Zero,Vector2.One);
        Fit();
    }
    public void Fit()
    {
        if (!panel.IsInsideTree()) return;
        panel.ResetSize();
        var size=window.GetVisibleRect().Size;
        if (size.X<=20 || size.Y<=20 || panel.Size.X<=0 || panel.Size.Y<=0) return;
        float k=Math.Min(1f,Math.Min((size.X-16)/panel.Size.X,(size.Y-16)/panel.Size.Y));
        panel.Scale=Vector2.One*k;
        var point=preferred is Vector2 p ? p*size : new Vector2(16,72);
        panel.Position=point.Clamp(Vector2.One*8,(size-panel.Size*k-Vector2.One*8).Max(Vector2.One*8)).Round();
    }
}
