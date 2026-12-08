namespace MotrivexStudio;

static class StudioTheme
{
    internal static readonly Color Background = Color.FromArgb(15, 23, 42);
    internal static readonly Color Panel = Color.FromArgb(30, 41, 59);
    internal static readonly Color Border = Color.FromArgb(51, 65, 85);
    internal static readonly Color Accent = Color.FromArgb(0, 201, 167);
    internal static readonly Color Data = Color.FromArgb(59, 130, 246);
    internal static readonly Color Warning = Color.FromArgb(245, 158, 11);
    internal static readonly Color Text = Color.FromArgb(241, 245, 249);
    internal static readonly Color Muted = Color.FromArgb(174, 192, 211);
    internal static readonly Color Focus = Color.FromArgb(28, 63, 81);
    internal static readonly Color Stop = Color.FromArgb(166, 44, 54);
    internal static readonly Color LogoSurface = Color.FromArgb(240, 250, 253);

    internal static Font Font(float size = 9, FontStyle style = FontStyle.Regular)
        => new("Microsoft YaHei UI", size, style);

    internal static Label Label(string text, Color? color = null) => new()
    {
        Text = text, ForeColor = color ?? Text, AutoSize = true,
        Margin = Padding.Empty, Anchor = AnchorStyles.Left
    };

    internal static Button Button(string text)
    {
        var button = new ThemeButton
        {
            Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(76, 32), Padding = new Padding(8, 2, 8, 2),
            Margin = new Padding(0, 0, 6, 0)
        };
        StyleButton(button);
        return button;
    }

    internal static void StyleButton(Button button)
    {
        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = Border;
        button.FlatAppearance.MouseOverBackColor = Focus;
        PaintButton(button, Panel);
    }

    internal static void PaintButton(Button button, Color background)
    {
        button.BackColor = background;
        button.ForeColor = background == Accent ? Background : Text;
        button.FlatAppearance.MouseOverBackColor = background == Accent
            ? Color.FromArgb(89, 235, 208)
            : background == Stop ? Color.FromArgb(195, 55, 68) : Focus;
    }

    // 统一辅助窗口的原生控件配色，保留各窗口的布局及业务逻辑。
    internal static void Apply(Control root)
    {
        root.ForeColor = Text;
        root.BackColor = Background;
        foreach (Control child in root.Controls)
        {
            switch (child)
            {
                case Button button:
                    StyleButton(button);
                    break;
                case TextBoxBase or ListBox or ComboBox or NumericUpDown:
                    child.ForeColor = Text;
                    child.BackColor = Panel;
                    break;
                case not CurrentTrend:
                    Apply(child);
                    break;
            }
        }
    }
}

sealed class ThemeButton : Button
{
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Enabled)
        {
            base.OnPaint(e);
            return;
        }

        // 保留禁用状态，同时让文字在深色面板上保持可读。
        e.Graphics.Clear(StudioTheme.Background);
        using var outline = new Pen(StudioTheme.Border);
        e.Graphics.DrawRectangle(outline, 0, 0, Width - 1, Height - 1);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, StudioTheme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

sealed class PermissionCheckBox : CheckBox
{
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Enabled)
        {
            base.OnPaint(e);
            return;
        }
        e.Graphics.Clear(BackColor);
        var state = Checked ? System.Windows.Forms.VisualStyles.CheckBoxState.CheckedDisabled
            : System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedDisabled;
        var glyph = CheckBoxRenderer.GetGlyphSize(e.Graphics, state);
        CheckBoxRenderer.DrawCheckBox(e.Graphics, new Point(0, (Height - glyph.Height) / 2), state);
        int left = glyph.Width + LogicalToDeviceUnits(4);
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(left, 0, Math.Max(0, Width - left), Height),
            StudioTheme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}