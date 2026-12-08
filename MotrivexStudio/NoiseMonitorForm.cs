namespace MotrivexStudio;

sealed class NoiseMonitorForm : Form
{
    readonly ComboBox ports = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 105, AccessibleName = "COM 串口" };
    readonly NumericUpDown baud = Number(1200, 115200, 9600);
    readonly NumericUpDown address = Number(1, 249, 1);
    readonly NumericUpDown divisor = Number(0.000001m, 100000, 1, 6);
    readonly NumericUpDown period = Number(100, 60000, 500);
    readonly NumericUpDown threshold = Number(30, 130, 85, 1);
    readonly CheckBox scaleConfirmed = new() { Text = "倍率已确认", AutoSize = true, Margin = new Padding(8, 7, 3, 3) };
    readonly Button refresh = ButtonFor("刷新串口");
    readonly Button connect = ButtonFor("连接");
    readonly Button disconnect = ButtonFor("断开");
    readonly Button recording = ButtonFor("记录并导出 CSV");
    readonly TextBox exportFolder = new()
    {
        Width = 410, AccessibleName = "CSV 导出目录",
        Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MOTRIVEXStudio", "测试记录")
    };
    readonly Label connection = LabelFor("未连接");
    readonly Label current = LabelFor("原始值 —     实时噪声 —     最大 —     最小 —");
    readonly Label validity = LabelFor("等待传感器反馈");
    readonly Label alarm = LabelFor("报警待确认");
    readonly Label recordStatus = LabelFor("CSV 未记录");
    readonly CurrentTrend noise = new("dB", "等待已确认倍率的噪声反馈。");
    readonly CurrentTrend amp;
    readonly TestRecorder recorder;
    readonly Action<string> log;
    readonly System.Windows.Forms.Timer refreshTrends = new() { Interval = 250 };
    CancellationTokenSource? cancellation;
    Task? worker;
    int session;
    bool shuttingDown;
    decimal? min, max;
    bool overLimit;
    string? lastError;

    public NoiseMonitorForm(CurrentTrend source, TestRecorder recorder, Action<string> log)
    {
        this.recorder = recorder;
        this.log = log;
        amp = new CurrentTrend(source);
        SuspendLayout();
        Text = "MOTRIVEX Studio · 噪声监测与记录";
        Font = new Font("Microsoft YaHei UI", 9F);
        ClientSize = new Size(980, 650);
        MinimumSize = new Size(720, 480);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        amp.Dock = noise.Dock = DockStyle.Fill;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(12) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(layout, Flow(LabelFor("COM"), ports, refresh, LabelFor("波特率"), baud, LabelFor("站号"), address, connect, disconnect, connection));
        AddRow(layout, Flow(LabelFor("除数"), divisor, scaleConfirmed, LabelFor("周期 ms"), period, LabelFor("报警阈值 dB"), threshold));
        AddRow(layout, Flow(LabelFor("SM8765B  ·  Modbus RTU  ·  8N1  ·  03h/40001  ·  dB = 原始值 ÷ 除数")));
        AddRow(layout, Flow(current, validity, alarm));
        AddRow(layout, LabelFor("噪声波形 · 近 20 秒"));
        AddRow(layout, noise, 50);
        AddRow(layout, LabelFor("电流波形 · 同一测试时间轴"));
        AddRow(layout, amp, 50);
        AddRow(layout, Flow(LabelFor("导出目录"), exportFolder, recording, recordStatus));
        Controls.Add(layout);
        StudioTheme.Apply(this);

        refresh.Click += (_, _) => RefreshPorts();
        connect.Click += (_, _) => StartSensor();
        disconnect.Click += async (_, _) => await StopSensorAsync();
        recording.Click += async (_, _) => await ToggleRecordingAsync();
        refreshTrends.Tick += (_, _) =>
        {
            noise.Invalidate();
            amp.Invalidate();
            ShowRecorderStatus();
        };
        VisibleChanged += (_, _) => refreshTrends.Enabled = Visible;
        Disposed += (_, _) => refreshTrends.Dispose();

        // 用户关闭监测窗口时保留采集会话。断开按钮和应用退出流程负责释放端口。
        FormClosing += (_, e) =>
        {
            if (!shuttingDown && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
        };
        RefreshPorts();
        UpdateButtons();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromControl(Owner ?? this).WorkingArea;
        MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height));
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
    }

    void RefreshPorts()
    {
        string? previous = ports.SelectedItem as string;
        try
        {
            var available = NoiseSensor.GetPorts();
            ports.Items.Clear();
            ports.Items.AddRange(available);
            ports.SelectedIndex = previous != null && ports.Items.Contains(previous) ? ports.Items.IndexOf(previous)
                : available.Length > 0 ? 0 : -1;
            connection.Text = available.Length == 0 ? "未发现 COM 串口" : "请选择串口并连接";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            connection.Text = "无法读取 COM 列表";
            log($"RS485 串口枚举失败：{ex.Message}");
        }
    }

    void StartSensor()
    {
        if (worker != null || shuttingDown) return;
        if (ports.SelectedItem is not string port)
        {
            connection.Text = "请连接 USB-RS485 并刷新串口";
            return;
        }

        var settings = new NoiseSettings(port, (int)baud.Value, (byte)address.Value, divisor.Value,
            scaleConfirmed.Checked, (int)period.Value, threshold.Value);
        cancellation = new CancellationTokenSource();
        int currentSession = ++session;
        noise.Clear();
        min = max = null;
        overLimit = false;
        lastError = null;
        connection.Text = "连接中 · 等待有效 Modbus 响应";
        current.Text = "原始值 —     实时噪声 —     最大 —     最小 —";
        validity.Text = "等待传感器反馈";
        alarm.Text = "报警待确认";
        alarm.ForeColor = ForeColor;
        worker = ObserveAsync(settings, currentSession, cancellation);
        UpdateButtons();
    }

    async Task ObserveAsync(NoiseSettings settings, int currentSession, CancellationTokenSource token)
    {
        var progress = new Progress<NoiseReading>(reading =>
        {
            if (session == currentSession) Apply(settings, reading);
        });
        try { await NoiseSensor.CollectAsync(settings, progress, token.Token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or TimeoutException)
        {
            if (!token.IsCancellationRequested)
            {
                Apply(settings, new NoiseReading(TestClock.Now(), null, null, false, ex.Message));
                connection.Text = "串口已关闭 · 刷新后重新连接";
            }
        }
        finally
        {
            ++session;
            cancellation = null;
            worker = null;
            token.Dispose();
            UpdateButtons();
        }
    }

    void Apply(NoiseSettings settings, NoiseReading reading)
    {
        connection.Text = reading.HasResponse ? $"{settings.Port} 已连接 · 有效响应" : "通信异常 · 等待恢复";
        validity.Text = reading.Status;
        if (reading.Valid && reading.Decibels is { } db)
        {
            min = min.HasValue ? Math.Min(min.Value, db) : db;
            max = max.HasValue ? Math.Max(max.Value, db) : db;
        }

        double? decibels = reading.Decibels is { } value ? (double)value : null;
        noise.Record(settings.Address, reading.Valid ? decibels : null, reading.Time.Seconds);
        current.Text = $"原始值 {reading.Raw?.ToString() ?? "—"}     实时噪声 {Format(reading.Valid ? reading.Decibels : null)}" +
            $"     最大 {Format(max)}     最小 {Format(min)}";

        bool exceeded = reading.Valid && reading.Decibels > settings.AlarmThreshold;
        if (exceeded && !overLimit)
            log($"站点 {settings.Address} 噪声超限：{Format(reading.Decibels)}，阈值 {settings.AlarmThreshold:0.0} dB。");
        overLimit = exceeded;
        alarm.Text = exceeded ? "噪声超限" : reading.Valid ? "未超限" : "报警待确认";
        alarm.ForeColor = exceeded ? StudioTheme.Warning : ForeColor;

        if (!reading.HasResponse && lastError != reading.Status)
        {
            log($"RS485 站点 {settings.Address}：{reading.Status}。");
            lastError = reading.Status;
        }
        if (reading.HasResponse) lastError = null;

        recorder.Record(new("噪声", reading.Time, settings.Address, reading.Raw, decibels, "dB",
            reading.Valid, reading.Status, exceeded));
    }

    async Task StopSensorAsync()
    {
        if (worker is not { } active) return;
        cancellation?.Cancel();
        connection.Text = "正在关闭串口";
        disconnect.Enabled = false;
        await active;
        connection.Text = "已断开";
        validity.Text = "采集已停止";
        alarm.Text = "报警待确认";
        alarm.ForeColor = ForeColor;
        current.Text = $"原始值 —     实时噪声 —     最大 {Format(max)}     最小 {Format(min)}";
        noise.Clear();
    }

    async Task ToggleRecordingAsync()
    {
        recording.Enabled = false;
        try
        {
            if (recorder.IsRecording)
            {
                await recorder.StopAsync();
                log($"测试记录结束：{recorder.FilePath}");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(exportFolder.Text))
                {
                    recordStatus.Text = "请填写导出目录。";
                    return;
                }

                // 直接用配置的目录开始记录，避免用模态文件对话框阻塞主窗体。
                string folder = Path.GetFullPath(exportFolder.Text.Trim());
                recorder.Start(Path.Combine(folder, $"舵轮测试-{DateTime.Now:yyyyMMdd-HHmmss-fff}.csv"));
            }
            exportFolder.Enabled = !recorder.IsRecording;
            ShowRecorderStatus();
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            log($"无法开始 CSV 记录：{ex.Message}");
        }
        finally { recording.Enabled = !shuttingDown; }
    }

    void ShowRecorderStatus()
    {
        recording.Text = recorder.IsRecording ? "停止记录" : "记录并导出 CSV";
        recordStatus.Text = recorder.Error is { } failure ? $"CSV 写入异常：{failure}"
            : recorder.IsRecording ? $"记录中 · {Path.GetFileName(recorder.FilePath)} · 丢弃 {recorder.Dropped} 条"
            : recorder.FilePath != null ? $"已保存 · {Path.GetFileName(recorder.FilePath)}" : "CSV 未记录";
    }

    internal async Task ShutdownAsync()
    {
        shuttingDown = true;
        UpdateButtons();
        recording.Enabled = false;
        await StopSensorAsync();
        await recorder.StopAsync();
        Close();
    }

    void UpdateButtons()
    {
        bool idle = worker == null && !shuttingDown;
        ports.Enabled = baud.Enabled = address.Enabled = divisor.Enabled = period.Enabled =
            scaleConfirmed.Enabled = threshold.Enabled = refresh.Enabled = connect.Enabled = idle;
        disconnect.Enabled = worker != null && !shuttingDown;
    }

    static string Format(decimal? db) => db is { } value ? $"{value:0.0} dB" : "—";
    static Button ButtonFor(string title) => new() { Text = title, AutoSize = true };
    static Label LabelFor(string title) => new() { Text = title, AutoSize = true, Margin = new Padding(6, 8, 6, 4) };
    static NumericUpDown Number(decimal min, decimal max, decimal initial, int places = 0)
        => new() { Minimum = min, Maximum = max, Value = initial, DecimalPlaces = places, Width = places == 6 ? 95 : 78 };

    static FlowLayoutPanel Flow(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        row.Controls.AddRange(controls);
        return row;
    }

    static void AddRow(TableLayoutPanel layout, Control control, int percent = 0)
    {
        layout.RowStyles.Add(percent == 0 ? new RowStyle(SizeType.AutoSize) : new RowStyle(SizeType.Percent, percent));
        layout.Controls.Add(control, 0, layout.RowCount++);
    }
}
