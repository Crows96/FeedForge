using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace FeedForge;

/// <summary>
/// Плоская кнопка панели команд: скруглённые углы, состояния «под курсором» и «нажата», главная кнопка цветом.
/// Иконка берётся из системного шрифта значков Windows (Segoe Fluent Icons / Segoe MDL2 Assets).
/// Если шрифта нет, вместо иконки рисуется Fallback (например, «▶ ») перед текстом.
/// </summary>
public sealed class ToolButton : Button
{
    private static readonly string? IconFontName = FindIconFont();
    private static readonly Font? IconFont = IconFontName == null ? null : new Font(IconFontName, 10F);

    private static readonly Color Accent = Color.FromArgb(0, 95, 184);
    private static readonly Color AccentHover = Color.FromArgb(0, 84, 166);
    private static readonly Color AccentPressed = Color.FromArgb(0, 72, 143);

    private bool hover, pressed;

    /// <summary>Главная кнопка окна: залита цветом.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Primary { get; set; }

    /// <summary>Символ из шрифта значков (например, "\uE768" — «воспроизвести»).</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? Glyph { get; set; }

    /// <summary>Что показать вместо иконки, если шрифта значков нет.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Fallback { get; set; } = "";

    public ToolButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Height = 28;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    private static string? FindIconFont()
    {
        foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            if (FontFamily.Families.Any(f => f.Name == name)) return name;
        return null;
    }

    private bool ShowGlyph => Glyph != null && IconFont != null;

    private string ShownText => (Glyph != null && IconFont == null ? Fallback : "") + Text;

    private (int GlyphW, int TextW) Measure()
    {
        int glyphW = ShowGlyph ? TextRenderer.MeasureText(Glyph!, IconFont!, new Size(100, 100), TextFormatFlags.NoPadding).Width : 0;
        int textW = ShownText.Length > 0
            ? TextRenderer.MeasureText(ShownText, Font, new Size(1000, 100), TextFormatFlags.NoPadding).Width
            : 0;
        return (glyphW, textW);
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var (glyphW, textW) = Measure();
        int gap = glyphW > 0 && textW > 0 ? 5 : 0;
        int content = glyphW + gap + textW;
        int width = ShownText.Length == 0 ? Math.Max(30, content + 16) : content + 20;
        return new Size(width, Math.Max(28, Height));
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? SystemColors.Control);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color back, fore, border;
        if (!Enabled)
        {
            back = Color.FromArgb(246, 246, 246);
            fore = Color.FromArgb(160, 160, 160);
            border = Color.FromArgb(228, 228, 228);
        }
        else if (Primary)
        {
            back = pressed ? AccentPressed : hover ? AccentHover : Accent;
            fore = Color.White;
            border = back;
        }
        else
        {
            back = pressed ? Color.FromArgb(229, 229, 229) : hover ? Color.FromArgb(243, 243, 243) : Color.White;
            fore = SystemColors.ControlText;
            border = hover || pressed ? Color.FromArgb(170, 170, 170) : Color.FromArgb(204, 204, 204);
        }

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = RoundedRect(rect, 5))
        using (var fill = new SolidBrush(back))
        using (var pen = new Pen(border))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }

        var (glyphW, textW) = Measure();
        int gap = glyphW > 0 && textW > 0 ? 5 : 0;
        int total = glyphW + gap + textW;
        int x = Math.Max(0, (Width - total) / 2);
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.Left;

        if (glyphW > 0)
        {
            TextRenderer.DrawText(g, Glyph!, IconFont!, new Rectangle(x, 0, glyphW + 2, Height), fore, flags);
            x += glyphW + gap;
        }
        if (textW > 0)
            TextRenderer.DrawText(g, ShownText, Font, new Rectangle(x, 0, textW + 4, Height), fore, flags);

        if (Focused && ShowFocusCues && Enabled)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(rect, -3, -3));
    }

    private static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}


/// <summary>
/// Карточка настроек: белый блок с рамкой и заголовком. Сворачиваемая карточка по щелчку на заголовке
/// прячет содержимое и показывает в заголовке краткую сводку (Summary).
/// </summary>
public sealed class SettingsCard : FlowLayoutPanel
{
    private readonly Panel header = new() { Height = 24, Margin = new Padding(0, 0, 0, 4) };
    private readonly Label lblTitle = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 9.5F), Location = new Point(0, 2) };
    private readonly Label lblSummary = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Visible = false };
    private readonly Label lblChevron = new() { AutoSize = true, ForeColor = SystemColors.GrayText };
    private readonly List<Control> content = new();
    private readonly bool collapsible;
    private bool expanded;

    public SettingsCard(string title, bool collapsible = false, bool expanded = true)
    {
        this.collapsible = collapsible;
        this.expanded = expanded || !collapsible;
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Color.White;
        Padding = new Padding(14, 10, 14, 10);
        Margin = new Padding(0, 0, 0, 10);
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);

        lblTitle.Text = title;
        header.Controls.Add(lblTitle);
        if (collapsible)
        {
            header.Controls.Add(lblSummary);
            header.Controls.Add(lblChevron);
            foreach (Control c in new Control[] { header, lblTitle, lblSummary, lblChevron })
            {
                c.Cursor = Cursors.Hand;
                c.Click += (_, _) => Expanded = !Expanded;
            }
        }
        header.Resize += (_, _) => LayoutHeader();
        Controls.Add(header);
        UpdateChevron();
    }

    /// <summary>Краткая сводка, которую видно в заголовке свёрнутой карточки.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Summary
    {
        get => lblSummary.Text;
        set { lblSummary.Text = value; LayoutHeader(); }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Expanded
    {
        get => expanded;
        set
        {
            if (!collapsible) return;
            expanded = value;
            foreach (var c in content) c.Visible = value;
            UpdateChevron();
            LayoutHeader();
            PerformLayout();
        }
    }

    public void AddContent(params Control[] controls)
    {
        foreach (var c in controls)
        {
            Controls.Add(c);
            content.Add(c);
            if (!expanded) c.Visible = false;
        }
    }

    private void UpdateChevron() => lblChevron.Text = expanded ? "▾" : "▸";

    private void LayoutHeader()
    {
        if (!collapsible) return;
        lblChevron.Location = new Point(Math.Max(0, header.Width - lblChevron.Width), 3);
        lblSummary.Visible = !expanded && lblSummary.Text.Length > 0;
        lblSummary.Location = new Point(Math.Max(lblTitle.Right + 12, lblChevron.Left - lblSummary.Width - 10), 3);
    }

    /// <summary>Задать ширину карточки. Заголовок подгоняется под неё, а не наоборот: так карточка может и сужаться.</summary>
    public void SetWidth(int width)
    {
        SuspendLayout();
        MinimumSize = new Size(width, 0);
        header.Width = Math.Max(100, width - Padding.Horizontal - 2);
        LayoutHeader();
        ResumeLayout(true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.FromArgb(222, 222, 222));
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }
}

/// <summary>Значок программы (встроен в exe): заголовок окон и панель задач.</summary>
public static class AppIcon
{
    private static Icon? icon;

    public static Icon? Get()
    {
        if (icon != null) return icon;
        try
        {
            using var s = typeof(AppIcon).Assembly.GetManifestResourceStream("FeedForge.ico");
            if (s != null) icon = new Icon(s);
        }
        catch { }   // нет значка — не страшно, окно просто покажет стандартный
        return icon;
    }
}
