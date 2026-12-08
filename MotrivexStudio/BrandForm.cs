namespace MotrivexStudio;

sealed class BrandForm : Form
{
    internal const string Product = "MOTRIVEX Studio";
    internal const string Tagline = "Precision in Motion.";

    internal BrandForm(bool splash)
    {
        Text = splash ? Product : $"关于 {Product}";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(370, splash ? 220 : 275);
        StartPosition = splash ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ControlBox = !splash;
        ShowInTaskbar = false;
        BackColor = StudioTheme.Panel;
        ForeColor = StudioTheme.Text;
        Font = StudioTheme.Font();

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(20, 14, 20, 14), ColumnCount = 1
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 108));
        var image = new PictureBox
        {
            Dock = DockStyle.Fill, BackColor = StudioTheme.LogoSurface, SizeMode = PictureBoxSizeMode.Zoom,
            Margin = new Padding(0, 0, 0, 10), Image = ReadLogo(), AccessibleName = "MOTRIVEX Logo"
        };
        Disposed += (_, _) => image.Image?.Dispose();
        layout.Controls.Add(image, 0, 0);

        var name = StudioTheme.Label(Product);
        name.Font = StudioTheme.Font(19, FontStyle.Bold);
        AddCentered(layout, name);
        AddCentered(layout, StudioTheme.Label(Tagline, StudioTheme.Accent));
        if (!splash)
        {
            var version = typeof(BrandForm).Assembly.GetName().Version?.ToString(3);
            AddCentered(layout, StudioTheme.Label($"版本 {version}", StudioTheme.Muted));
            var close = StudioTheme.Button("关闭");
            close.Click += (_, _) => Close();
            CancelButton = close;
            AddCentered(layout, close);
        }

        Controls.Add(layout);
    }

    static void AddCentered(TableLayoutPanel layout, Control element)
    {
        element.Anchor = AnchorStyles.None;
        element.Margin = new Padding(0, 5, 0, 0);
        var row = layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(element, 0, row);
    }

    internal static Bitmap ReadLogo()
    {
        using var resource = typeof(BrandForm).Assembly.GetManifestResourceStream("MotrivexLogo.png")
            ?? throw new InvalidOperationException("找不到内置 MOTRIVEX Logo。");
        using var image = Image.FromStream(resource);
        return new Bitmap(image);
    }
}
