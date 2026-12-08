namespace MotrivexStudio;

public partial class WheelWorkbench
{
    readonly PictureBox brand = new();
    readonly DataGridView stations = new();
    readonly CurrentTrend trend = new();
    readonly RichTextBox events = new();
    readonly NumericUpDown device = new() { Maximum = 15, Width = 65, AccessibleName = "设备索引" };
    readonly NumericUpDown channel = new() { Maximum = 1, Width = 57, AccessibleName = "CAN 通道" };
    readonly ComboBox rate = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 86, AccessibleName = "波特率 (kbps)" };
    readonly CheckBox permit = new PermissionCheckBox() { Text = "允许发送运行指令", AccessibleName = "允许发送运行指令", AutoSize = true, ForeColor = StudioTheme.Warning };
    readonly CheckBox focusTrend = new() { Text = "只看当前站点", AutoSize = true };
    readonly Label connectionState = StudioTheme.Label("未连接 · 发送运行命令前需确认", StudioTheme.Muted);
    readonly Label onlineValue = StudioTheme.Label("0");
    readonly Label controlledValue = StudioTheme.Label("0");
    readonly Label rpmValue = StudioTheme.Label("—");
    readonly Label currentValue = StudioTheme.Label("—");
    readonly Label statusDot = StudioTheme.Label("●", StudioTheme.Muted);

    readonly Button connect = StudioTheme.Button("连接适配器");
    readonly Button stop = StudioTheme.Button("停止全部受控站点");
    readonly Button addNode = StudioTheme.Button("添加站点");
    readonly Button editNode = StudioTheme.Button("站点设置");
    readonly Button removeNode = StudioTheme.Button("移除站点");
    readonly Button enableServo = StudioTheme.Button("伺服使能 ▾");
    readonly Button speed = StudioTheme.Button("速度模式 · 运行勾选站点");
    readonly Button position = StudioTheme.Button("位置模式 · 执行勾选站点");
    readonly Button fault = StudioTheme.Button("读取故障");
    readonly Button reset = StudioTheme.Button("复位故障");
    readonly Button clearLog = StudioTheme.Button("清空日志");
    readonly Button noiseButton = StudioTheme.Button("噪声监测与记录");
    readonly Button manualButton = StudioTheme.Button("使用说明");

    void InitializeComponent()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = StudioTheme.Background;
        ForeColor = StudioTheme.Text;
        Font = StudioTheme.Font();
        ClientSize = new Size(1260, 790);
        MinimumSize = new Size(900, 670);
        StartPosition = FormStartPosition.CenterScreen;
        Text = BrandForm.Product;

        var root = Grid(2);
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 188));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(BuildNavigation(), 0, 0);

        var main = Grid();
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 53));
        main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        main.Controls.Add(BuildStatusBar(), 0, 0);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
        var workspace = BuildWorkspace();
        workspace.Dock = DockStyle.Top;
        // 高 DPI 或矮屏时保留表格和趋势图的可用高度。
        void FitWorkspace() => workspace.Height = Math.Max(scroll.ClientSize.Height, LogicalToDeviceUnits(650));
        scroll.ClientSizeChanged += (_, _) => FitWorkspace();
        DpiChanged += (_, _) => BeginInvoke(FitWorkspace);
        scroll.Controls.Add(workspace);
        FitWorkspace();
        main.Controls.Add(scroll, 0, 1);
        root.Controls.Add(main, 1, 0);
        Controls.Add(root);
        ResumeLayout();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var workingArea = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(MinimumSize.Width, workingArea.Width), Math.Min(MinimumSize.Height, workingArea.Height));
        Size = new Size(Math.Min(Width, workingArea.Width), Math.Min(Height, workingArea.Height));
        CenterToScreen();
    }

    Control BuildNavigation()
    {
        var nav = Grid();
        nav.BackColor = StudioTheme.Panel;
        nav.Padding = new Padding(14, 20, 14, 14);
        brand.Dock = DockStyle.Fill;
        brand.BackColor = StudioTheme.LogoSurface;
        brand.SizeMode = PictureBoxSizeMode.Zoom;
        brand.AccessibleName = "MOTRIVEX Logo";
        brand.Margin = new Padding(0, 2, 0, 10);
        nav.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
        nav.Controls.Add(brand, 0, 0);
        AddAuto(nav, new Label
        {
            Text = BrandForm.Product, AutoSize = true, Font = StudioTheme.Font(13, FontStyle.Bold),
            Margin = new Padding(0, 4, 0, 3)
        });
        AddAuto(nav, new Label
        {
            Text = BrandForm.Tagline, AutoSize = true, ForeColor = StudioTheme.Muted, Margin = new Padding(0, 0, 0, 30)
        });

        var workspace = StudioTheme.Button("伺服工作台");
        StudioTheme.PaintButton(workspace, StudioTheme.Accent);
        workspace.Click += (_, _) => stations.Focus();
        var about = StudioTheme.Button("关于");
        about.Click += (_, _) => ShowAbout();
        foreach (var button in new[] { workspace, noiseButton, manualButton, about })
        {
            button.Dock = DockStyle.Top;
            button.Margin = new Padding(0, 0, 0, 9);
            button.TextAlign = ContentAlignment.MiddleLeft;
            AddAuto(nav, button);
        }
        nav.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        return nav;
    }

    Control BuildStatusBar()
    {
        var bar = Grid(2);
        bar.AutoSize = true;
        bar.BackColor = StudioTheme.Panel;
        bar.Padding = new Padding(16, 10, 16, 10);
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var status = Flow(Title("CAN 设备状态", 10), statusDot, connectionState);
        bar.Controls.Add(status, 0, 0);
        stop.Anchor = AnchorStyles.Right;
        stop.Margin = Padding.Empty;
        bar.Controls.Add(stop, 1, 0);
        return bar;
    }

    Control BuildWorkspace()
    {
        var body = Grid();
        body.Padding = new Padding(14);
        rate.Items.AddRange(["1000", "500", "250"]);
        rate.DrawMode = DrawMode.OwnerDrawFixed;
        rate.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using var fill = new SolidBrush(selected ? StudioTheme.Focus : StudioTheme.Background);
            e.Graphics.FillRectangle(fill, e.Bounds);
            TextRenderer.DrawText(e.Graphics, rate.Items[e.Index]?.ToString() ?? string.Empty, rate.Font, e.Bounds,
                rate.Enabled ? StudioTheme.Text : StudioTheme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        };
        foreach (var entry in new Control[] { device, channel, rate })
        {
            entry.BackColor = StudioTheme.Panel;
            entry.ForeColor = StudioTheme.Text;
        }
        StudioTheme.PaintButton(connect, StudioTheme.Accent);
        var settings = Flow(StudioTheme.Label("设备", StudioTheme.Muted), device,
            StudioTheme.Label("通道", StudioTheme.Muted), channel,
            StudioTheme.Label("波特率 (kbps)", StudioTheme.Muted), rate, connect);
        var transport = Surface();
        AddAuto(transport, settings);
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        body.Controls.Add(transport, 0, 0);

        var cards = Grid(4);
        for (int i = 0; i < 4; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        cards.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        cards.Controls.Add(Card("在线站点", onlineValue, StudioTheme.Accent), 0, 0);
        cards.Controls.Add(Card("受控站点", controlledValue, StudioTheme.Warning), 1, 0);
        cards.Controls.Add(Card("当前站点 / 转速 (RPM)", rpmValue, StudioTheme.Data), 2, 0);
        var amps = Card("当前站点 / U 相电流 (A)", currentValue, StudioTheme.Accent);
        amps.Margin = new Padding(0, 0, 0, 10);
        cards.Controls.Add(amps, 3, 0);
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        body.Controls.Add(cards, 0, 1);

        var stationPanel = Surface();
        AddAuto(stationPanel, Flow(Title("站点列表"), addNode, editNode, removeNode, permit));
        stations.Dock = DockStyle.Fill;
        stations.Margin = new Padding(0, 3, 0, 7);
        stations.BackgroundColor = StudioTheme.Background;
        stations.GridColor = StudioTheme.Border;
        stations.BorderStyle = BorderStyle.None;
        stations.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        stations.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        stations.DefaultCellStyle.BackColor = StudioTheme.Background;
        stations.DefaultCellStyle.ForeColor = StudioTheme.Text;
        stations.DefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
        stations.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(20, 32, 51);
        stations.ColumnHeadersDefaultCellStyle.ForeColor = StudioTheme.Muted;
        stations.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        stations.AllowUserToAddRows = false;
        stations.AllowUserToDeleteRows = false;
        stations.AllowUserToResizeRows = false;
        stations.MultiSelect = false;
        stations.RowHeadersVisible = false;
        stations.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        stations.AccessibleName = "站点列表";
        AddPercent(stationPanel, stations, 100);
        AddAuto(stationPanel, Flow(enableServo, speed, position, fault, reset));
        AddPercent(body, stationPanel, 50);

        var wavePanel = Surface();
        AddAuto(wavePanel, Flow(Title("实时电流波形"),
            StudioTheme.Label("U 相有效值 · 最近 20 秒", StudioTheme.Muted), focusTrend));
        trend.Dock = DockStyle.Fill;
        trend.Margin = new Padding(0, 3, 0, 0);
        trend.AccessibleName = "实时电流波形";
        AddPercent(wavePanel, trend, 100);
        AddPercent(body, wavePanel, 50);

        var logPanel = Surface();
        logPanel.Margin = Padding.Empty;
        AddAuto(logPanel, Flow(Title("事件日志"), clearLog));
        events.BackColor = StudioTheme.Background;
        events.ForeColor = StudioTheme.Text;
        events.BorderStyle = BorderStyle.None;
        events.DetectUrls = false;
        events.ReadOnly = true;
        events.Dock = DockStyle.Fill;
        events.Margin = new Padding(0, 3, 0, 0);
        events.AccessibleName = "事件日志";
        AddPercent(logPanel, events, 100);
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
        body.Controls.Add(logPanel, 0, body.RowStyles.Count - 1);
        return body;
    }

    // 监控卡片只读取现有状态及表格中的反馈，不发起额外总线请求。
    void RefreshDashboard()
    {
        var row = stations.CurrentRow;
        int online = 0;
        if (bus != null)
        {
            foreach (DataGridViewRow station in stations.Rows)
            {
                if (station.Tag is WheelAxis axis && lastSample.ContainsKey(axis.Node)
                    && !retry.ContainsKey(axis.Node))
                    online++;
            }
        }
        statusDot.ForeColor = bus == null ? StudioTheme.Muted : online > 0 ? StudioTheme.Accent : StudioTheme.Warning;
        SetText(onlineValue, online.ToString());
        SetText(controlledValue, owned.Count.ToString());
        SetText(rpmValue, row?.Cells["actualRpm"].Value?.ToString() ?? "—");
        SetText(currentValue, row?.Cells["current"].Value?.ToString() ?? "—");
    }

    static void SetText(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
    }

    BrandForm? aboutWindow;
    void ShowAbout()
    {
        if (aboutWindow is not { IsDisposed: false })
        {
            aboutWindow = new BrandForm(false);
            aboutWindow.Show(this);
        }
        aboutWindow.Activate();
    }

    static TableLayoutPanel Grid(int columns = 1)
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = columns, Margin = Padding.Empty };
        if (columns == 1) panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return panel;
    }

    static TableLayoutPanel Surface()
    {
        var panel = Grid();
        panel.BackColor = StudioTheme.Panel;
        panel.Padding = new Padding(10, 6, 10, 8);
        panel.Margin = new Padding(0, 0, 0, 10);
        panel.MinimumSize = new Size(0, 0);
        return panel;
    }

    static Control Card(string title, Label value, Color accent)
    {
        var card = Surface();
        card.Margin = new Padding(0, 0, 10, 10);
        card.Padding = new Padding(12, 5, 6, 4);
        AddAuto(card, StudioTheme.Label(title, StudioTheme.Muted));
        value.ForeColor = accent == StudioTheme.Data ? Color.FromArgb(125, 179, 255) : accent;
        value.Font = StudioTheme.Font(17, FontStyle.Bold);
        value.AccessibleDescription = title;
        AddPercent(card, value, 100);
        return card;
    }

    static FlowLayoutPanel Flow(params Control[] controls)
    {
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty
        };
        foreach (var control in controls)
        {
            control.Margin = new Padding(0, control is Button ? 0 : 6, 9, 2);
            panel.Controls.Add(control);
        }
        return panel;
    }

    static Label Title(string text, int size = 11)
    {
        var title = StudioTheme.Label(text);
        title.Font = StudioTheme.Font(size, FontStyle.Bold);
        return title;
    }

    static void AddAuto(TableLayoutPanel panel, Control control)
    {
        int row = panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.Controls.Add(control, 0, row);
    }

    static void AddPercent(TableLayoutPanel panel, Control control, float weight)
    {
        int row = panel.RowStyles.Add(new RowStyle(SizeType.Percent, weight));
        panel.Controls.Add(control, 0, row);
    }
}
