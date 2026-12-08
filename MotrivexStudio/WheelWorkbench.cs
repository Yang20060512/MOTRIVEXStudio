using System.Collections.Concurrent; // 逐行说明｜引入可在多个线程之间安全使用的字典。
using System.Text.Json; // 逐行说明｜引入 JSON 序列化工具，用于读取和保存本地数据。

namespace MotrivexStudio; // 逐行说明｜声明这些类型所在的命名空间，便于项目组织和引用。

public partial class WheelWorkbench : Form // 逐行说明｜主窗体业务代码与设计器布局属于同一个 partial 类。
{ // 逐行说明｜开始类型代码块。
    // 45 ms 是轮询触发间隔。每轮尝试读取一个站点，实际刷新周期取决于站点数和响应时间。
    readonly System.Windows.Forms.Timer timer = new() { Interval = 45 }; // 逐行说明｜每 45 ms 请求一次站点轮询，实际刷新还要等当前通信结束。
    // 轴开始准备时加入受控集合。快停和停稳确认根据这个集合处理各轴。
    readonly ConcurrentDictionary<byte, WheelAxis> owned = new(); // 逐行说明｜按 Node ID 记录本软件已经接管的轴，保护停机时从这里取目标。
    readonly Dictionary<byte, DateTime> retry = []; // 逐行说明｜为通信异常的站点记录下次允许重试的时间。
    readonly Dictionary<byte, string> currentIssues = []; // 逐行说明｜保存每站上次的电流错误，避免日志刷屏。
    readonly Dictionary<byte, DateTime> lastSample = []; // 逐行说明｜记录每个站点最近一次正常反馈的时间。
    readonly ConcurrentDictionary<byte, DateTime> waitingForStop = []; // 逐行说明｜快停发出后，保存尚未确认停稳的站点与等待期限。
    readonly string configPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), // 逐行说明｜组合站点配置文件路径，起点是当前 Windows 用户的本地应用数据目录。
        "MOTRIVEXStudio", "wheel-stations.json"); // 逐行说明｜指定配置文件的子目录与文件名。
    CanBus? bus; // 逐行说明｜保存已打开的 CAN 通道实例，空值表示当前没有连接。
    WheelDrive? drive; // 逐行说明｜保存访问伺服对象的驱动层实例。
    readonly TestRecorder recorder = new(); // 所有测试记录统一写入当前 CSV 会话。
    NoiseMonitorForm? noiseMonitor;
    OperatorManualForm? manual; // 逐行说明｜保留说明书窗体引用，以便再次点击时激活同一窗口。
    bool busy, pollingBusy, waitingForUserAction, closing, closeAllowed; // 逐行说明｜分别跟踪通信占用、轮询占用、排队操作和窗口关闭状态。
    volatile bool stopRequested; // 逐行说明｜跨线程共享停机请求，CAN 读写期间也会检查它。
    volatile bool stopping; // 逐行说明｜标记快停正在执行，避免重复进入停机流程。
    int pollIndex; // 逐行说明｜保存轮询游标，依次访问表格里的所有站点。

    public WheelWorkbench() // 逐行说明｜初始化主窗体运行状态。
    { // 逐行说明｜开始 WheelWorkbench 类型或构造器代码块。
        InitializeComponent(); // 创建 MOTRIVEX 主窗体布局。
        rate.SelectedIndex = 0; // 逐行说明｜选中波特率列表的首项，默认 1000 kbps。
        SetupGrid(); // 逐行说明｜建立站点表格的列和编辑事件。
        // VS 设计器只需要布局。运行时才加载站点配置并绑定操作事件。
        if (System.ComponentModel.LicenseManager.UsageMode == System.ComponentModel.LicenseUsageMode.Designtime) return; // 逐行说明｜VS 设计器只展示界面，运行时才继续加载数据与事件。
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); // 逐行说明｜从 EXE 提取 Windows 图标，并设为窗体图标。
        brand.Image = BrandForm.ReadLogo();
        Disposed += (_, _) => brand.Image?.Dispose();
        focusTrend.CheckedChanged += (_, _) => UpdateTrendFocus(); // 逐行说明｜切换「只看当前站点」时重新选择显示的曲线。
        stations.SelectionChanged += (_, _) => { UpdateTrendFocus(); RefreshDashboard(); };
        foreach (var axis in LoadStations()) AddRow(axis); // 逐行说明｜启动时读取本机配置，每个站点在表格中占一行。
        // 将界面事件接到对应的业务方法。运行和故障按钮通过 Run 串行执行。
        noiseButton.Click += (_, _) => ShowNoiseMonitor();
        manualButton.Click += (_, _) => ShowManual(); // 逐行说明｜点击「使用说明」时打开软件内置帮助。
        connect.Click += async (_, _) => await Run(ToggleConnection); // 逐行说明｜点击连接按钮时通过串行入口执行连接或断开。
        stop.Click += async (_, _) => // 逐行说明｜绑定红色停止按钮的单击事件。
        { // 逐行说明｜开始匿名函数代码块。
            stopRequested = true; // 逐行说明｜立即标记快停请求，让当前通信及时取消。
            if (!busy) await Run(() => Task.CompletedTask); // 逐行说明｜通信空闲时立即进入统一执行入口处理快停。
        }; // 逐行说明｜结束匿名函数代码块。
        permit.CheckedChanged += async (_, _) => // 逐行说明｜监听运行许可勾选框变化。
        { // 逐行说明｜开始匿名函数代码块。
            UpdateButtons(); // 逐行说明｜根据新许可刷新按钮可用状态。
            if (permit.Checked || owned.IsEmpty || stopping) return; // 逐行说明｜许可仍打开、没有受控轴或正在停机时，结束本次事件。
            stopRequested = true; // 逐行说明｜取消许可后请求停止所有受控轴。
            if (!busy) await Run(() => Task.CompletedTask); // 逐行说明｜空闲时立即处理停止请求，忙碌时由当前任务收尾时处理。
        }; // 逐行说明｜结束匿名函数代码块。
        addNode.Click += async (_, _) => await Run(() => EditStation(null)); // 逐行说明｜通过传入空行打开新增站点弹窗。
        editNode.Click += async (_, _) => await Run(() => // 逐行说明｜将站点设置按钮接到串行执行入口。
            stations.CurrentRow is { } row ? EditStation(row) : Task.CompletedTask); // 逐行说明｜当前有选中行就编辑该行，否则结束此次点击。
        removeNode.Click += (_, _) => RemoveStation(); // 逐行说明｜点击移除按钮时删除列表中的当前站点配置。
        var enableMenu = new ContextMenuStrip { BackColor = StudioTheme.Panel, ForeColor = StudioTheme.Text }; // 逐行说明｜创建伺服使能下拉菜单。
        enableMenu.Items.Add("速度模式 · 零速使能", null, async (_, _) => await Run(() => EnableSelected(false))); // 逐行说明｜提供速度模式零速使能入口，参数 false 表示速度模式。
        enableMenu.Items.Add("位置模式 · 使能", null, async (_, _) => await Run(() => EnableSelected(true))); // 逐行说明｜提供位置模式使能入口，参数 true 表示位置模式。
        enableServo.Click += (_, _) => enableMenu.Show(enableServo, new Point(0, enableServo.Height)); // 逐行说明｜点击使能按钮时把模式菜单显示在按钮正下方。
        Disposed += (_, _) => enableMenu.Dispose(); // 逐行说明｜释放窗体时顺便释放使能菜单。
        speed.Click += async (_, _) => await Run(() => Batch(false)); // 逐行说明｜速度模式按钮调用批量下发，读取各站点的目标 RPM。
        position.Click += async (_, _) => await Run(() => Batch(true)); // 逐行说明｜位置模式按钮调用批量下发，读取各站点的位移脉冲。
        fault.Click += async (_, _) => await Run(() => FaultCommand(false)); // 逐行说明｜读取勾选站点的故障码。
        reset.Click += async (_, _) => await Run(() => FaultCommand(true)); // 逐行说明｜进入勾选站点的确认和故障复位流程。
        clearLog.Click += (_, _) => events.Clear(); // 逐行说明｜清除界面当前显示的事件日志。
        timer.Tick += async (_, _) => await Run(Poll, true); // 逐行说明｜定时器到点时提交一次轮询任务。
        Shown += (_, _) => // 逐行说明｜等待主窗体显示后，再启动需要界面句柄的设置。
        { // 逐行说明｜开始匿名函数代码块。
            UpdateGridSize(); // 逐行说明｜根据显示缩放调整表格行高。
            timer.Start(); // 逐行说明｜开始周期读取站点反馈。
        }; // 逐行说明｜结束匿名函数代码块。
        DpiChanged += (_, _) => BeginInvoke(UpdateGridSize); // 逐行说明｜显示缩放变化时，在界面线程重新调整表格。
        Disposed += (_, _) => timer.Dispose(); // 逐行说明｜主窗体销毁时释放轮询定时器。
        // 窗体关闭时先停止轮询，等待当前任务结束，再走断开流程。
        FormClosing += async (_, e) => // 逐行说明｜监听关窗，安排停止、断开和资源清理。
        { // 逐行说明｜开始匿名函数代码块。
            if (closeAllowed || bus == null && !busy && noiseMonitor == null) return;
            e.Cancel = true; // 逐行说明｜先暂缓这次关闭，等待异步清理。
            if (closing) return; // 逐行说明｜关闭流程已开始时，忽略重复的关窗事件。
            closing = true; // 逐行说明｜记录窗口正在关闭，阻止继续发起新业务。
            timer.Stop(); // 逐行说明｜暂停定时轮询。
            if (bus != null) stopRequested = true; // 逐行说明｜存在连接时请求执行停机流程。
            while (busy) await Task.Delay(25); // 逐行说明｜每隔 25 ms 检查当前通信任务是否已经结束。
            await Run(Disconnect); // 先完成原有 CAN 停机与断开流程。
            if (noiseMonitor != null) await noiseMonitor.ShutdownAsync();
            closeAllowed = true; // 逐行说明｜标记清理完毕，下一次关闭可以直接通过。
            BeginInvoke(Close); // 逐行说明｜在界面消息队列中重新触发关闭。
        }; // 逐行说明｜结束匿名函数代码块。
        UpdateButtons(); // 逐行说明｜根据当前连接状态、是否使能等条件刷新按钮。
    } // 逐行说明｜结束 WheelWorkbench 类型或构造器代码块。

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) // 逐行说明｜重写窗体按键处理，以接收 F1 快捷键。
    { // 逐行说明｜开始 ProcessCmdKey 方法代码块。
        if (keyData != Keys.F1) return base.ProcessCmdKey(ref msg, keyData); // 逐行说明｜其他按键交回 WinForms 的默认处理。
        ShowManual(); // 逐行说明｜F1 打开使用说明。
        return true; // 逐行说明｜返回 true 表示本窗口已经处理了按键。
    } // 逐行说明｜结束 ProcessCmdKey 方法代码块。

    void ShowNoiseMonitor()
    {
        if (closing) return;
        noiseMonitor ??= new NoiseMonitorForm(trend, recorder, Log);
        if (!noiseMonitor.Visible) noiseMonitor.Show(this);
        noiseMonitor.WindowState = FormWindowState.Normal;
        noiseMonitor.Activate();
    }

    void ShowManual() // 逐行说明｜打开或激活内置说明窗口。
    { // 逐行说明｜开始 ShowManual 方法代码块。
        if (manual is { IsDisposed: false }) // 逐行说明｜已有尚未关闭的说明窗口时，复用它。
        { // 逐行说明｜开始条件分支代码块。
            manual.WindowState = FormWindowState.Normal; // 逐行说明｜若说明窗口最小化，恢复成普通窗口。
            manual.Activate(); // 逐行说明｜把说明窗口带到前台。
            return; // 逐行说明｜结束，保留原有窗口实例。
        } // 逐行说明｜结束条件分支代码块。

        try // 逐行说明｜开始需要处理异常或释放资源的操作。
        { // 逐行说明｜开始条件分支代码块。
            manual = new OperatorManualForm(); // 逐行说明｜创建内置说明书阅读窗口。
            // 使用非模态窗口，阅读时主界面仍然可以操作停机。
            manual.Show(this); // 逐行说明｜以非模态方式显示说明，主界面仍可操作。
        } // 逐行说明｜结束条件分支代码块。
        catch (Exception ex) when (ex is IOException or JsonException) // 逐行说明｜只针对读取或解析说明书失败给出日志。
        { // 逐行说明｜开始条件分支代码块。
            Log($"说明书打开失败：{ex.Message}"); // 逐行说明｜记录说明书资源失败的具体原因。
        } // 逐行说明｜结束条件分支代码块。
    } // 逐行说明｜结束 ShowManual 方法代码块。

    void UpdateTrendFocus() // 逐行说明｜根据当前选中行设置电流曲线筛选。
    { // 逐行说明｜开始 UpdateTrendFocus 方法代码块。
        trend.ShowNode(focusTrend.Checked && stations.CurrentRow?.Tag is WheelAxis axis ? axis.Node : null); // 逐行说明｜勾选单站查看时显示当前站点，否则显示全部曲线。
    } // 逐行说明｜结束 UpdateTrendFocus 方法代码块。

    void SetupGrid() // 逐行说明｜配置站点表格的样式、列和交互。
    { // 逐行说明｜开始 SetupGrid 方法代码块。
        stations.EnableHeadersVisualStyles = false; // 逐行说明｜更新 stations.EnableHeadersVisualStyles，供当前SetupGrid 方法流程使用。
        stations.ColumnHeadersDefaultCellStyle.BackColor = StudioTheme.Panel; // 逐行说明｜更新 stations.ColumnHeadersDefaultCellStyle.BackColor，供当前SetupGrid 方法流程使用。
        stations.ColumnHeadersDefaultCellStyle.SelectionBackColor = StudioTheme.Panel; // 逐行说明｜更新 stations.ColumnHeadersDefaultCellStyle.SelectionBackColor，供当前SetupGrid 方法流程使用。
        stations.DefaultCellStyle.SelectionBackColor = StudioTheme.Focus; // 逐行说明｜更新 stations.DefaultCellStyle.SelectionBackColor，供当前SetupGrid 方法流程使用。
        stations.DefaultCellStyle.SelectionForeColor = StudioTheme.Text; // 逐行说明｜更新 stations.DefaultCellStyle.SelectionForeColor，供当前SetupGrid 方法流程使用。
        stations.Columns.Add(new DataGridViewCheckBoxColumn { Name = "selected", HeaderText = "勾选", FillWeight = 52 }); // 逐行说明｜添加批量操作使用的勾选框列。
        AddColumn("node", "站点", 52); // 逐行说明｜添加「站点」列。末尾的 true 表示允许手动填写，省略时为只读。
        AddColumn("name", "轴名称", 96); // 逐行说明｜添加「轴名称」列。末尾的 true 表示允许手动填写，省略时为只读。
        AddColumn("rpm", "目标 RPM", 82, true); // 逐行说明｜添加「目标 RPM」列。末尾的 true 表示允许手动填写，省略时为只读。
        AddColumn("pulses", "位移脉冲", 89, true); // 逐行说明｜添加「位移脉冲」列。末尾的 true 表示允许手动填写，省略时为只读。
        AddColumn("turns", "电机圈数", 77); // 逐行说明｜添加「电机圈数」列。末尾的 true 表示允许手动填写，省略时为只读。
        AddColumn("actualRpm", "实际 RPM", 81); // 逐行说明｜添加「实际 RPM」列。末尾的 true 表示允许手动填写，省略时为只读。
        AddColumn("actualPos", "实际位置 (脉冲)", 106); // 逐行说明｜添加「实际位置 (脉冲)」列。末尾的 true 表示允许手动填写，省略时为只读。
        AddColumn("current", "实际电流 (A)", 87); // 逐行说明｜添加「实际电流 (A)」列。末尾的 true 表示允许手动填写，省略时为只读。
        AddColumn("state", "状态", 124); // 逐行说明｜添加「状态」列。末尾的 true 表示允许手动填写，省略时为只读。
        UpdateGridSize(); // 逐行说明｜按当前 DPI 应用表头和行高设置。
        stations.CurrentCellDirtyStateChanged += (_, _) => // 逐行说明｜用户刚修改单元格时收到此事件。
        { // 逐行说明｜开始匿名函数代码块。
            if (stations.CurrentCell is DataGridViewCheckBoxCell) stations.CommitEdit(DataGridViewDataErrorContexts.Commit); // 逐行说明｜提交勾选框的新值，使本次批量操作能读到最新勾选结果。
        }; // 逐行说明｜结束匿名函数代码块。
        stations.CellValueChanged += (_, e) => // 逐行说明｜监听单元格内容提交后的变化。
        { // 逐行说明｜开始匿名函数代码块。
            if (e.RowIndex >= 0 && e.ColumnIndex == stations.Columns["pulses"]!.Index) // 逐行说明｜仅当变化来自有效行的「位移脉冲」列才重新计算圈数。
                UpdateTurns(stations.Rows[e.RowIndex]); // 逐行说明｜刷新该行的圈数预览。
        }; // 逐行说明｜结束匿名函数代码块。
    } // 逐行说明｜结束 SetupGrid 方法代码块。

    void UpdateGridSize() // 逐行说明｜按当前 DPI 设置表格的表头和行高。
    { // 逐行说明｜开始 UpdateGridSize 方法代码块。
        stations.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing; // 逐行说明｜更新 stations.ColumnHeadersHeightSizeMode，供当前UpdateGridSize 方法流程使用。
        stations.ColumnHeadersHeight = LogicalToDeviceUnits(30); // 逐行说明｜更新 stations.ColumnHeadersHeight，供当前UpdateGridSize 方法流程使用。
        stations.RowTemplate.Height = LogicalToDeviceUnits(28); // 逐行说明｜更新 stations.RowTemplate.Height，供当前UpdateGridSize 方法流程使用。
        foreach (DataGridViewRow row in stations.Rows) row.Height = stations.RowTemplate.Height; // 逐行说明｜把相同的缩放后行高应用到已有的各个站点行。
    } // 逐行说明｜结束 UpdateGridSize 方法代码块。

    void AddColumn(string key, string title, int width, bool editable = false) // 逐行说明｜集中添加文本列，editable 控制用户能否修改。
        => stations.Columns.Add(new DataGridViewTextBoxColumn // 逐行说明｜创建站点表格的文本列。
        { // 逐行说明｜开始 AddColumn 方法代码块。
            Name = key, // 逐行说明｜指定代码查找这一列时用的内部名称。
            HeaderText = title, // 逐行说明｜设置用户在表头看到的中文名称。
            FillWeight = width, // 逐行说明｜指定表格按比例分配列宽时的权重。
            ReadOnly = !editable, // 逐行说明｜根据参数设置单元格的编辑权限。
            SortMode = DataGridViewColumnSortMode.NotSortable // 逐行说明｜保持站点行的显示顺序。
        }); // 逐行说明｜结束 AddColumn 方法代码块。

    // 每个表格行的 Tag 保存该站点配置，目标值则从可编辑的单元格读取。
    static WheelAxis Axis(DataGridViewRow row) => (WheelAxis)row.Tag!; // 逐行说明｜从表格行的 Tag 读出完整站点配置对象。
    void AddRow(WheelAxis axis) // 逐行说明｜用一份站点配置在表格里添加一行。
    { // 逐行说明｜开始 AddRow 方法代码块。
        var row = stations.Rows[stations.Rows.Add(false, axis.Node, axis.Name, "0", "0", "—", "—", "—", "—", "未连接")]; // 逐行说明｜填入站点 ID 和轴名，其余列先放目标零或未连接占位。
        row.Tag = axis; // 逐行说明｜把完整站点配置挂在行上，业务处理时直接取用。
        row.Cells["name"].Style.ForeColor = CurrentTrend.StationColor(axis.Node); // 逐行说明｜更新 row.Cells["name"].Style.ForeColor，供当前AddRow 方法流程使用。
        row.Cells["name"].Style.SelectionForeColor = CurrentTrend.StationColor(axis.Node); // 逐行说明｜更新 row.Cells["name"].Style.SelectionForeColor，供当前AddRow 方法流程使用。
        UpdateTurns(row); // 逐行说明｜调用 UpdateTurns，继续完成本段的AddRow 方法。
        UpdateTrendFocus(); // 逐行说明｜添加新行后刷新曲线的选中站点。
    } // 逐行说明｜结束 AddRow 方法代码块。

    void UpdateTurns(DataGridViewRow row) // 逐行说明｜按位移与编码器比例计算电机圈数预览。
    { // 逐行说明｜开始 UpdateTurns 方法代码块。
        if (row.Tag is not WheelAxis axis) return; // 逐行说明｜行还没有绑定站点配置时，暂不计算。
        row.Cells["turns"].Value = axis.PulsesPerTurn > 0 && int.TryParse(Convert.ToString(row.Cells["pulses"].Value), out int pulses) // 逐行说明｜只有每圈脉冲已设置且位移能转成整数，才计算。
            ? ((decimal)pulses / axis.PulsesPerTurn).ToString("0.######") : "—"; // 逐行说明｜位移除以每圈脉冲数，最多显示六位小数，缺少有效输入则显示占位。
    } // 逐行说明｜结束 UpdateTurns 方法代码块。

    // 从当前 Windows 用户目录加载站点配置。配置不可用时提供一个默认站点。
    WheelAxis[] LoadStations() // 逐行说明｜从用户配置目录读取已保存的站点。
    { // 逐行说明｜开始 LoadStations 方法代码块。
        using var defaults = typeof(WheelWorkbench).Assembly.GetManifestResourceStream("DefaultStations.json")
            ?? throw new IOException("找不到 MOTRIVEX 默认站点配置。");
        WheelAxis[] fallback = JsonSerializer.Deserialize<WheelAxis[]>(defaults)
            ?? throw new IOException("MOTRIVEX 默认站点配置无效。");
        if (!File.Exists(configPath)) return fallback; // 逐行说明｜第一次启动没有配置文件时，使用默认行。
        try // 逐行说明｜开始需要处理异常或释放资源的操作。
        { // 逐行说明｜开始条件分支代码块。
            var loaded = JsonSerializer.Deserialize<WheelAxis[]>(File.ReadAllText(configPath)); // 逐行说明｜读文件并把 JSON 解析成站点数组。
            return loaded is { Length: > 0 } && loaded.All(axis => axis.Node is >= 1 and <= 127) // 逐行说明｜检查配置非空，并保证每个站点 ID 都在 1～127。
                 && loaded.Select(axis => axis.Node).Distinct().Count() == loaded.Length ? loaded : fallback; // 逐行说明｜再检查 ID 无重复，合法才加载该数组。
        } // 逐行说明｜结束条件分支代码块。
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) // 逐行说明｜捕获该分支指定的异常，并按下面的代码处理。
        { // 逐行说明｜开始条件分支代码块。
            Log($"读取站点配置失败：{ex.Message}"); // 逐行说明｜调用 Log，继续完成本段的条件分支。
            return fallback; // 逐行说明｜返回这一行计算的结果，结束当前方法。
        } // 逐行说明｜结束条件分支代码块。
    } // 逐行说明｜结束 LoadStations 方法代码块。
    // 先写临时文件，再替换正式配置，避免写入中断时留下半个 JSON。
    void SaveStations() // 逐行说明｜将当前站点配置写回本机。
    { // 逐行说明｜开始 SaveStations 方法代码块。
        var folder = Path.GetDirectoryName(configPath)!; // 逐行说明｜从配置文件的完整路径取出父目录。
        Directory.CreateDirectory(folder); // 逐行说明｜保证该目录已经存在。
        string temp = configPath + ".tmp"; // 逐行说明｜生成临时文件名，用于先完成写入再替换。
        File.WriteAllText(temp, JsonSerializer.Serialize(stations.Rows.Cast<DataGridViewRow>().Select(Axis))); // 逐行说明｜取出每一行的站点对象，转成 JSON 并写入临时文件。
        File.Move(temp, configPath, true); // 逐行说明｜用已写好的文件替换原配置。
    } // 逐行说明｜结束 SaveStations 方法代码块。

    // 未传入行时新增站点，传入行时编辑该站点。保存前检查 Node ID 是否重复。
    Task EditStation(DataGridViewRow? row) // 逐行说明｜统一处理新增和编辑站点。
    { // 逐行说明｜开始 EditStation 方法代码块。
        if (closing || !owned.IsEmpty) throw new InvalidOperationException("请先停止受控轴，再修改站点配置。"); // 逐行说明｜存在受控轴或正在关闭时，阻止修改站点配置。
        var before = row == null ? null : Axis(row); // 逐行说明｜有选中行时取出原配置，新增时原配置为空。
        var used = stations.Rows.Cast<DataGridViewRow>().Select(Axis).Select(x => x.Node).ToHashSet(); // 逐行说明｜收集当前列表里已经用过的 Node ID。
        if (before == null && used.Count >= 127) throw new InvalidOperationException("站点 ID 已用完。"); // 逐行说明｜根据这一行的条件决定是否执行后面的代码。
        byte next = before?.Node ?? (byte)Enumerable.Range(1, 127).First(i => !used.Contains((byte)i)); // 逐行说明｜编辑沿用原 ID，新增时选第一个空闲 ID。
        using var dialog = new WheelStationDialog(before ?? new(next, $"舵轮轴 {next}", 0, 0, 0, 0)); // 逐行说明｜打开设置窗体，给新增站点填充默认名称和参数。
        if (dialog.ShowDialog(this) != DialogResult.OK) return Task.CompletedTask; // 逐行说明｜只有点保存并返回 OK 才继续提交更改。
        var result = dialog.Result; // 逐行说明｜取出弹窗打包好的站点配置。
        if (result.Node != before?.Node && used.Contains(result.Node)) throw new InvalidOperationException("该站点 ID 已存在。"); // 逐行说明｜若改成了不同 ID，检查是否与别的站点重复。
        if (row == null) AddRow(result); // 逐行说明｜新增时创建表格行。
        else // 逐行说明｜前面的条件未满足时，执行备用分支。
        { // 逐行说明｜开始条件分支代码块。
            if (result.Node != before!.Node) // 逐行说明｜ID 变化时清理旧站点的显示与缓存。
            { // 逐行说明｜开始条件分支代码块。
                ClearNode(before.Node); // 逐行说明｜删除旧 ID 的波形、时间与错误记录。
                row.Cells["selected"].Value = false; // 逐行说明｜取消这一行的勾选，避免更换 ID 后误发目标。
                row.Cells["rpm"].Value = row.Cells["pulses"].Value = "0"; // 逐行说明｜清除原站点的速度和位移输入。
            } // 逐行说明｜结束条件分支代码块。
            row.Tag = result; // 逐行说明｜更新这行绑定的站点配置对象。
            row.Cells["node"].Value = result.Node; // 逐行说明｜刷新站点编号列。
            row.Cells["name"].Value = result.Name; // 逐行说明｜刷新轴名称列。
            row.Cells["name"].Style.ForeColor = row.Cells["name"].Style.SelectionForeColor = CurrentTrend.StationColor(result.Node); // 逐行说明｜让站点名称在普通和选中时都与波形采用相同配色。
            UpdateTurns(row); // 逐行说明｜调用 UpdateTurns，继续完成本段的条件分支。
            UpdateTrendFocus(); // 逐行说明｜保存站点后，更新波形筛选所指向的 Node ID。
            ClearSample(row, bus == null ? "未连接" : "等待反馈"); // 逐行说明｜清除这行旧反馈，按连接状态显示等待反馈或未连接。
        } // 逐行说明｜结束条件分支代码块。
        SaveStations(); // 逐行说明｜把更新后的站点列表保存到本机。
        return Task.CompletedTask; // 逐行说明｜返回这一行计算的结果，结束当前方法。
    } // 逐行说明｜结束 EditStation 方法代码块。

    void RemoveStation() // 逐行说明｜把选中的站点从本机列表中移除。
    { // 逐行说明｜开始 RemoveStation 方法代码块。
        if (busy || !owned.IsEmpty || stations.CurrentRow is not { } row) return; // 逐行说明｜通信忙、存在受控轴或当前无选中行时退出。
        var axis = Axis(row); // 逐行说明｜读取当前行所绑定的轴配置，用于删除相关缓存。
        if (stations.Rows.Count == 1) { Log("至少保留一个站点。"); return; } // 逐行说明｜保留至少一行，便于软件继续配置和监控。
        stations.Rows.Remove(row); // 逐行说明｜移除界面上的这行站点。
        ClearNode(axis.Node); // 逐行说明｜调用 ClearNode，继续完成本段的RemoveStation 方法。
        try { SaveStations(); } // 逐行说明｜保存删除后的站点列表。
        catch (Exception ex) { Log(ex.Message); } // 逐行说明｜捕获该分支指定的异常，并按下面的代码处理。
    } // 逐行说明｜结束 RemoveStation 方法代码块。
    void ClearNode(byte node) // 逐行说明｜清除某个 Node ID 的监测缓存。
    { // 逐行说明｜开始 ClearNode 方法代码块。
        trend.Forget(node); // 逐行说明｜删除这个站点的电流曲线数据。
        retry.Remove(node); // 逐行说明｜删除该站点的下次重试时间。
        currentIssues.Remove(node); // 逐行说明｜删除该站点记录的电流读取错误。
        lastSample.Remove(node); // 逐行说明｜删除该站点最后一次正常采样的时间。
    } // 逐行说明｜结束 ClearNode 方法代码块。

    void Log(string text) // 逐行说明｜向事件区写入一条带时间的消息。
    { // 逐行说明｜开始 Log 方法代码块。
        if (events.TextLength > 50000) events.Clear(); // 逐行说明｜日志文本超过 50,000 个字符时清空，以控制界面占用。
        events.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}"); // 逐行说明｜附加当前时分秒、日志内容和换行。
        events.ScrollToCaret(); // 逐行说明｜滚动到最后一条消息。
    } // 逐行说明｜结束 Log 方法代码块。

    // 轮询、运行和诊断共用这条执行入口。同一时间只执行一个操作，最后处理待发的快停。
    async Task Run(Func<Task> action, bool polling = false) // 逐行说明｜统一运行通信和按钮任务，保证它们顺序执行。
    { // 逐行说明｜开始 Run 方法代码块。
        if (waitingForUserAction) // 逐行说明｜已有一个点击正在等轮询结束时，暂时挡住后续动作。
        { // 逐行说明｜开始条件分支代码块。
            if (!polling) Log("已有操作在等待本轮轮询结束。"); // 逐行说明｜给用户操作显示等待提示，轮询触发时保持安静。
            return; // 逐行说明｜结束当前方法，将执行权返回给调用者。
        } // 逐行说明｜结束条件分支代码块。
        if (busy) // 逐行说明｜已经有通信任务时决定是等待还是立即结束。
        { // 逐行说明｜开始条件分支代码块。
            if (polling) return; // 逐行说明｜本次同样是轮询时跳过，等待下一次定时器触发。
            if (!pollingBusy) { Log("通信操作正在进行，请稍候。"); return; } // 逐行说明｜当前正在进行用户操作时，提示忙碌并结束本次点击。

            // 等待本次轮询结束，并暂缓下一轮。单击运行或使能时可以取得执行机会。
            waitingForUserAction = true; // 逐行说明｜标记用户操作排队，暂停后续轮询竞争。
            try { while (busy && !closing) await Task.Delay(15); } // 逐行说明｜每隔 15 ms 等待本轮轮询完成，关窗时退出等待。
            finally { waitingForUserAction = false; } // 逐行说明｜无论等待如何结束，都清除排队标记。
            if (closing) return; // 逐行说明｜关窗处理中退出排队的用户操作。
        } // 逐行说明｜结束条件分支代码块。
        busy = true; // 逐行说明｜占用统一执行入口，避免其他任务同时发 CAN 报文。
        pollingBusy = polling; // 逐行说明｜记录这次占用是否属于轮询。
        try { await action(); } // 逐行说明｜等待本次异步任务完成。
        catch (OperationCanceledException) when (stopRequested) { } // 逐行说明｜快停请求主动取消通信时，按停机流程处理。
        catch (Exception ex) { Log(ex.Message); } // 逐行说明｜将其他任务异常写入事件日志。
        finally // 逐行说明｜无论本段是否成功，都执行这里的收尾逻辑。
        { // 逐行说明｜开始条件分支代码块。
            try { if (stopRequested) await ApplyStop(); } // 逐行说明｜存在尚未处理的停止请求时，执行快停。
            finally { busy = pollingBusy = false; UpdateButtons(); } // 逐行说明｜停止处理结束后释放执行标记并更新按钮。
        } // 逐行说明｜结束条件分支代码块。
    } // 逐行说明｜结束 Run 方法代码块。
    void UpdateButtons() // 逐行说明｜统一更新错误、运行及站点编辑按钮的可用状态。
    { // 逐行说明｜开始 UpdateButtons 方法代码块。
        bool connected = bus != null && !closing; // 逐行说明｜把适配器已打开且窗体未关闭作为界面连接条件。
        stop.Enabled = bus != null; // 逐行说明｜通道存在时保留停止按钮。
        permit.Enabled = connected && waitingForStop.Count == 0; // 逐行说明｜通道可用且没有待确认停稳的轴，才允许勾选运行许可。
        enableServo.Enabled = speed.Enabled = position.Enabled = connected && permit.Checked && waitingForStop.IsEmpty && !stopping; // 逐行说明｜连接、运行许可和停机确认全部满足时，开放使能和两种运行按钮。
        StudioTheme.PaintButton(speed, speed.Enabled ? StudioTheme.Accent : StudioTheme.Panel);
        StudioTheme.PaintButton(position, position.Enabled ? StudioTheme.Accent : StudioTheme.Panel);
        StudioTheme.PaintButton(stop, stop.Enabled ? StudioTheme.Stop : StudioTheme.Panel);
        fault.Enabled = connected; // 逐行说明｜连接后可查询故障。
        reset.Enabled = connected && owned.IsEmpty; // 逐行说明｜只有连接且已清空受控轴时，才开放故障复位。
        addNode.Enabled = editNode.Enabled = removeNode.Enabled = !closing && owned.IsEmpty; // 逐行说明｜没有受控轴且窗体未关闭时，允许变更站点列表。
        RefreshDashboard();
    } // 逐行说明｜结束 UpdateButtons 方法代码块。

    async Task ToggleConnection() // 逐行说明｜连接按钮在打开与断开两种动作之间切换。
    { // 逐行说明｜开始 ToggleConnection 方法代码块。
        if (bus != null) { await Disconnect(); return; } // 逐行说明｜已经打开通道时，本次点击进入断开流程。
        int kbps = int.Parse((string)rate.SelectedItem!); // 逐行说明｜把波特率下拉列表的文字转为 kbps 整数。
        // 此处成功表示适配器已经打开。站点在线仍由后续 SDO 反馈确认。
        var candidate = new CanBus((uint)device.Value, (uint)channel.Value, 1) { TimeoutMs = 115 }; // 逐行说明｜用界面设备索引与通道创建 CAN 对象，单次 SDO 等待上限设为 115 ms。
        candidate.Cancel = () => stopRequested; // 逐行说明｜给 CAN 读写登记取消条件，使它能检测快停请求。
        // 收到受控站点的紧急报文或重启通知时，登记全组快停请求。
        candidate.NodeFault = (node, text) => // 逐行说明｜绑定驱动器紧急报文或重启通知的处理。
        { // 逐行说明｜开始匿名函数代码块。
            if (!stopping && owned.ContainsKey(node) && !waitingForStop.ContainsKey(node)) stopRequested = true; // 逐行说明｜受控站点有此事件时，提交快停请求，已在停机的站点交给原流程。
            BeginInvoke(() => Log($"站点 {node}：{text}")); // 逐行说明｜将来自后台线程的报文说明交给界面线程显示。
        }; // 逐行说明｜结束匿名函数代码块。
        await Task.Run(() => candidate.Open(kbps)); // 逐行说明｜在线程池打开适配器，等待完成期间界面可处理消息。
        bus = candidate; // 逐行说明｜保存已打开的适配器。
        drive = new(candidate); // 逐行说明｜创建依赖该 CAN 通道的伺服控制层。
        connect.Text = "断开适配器"; // 逐行说明｜把按钮切换成断开适配器。
        connectionState.Text = "适配器已打开 · 等待站点反馈"; // 逐行说明｜提示通道已打开，等待驱动器回复。
        foreach (var r in stations.Rows.Cast<DataGridViewRow>()) ClearSample(r, "等待反馈"); // 逐行说明｜将所有站点的反馈显示初始化为等待。
        rate.Enabled = device.Enabled = channel.Enabled = false; // 逐行说明｜连接着时锁定设备、通道、波特率输入。
        permit.Checked = false; // 逐行说明｜新连接时默认撤销运行许可。
        Log($"CAN {channel.Value} 已打开，{kbps} kbps。"); // 逐行说明｜记录刚刚打开的通道和波特率。
    } // 逐行说明｜结束 ToggleConnection 方法代码块。

    async Task Disconnect() // 逐行说明｜按停机状态释放适配器，并清理界面与监测数据。
    { // 逐行说明｜开始 Disconnect 方法代码块。
        if (bus == null) return; // 逐行说明｜根据这一行的条件决定是否执行后面的代码。
        if (!owned.IsEmpty) await ApplyStop(); // 逐行说明｜若仍有受控站点，先发送快停。
        if (!owned.IsEmpty) // 逐行说明｜根据这一行的条件决定是否执行后面的代码。
        { // 逐行说明｜开始条件分支代码块。
            Log("仍有站点未确认收到停止指令，请使用现场硬件急停。"); // 逐行说明｜有轴仍未确认停止时给出硬件急停提示。
            if (!closing) return; // 逐行说明｜普通断开先返回，继续等反馈，关窗流程会继续释放适配器。
        } // 逐行说明｜结束条件分支代码块。
        var currentBus = bus; // 逐行说明｜暂存当前通道对象，供后台安全调用关闭。
        try { await Task.Run(currentBus.Dispose); } // 逐行说明｜在线程池调用释放方法来关闭 CAN 设备。
        finally // 逐行说明｜无论本段是否成功，都执行这里的收尾逻辑。
        { // 逐行说明｜开始条件分支代码块。
            bus = null; // 逐行说明｜清除当前连接标记。
            drive = null; // 逐行说明｜丢弃套在该 CAN 通道上的伺服控制实例。
            owned.Clear(); // 逐行说明｜清空本次连接控制过的轴。
            retry.Clear(); // 逐行说明｜清空异常站点的重试记录。
            lastSample.Clear(); // 逐行说明｜移除本次连接的反馈时间。
            waitingForStop.Clear(); // 逐行说明｜移除本次连接的待停稳确认记录。
            currentIssues.Clear(); // 逐行说明｜清除电流读取错误。
            trend.Clear(); // 逐行说明｜清空曲线。
            foreach (var row in stations.Rows.Cast<DataGridViewRow>()) ClearSample(row, "未连接"); // 逐行说明｜把每行恢复成未连接状态。
            permit.Checked = false; // 逐行说明｜断开后关掉运行许可。
            connect.Text = "连接适配器"; // 逐行说明｜恢复连接按钮文字。
            connectionState.Text = "未连接 · 发送运行命令前需确认"; // 逐行说明｜提示用户当前处于断开状态。
            rate.Enabled = device.Enabled = channel.Enabled = true; // 逐行说明｜重新允许调整设备、通道与波特率。
        } // 逐行说明｜结束条件分支代码块。
    } // 逐行说明｜结束 Disconnect 方法代码块。

    async Task Poll() // 逐行说明｜轮流读取驱动器数据，并检查已在运行或等待停止的轴。
    { // 逐行说明｜开始 Poll 方法代码块。
        if (drive == null || closing || stations.Rows.Count == 0) return; // 逐行说明｜无控制对象、正关窗或列表为空时不启动轮询。
        trend.Invalidate(); // 逐行说明｜请求重绘电流趋势，推进横轴时间。
        DateTime now = DateTime.UtcNow; // 逐行说明｜取当前 UTC 时间，用于判断反馈或等待是否超时。
        // 受控站点的反馈超过 3 秒未更新，或停机后 3 秒内未确认停稳时，进入对应的保护或提示分支。
        var late = owned.Keys.FirstOrDefault(n => !waitingForStop.ContainsKey(n) && // 逐行说明｜从受控轴里找出一个反馈过期且未进入停机等待的站点。
            lastSample.TryGetValue(n, out var time) && now - time > TimeSpan.FromSeconds(3)); // 逐行说明｜将正常反馈超过 3 秒未更新作为过期条件。
        foreach (var node in waitingForStop.Keys.ToArray()) // 逐行说明｜对正在等待停稳的站点逐个核对期限。
        { // 逐行说明｜开始循环代码块。
            if (now <= waitingForStop[node]) continue; // 逐行说明｜还在确认时限内就处理下一站。
            Log($"站点 {node} 尚未确认停稳，请使用现场硬件急停。"); // 逐行说明｜超过期限仍未知是否停稳时记录现场急停提示。
            waitingForStop[node] = DateTime.MaxValue; // 逐行说明｜把提示标记为已发，后续仍继续读取该轴状态。
        } // 逐行说明｜结束循环代码块。
        if (late != 0) // 逐行说明｜若发现有受控节点长时间缺少反馈，进入保护分支。
        { // 逐行说明｜开始条件分支代码块。
            Log($"站点 {late} 的反馈过期，已请求停止全部受控轴。"); // 逐行说明｜调用 Log，继续完成本段的条件分支。
            stopRequested = true; // 逐行说明｜请求停止受控轴，交由统一入口收尾。
            return; // 逐行说明｜结束当前方法，将执行权返回给调用者。
        } // 逐行说明｜结束条件分支代码块。
        var rows = stations.Rows.Cast<DataGridViewRow>().ToArray(); // 逐行说明｜获取当前站点行的快照，供本轮轮询。
        for (int i = 0; i < rows.Length; i++) // 逐行说明｜在列表范围内寻找本次能请求的站点。
        { // 逐行说明｜开始循环代码块。
            // 按列表顺序轮询。刚刚通信异常的站点在重试时间到达前暂时跳过。
            var row = rows[pollIndex++ % rows.Length]; // 逐行说明｜游标逐次递增，取余数使它从表尾回到表头。
            var axis = Axis(row); // 逐行说明｜读取当前这行绑定的站点及换算配置。
            if (retry.TryGetValue(axis.Node, out var after) && now < after) continue; // 逐行说明｜上次通信失败后，未到下一次重试时间就跳过该站。
            // A single worker serializes every CAN request, including the chart samples.
            try // 逐行说明｜开始需要处理异常或释放资源的操作。
            { // 逐行说明｜开始条件分支代码块。
                var (sample, issue, stamp) = await Task.Run(() => // 逐行说明｜在线程池读取状态、位置、速度和电流，避免占住界面线程。
                { // 逐行说明｜开始匿名函数代码块。
                    var result = drive.Sample(axis.Node, out var error); // 逐行说明｜向驱动层取一组反馈和可选的电流读取错误。
                    return (result, error, TestClock.Now()); // 逐行说明｜把反馈与错误一起传回界面线程。
                }); // 逐行说明｜结束匿名函数代码块。
                lastSample[axis.Node] = DateTime.UtcNow; // 逐行说明｜记录这次成功收到反馈的时间。
                retry.Remove(axis.Node); // 逐行说明｜通信恢复时清除重试等待标记。
                decimal? rpm = axis.ToRpm(sample.Speed); // 逐行说明｜使用该站点的编码器比例把实际脉冲速度换算成 RPM。
                row.Cells["actualRpm"].Value = rpm?.ToString("0.##") ?? "待配置"; // 逐行说明｜实际速度最多显示两位小数，比例缺失时提示待配置。
                row.Cells["actualPos"].Value = sample.Position; // 逐行说明｜显示驱动器读取的当前绝对位置。
                row.Cells["current"].Value = sample.Current?.ToString("0.0") ?? "未反馈"; // 逐行说明｜电流显示到一位小数，缺少电流数据时提示未反馈。
                row.Cells["state"].Value = Describe(sample.Word); // 逐行说明｜把状态字译成表格状态文字。
                recorder.Record(new("电流", stamp, axis.Node, null, sample.Current, "A", sample.Current.HasValue,
                    issue ?? "有效", false));
                trend.Record(axis.Node, sample.Current, stamp.Seconds); // 逐行说明｜把这次电流采样加入波形。
                if (issue != null && currentIssues.GetValueOrDefault(axis.Node) != issue) // 逐行说明｜只有错误与上次不同，才再次写入日志。
                { // 逐行说明｜开始条件分支代码块。
                    currentIssues[axis.Node] = issue; // 逐行说明｜记住这次的电流读取错误。
                    Log($"站点 {axis.Node} 相电流读取失败：{issue}"); // 逐行说明｜调用 Log，继续完成本段的条件分支。
                } // 逐行说明｜结束条件分支代码块。
                else if (issue == null) currentIssues.Remove(axis.Node); // 逐行说明｜电流恢复读取时，清除错误状态缓存。
                connectionState.Text = "CAN 已连接 · 正在轮询站点"; // 逐行说明｜更新 connectionState.Text，供当前条件分支流程使用。
                // 停稳需要两个反馈条件同时成立：实际速度为零，且状态已退出运行使能。
                if (waitingForStop.ContainsKey(axis.Node)) // 逐行说明｜该站点在快停后的反馈确认队列中。
                { // 逐行说明｜开始条件分支代码块。
                    if ((sample.Word & 0x6F) != 0x27 && sample.Speed == 0) // 逐行说明｜实际速度为零且退出正常运行使能，才确认停稳。
                    { // 逐行说明｜开始条件分支代码块。
                        owned.TryRemove(axis.Node, out _); // 逐行说明｜从受控轴集合移除已经停稳的节点。
                        waitingForStop.TryRemove(axis.Node, out _); // 逐行说明｜结束该节点的停稳等待。
                        Log($"站点 {axis.Node} 已反馈停止。"); // 逐行说明｜调用 Log，继续完成本段的条件分支。
                    } // 逐行说明｜结束条件分支代码块。
                    else row.Cells["state"].Value = "等待确认停稳"; // 逐行说明｜反馈尚未满足时继续显示等待。
                } // 逐行说明｜结束条件分支代码块。
                // 运行时用状态字、实际坐标和实际 RPM 检查受控轴。实际速度保护阈值为设置上限的 110%。
                else if (owned.TryGetValue(axis.Node, out var limits) && ((sample.Word & 0x2808) != 0 || // 逐行说明｜只对本软件受控的轴检查故障、限位及位置偏差。
                    Math.Abs((long)sample.Position) > limits.TravelLimit || Math.Abs(rpm.GetValueOrDefault()) > limits.MaxRpm * 1.10m || // 逐行说明｜绝对坐标越界或实际速度超过配置上限的 110% 都触发保护。
                    (sample.Word & 0x6F) != 0x27)) // 逐行说明｜受控轴退出运行使能也进入保护分支。
                { // 逐行说明｜开始条件分支代码块。
                    Log($"站点 {axis.Node} 触发故障、限位或反馈保护。"); // 逐行说明｜调用 Log，继续完成本段的条件分支。
                    stopRequested = true; // 逐行说明｜登记全组停机请求，由统一入口发送快停。
                } // 逐行说明｜结束条件分支代码块。
            } // 逐行说明｜结束条件分支代码块。
            catch (Exception ex) when (ex is not OperationCanceledException) // 逐行说明｜普通读取失败进入重试处理，主动取消交给上层。
            { // 逐行说明｜开始条件分支代码块。
                retry[axis.Node] = now.AddSeconds(1); // 逐行说明｜延后 1 秒，避免不断重试占满总线。
                var stamp = TestClock.Now();
                recorder.Record(new("电流", stamp, axis.Node, null, null, "A", false, ex.Message, false));
                trend.Record(axis.Node, null, stamp.Seconds); // 逐行说明｜电流曲线记一个空点，显示采样缺口。
                ClearSample(row, "通信异常"); // 逐行说明｜清除过期数值并在该行显示通信异常。
                if (owned.ContainsKey(axis.Node) && !waitingForStop.ContainsKey(axis.Node)) { stopRequested = true; Log($"站点 {axis.Node}：{ex.Message}"); } // 逐行说明｜运行中的站点失联时请求保护停机并记录原因。
            } // 逐行说明｜结束条件分支代码块。
            break; // 逐行说明｜本轮只读取一个站点，后续交给下个定时器周期。
        } // 逐行说明｜结束循环代码块。
    } // 逐行说明｜结束 Poll 方法代码块。

    static void ClearSample(DataGridViewRow row, string state) // 逐行说明｜将某行的位置、速度和电流重置为占位符并写入简短状态。
    { // 逐行说明｜开始 ClearSample 方法代码块。
        row.Cells["actualRpm"].Value = row.Cells["actualPos"].Value = row.Cells["current"].Value = "—"; // 逐行说明｜更新 row.Cells["actualRpm"].Value，供当前ClearSample 方法流程使用。
        row.Cells["state"].Value = state; // 逐行说明｜更新 row.Cells["state"].Value，供当前ClearSample 方法流程使用。
    } // 逐行说明｜结束 ClearSample 方法代码块。
    static string Describe(int word) => (word & 8) != 0 ? $"故障 0x{word:X4}" : // 逐行说明｜先检查状态字的故障位，有故障时显示原始状态字。
        (word & 0x2800) != 0 ? $"限位/偏差 0x{word:X4}" : // 逐行说明｜接着检查限位或跟随偏差标志。
        (word & 0x6F) == 0x27 ? ((word & 0x400) != 0 ? "已使能 · 目标到达" : "已使能 · 运行中") : "在线 · 未使能"; // 逐行说明｜确认是否已使能，并区分目标到达与运行状态。

    DataGridViewRow[] Selected() // 逐行说明｜取得本次勾选的站点行。
    { // 逐行说明｜开始 Selected 方法代码块。
        if (!stations.EndEdit()) throw new InvalidOperationException("请完成当前单元格编辑。"); // 逐行说明｜先提交用户正在编辑的目标单元格。
        var rows = stations.Rows.Cast<DataGridViewRow>().Where(row => row.Cells["selected"].Value is true).ToArray(); // 逐行说明｜筛出左侧勾选框为 true 的行。
        if (rows.Length == 0) throw new InvalidOperationException("请勾选要操作的站点。"); // 逐行说明｜空选时提示用户至少勾选一台。
        return rows; // 逐行说明｜返回这一行计算的结果，结束当前方法。
    } // 逐行说明｜结束 Selected 方法代码块。

    WheelDrive RequireMotionPermission() // 逐行说明｜确认当前允许发送运动命令，并返回伺服控制实例。
    { // 逐行说明｜开始 RequireMotionPermission 方法代码块。
        if (drive == null) throw new InvalidOperationException("请先连接适配器。"); // 逐行说明｜根据这一行的条件决定是否执行后面的代码。
        if (closing || stopRequested || stopping || !waitingForStop.IsEmpty) // 逐行说明｜关窗、停机中或尚未确认停稳时，阻止新运动。
            throw new InvalidOperationException("请等待停止流程和停稳确认结束。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
        if (!permit.Checked) throw new InvalidOperationException("请先勾选允许发送运行指令。"); // 逐行说明｜运行许可勾选后才继续。
        return drive; // 逐行说明｜返回这一行计算的结果，结束当前方法。
    } // 逐行说明｜结束 RequireMotionPermission 方法代码块。

    // 单独使能只做状态转换。速度模式写入零速，位置模式保持新目标触发位清零。
    async Task EnableSelected(bool positionMode) // 逐行说明｜给勾选的站点单独使能，建立该模式的运行状态。
    { // 逐行说明｜开始 EnableSelected 方法代码块。
        var controller = RequireMotionPermission(); // 逐行说明｜先确认本次操作具备运动许可。
        var axes = Selected().Select(Axis).ToArray(); // 逐行说明｜取得所有勾选站点的完整参数。
        bool enableStarted = false; // 逐行说明｜标记是否已经开始使能，异常时据此处理部分下发。
        try // 逐行说明｜开始需要处理异常或释放资源的操作。
        { // 逐行说明｜开始条件分支代码块。
            await Task.Run(() => // 逐行说明｜在线程池依次校验并使能，避免界面卡住。
            { // 逐行说明｜开始匿名函数代码块。
                foreach (var axis in axes) // 逐行说明｜先遍历全组选中的轴。
                    controller.CheckEnable(axis, positionMode, owned.ContainsKey(axis.Node)); // 逐行说明｜读取这台轴的状态，检查配置、模式、行程及速度。

                foreach (var axis in axes) // 逐行说明｜全组检查通过后，再逐站执行使能。
                { // 逐行说明｜开始循环代码块。
                    if (stopRequested) throw new OperationCanceledException(); // 逐行说明｜有停止请求时立即退出后续下发。
                    enableStarted = true; // 逐行说明｜登记使能阶段已经开始。
                    owned[axis.Node] = axis; // 逐行说明｜将轴纳入本软件的受控集合。
                    controller.Enable(axis.Node, positionMode); // 逐行说明｜对指定模式执行伺服状态转换。
                } // 逐行说明｜结束循环代码块。
            }); // 逐行说明｜结束匿名函数代码块。
            foreach (var axis in axes) lastSample[axis.Node] = DateTime.UtcNow; // 逐行说明｜记下这些轴的反馈基准时间，下一轮继续从实机读取。
            string mode = positionMode ? "位置模式" : "速度模式"; // 逐行说明｜根据参数选择对应的日志模式文字。
            Log($"伺服使能已确认（{mode}）· 站点 {string.Join(", ", axes.Select(axis => axis.Node))}。"); // 逐行说明｜调用 Log，继续完成本段的条件分支。
        } // 逐行说明｜结束条件分支代码块。
        catch // 逐行说明｜捕获该分支指定的异常，并按下面的代码处理。
        { // 逐行说明｜开始条件分支代码块。
            if (enableStarted) stopRequested = true; // 逐行说明｜若事务已开始才失败，安排保护性停机。
            throw; // 逐行说明｜继续抛出当前异常，保留它原来的堆栈位置。
        } // 逐行说明｜结束条件分支代码块。
    } // 逐行说明｜结束 EnableSelected 方法代码块。

    // 批量运动入口。检查运行许可和勾选行，然后按所选模式解析目标。
    async Task Batch(bool positionMode) // 逐行说明｜批量执行速度目标或位置位移的入口。
    { // 逐行说明｜开始 Batch 方法代码块。
        var controller = RequireMotionPermission(); // 逐行说明｜确认已经具备发送命令的条件。
        var requests = Selected().Select(row => // 逐行说明｜遍历勾选行，并把界面输入转为各站点的运动请求。
        { // 逐行说明｜开始匿名函数代码块。
            var axis = Axis(row); // 逐行说明｜提取该轴的 Node ID、编码器比例及行程设置。
            string? input = Convert.ToString(row.Cells[positionMode ? "pulses" : "rpm"].Value); // 逐行说明｜位置模式取位移单元格，速度模式取 RPM 单元格。
            decimal target; // 逐行说明｜创建统一的目标变量，兼容整数位移和小数 RPM。
            if (positionMode && int.TryParse(input, out int pulses)) target = pulses; // 逐行说明｜位置模式要求位移可以解析为整型脉冲数。
            else if (!positionMode && decimal.TryParse(input, out var rpm)) target = rpm; // 逐行说明｜速度模式允许用十进制 RPM 表示目标。
            else throw new InvalidOperationException($"站点 {axis.Node} 的{(positionMode ? "位移脉冲须为整数" : "目标 RPM 无效")}。"); // 逐行说明｜输入无效时带站点号提示用户。
            return new WheelCommand(axis, positionMode, target); // 逐行说明｜把站点、模式和目标打包成独立的运动请求。
        }).ToArray(); // 逐行说明｜转换成数组，固定本次批量操作的站点与目标。
        bool staged = false; // 逐行说明｜记录是否走到了可能写入驱动器的阶段。
        try // 逐行说明｜开始需要处理异常或释放资源的操作。
        { // 逐行说明｜开始条件分支代码块。
            await Task.Run(() => // 逐行说明｜将逐站读取和下发放到后台线程。
            { // 逐行说明｜开始匿名函数代码块。
                // Prepare 只读取和校验。全组站点通过检查后，才开始写各站点的驱动器对象。
                var plans = requests.Select(cmd => controller.Prepare(cmd, owned.ContainsKey(cmd.Axis.Node))).ToArray(); // 逐行说明｜先检查全部站点并生成运动计划，完成后才开始准备写入。
                foreach (var plan in plans) // 逐行说明｜依次为每个已校验的站点准备驱动器。
                { // 逐行说明｜开始循环代码块。
                    if (stopRequested) throw new OperationCanceledException(); // 逐行说明｜每个站点开始前，先检查是否收到停止请求。
                    controller.Stage(plan, () => // 逐行说明｜执行当前站点准备，在实际准备写入前触发回调。
                    { // 逐行说明｜开始匿名函数代码块。
                        staged = true; // 逐行说明｜记录本次下发已开始，后续故障可据此进入快停。
                        owned[plan.Command.Axis.Node] = plan.Command.Axis; // 逐行说明｜将开始下发的这台轴加入受控集合。
                    }); // 逐行说明｜结束匿名函数代码块。
                } // 逐行说明｜结束循环代码块。
                // 按站点依次触发，再处理位置模式的目标接收握手。
                foreach (var plan in plans) controller.Trigger(plan); // 逐行说明｜所有计划准备完成后，逐站发出实际触发命令。
                foreach (var plan in plans) controller.Confirm(plan); // 逐行说明｜再逐站确认位置模式目标的接收握手。
            }); // 逐行说明｜结束匿名函数代码块。
            foreach (var cmd in requests) lastSample[cmd.Axis.Node] = DateTime.UtcNow; // 逐行说明｜刷新本组站点的反馈时间基准。
            Log($"{(positionMode ? "位置" : "速度")}指令已获确认 · 站点 {string.Join(", ", requests.Select(x => x.Axis.Node))}。"); // 逐行说明｜记录执行模式和已获确认的站点列表。
        } // 逐行说明｜结束条件分支代码块。
        catch (Exception ex) // 逐行说明｜捕获该分支指定的异常，并按下面的代码处理。
        { // 逐行说明｜开始条件分支代码块。
            // 已有下发或受控轴读到保护性异常时，全组执行快停。
            bool protection = ex is IOException or TimeoutException or SdoAbortException; // 逐行说明｜把通信错误、超时或 SDO 中止识别为保护性异常。
            if (staged || (protection && requests.Any(cmd => owned.ContainsKey(cmd.Axis.Node)))) // 逐行说明｜已下发过或受控轴出现保护性异常时，安排停机。
                stopRequested = true; // 逐行说明｜更新 stopRequested，供当前条件分支流程使用。
            throw; // 逐行说明｜继续抛出当前异常，保留它原来的堆栈位置。
        } // 逐行说明｜结束条件分支代码块。
    } // 逐行说明｜结束 Batch 方法代码块。

    // 取消运行许可，向全部受控站点发出快停。后续由轮询确认各站点是否停稳。
    async Task ApplyStop() // 逐行说明｜向本软件当前受控的轴请求全部快停。
    { // 逐行说明｜开始 ApplyStop 方法代码块。
        stopping = true; // 逐行说明｜登记停机正在执行，用来屏蔽重复停止操作。
        permit.Checked = false; // 逐行说明｜关掉运行许可，防止继续发送新目标。
        var adapter = bus; // 逐行说明｜取出当前适配器以便后续发送。
        try // 逐行说明｜开始需要处理异常或释放资源的操作。
        { // 逐行说明｜开始条件分支代码块。
            if (adapter == null || owned.IsEmpty) return; // 逐行说明｜缺少适配器或无受控轴时，结束本次发送。
            byte[] targets = owned.Keys.Order().ToArray(); // 逐行说明｜按 Node ID 排序并固定本次快停目标。
            var results = await Task.Run(() => // 逐行说明｜在线程池逐站发送快停并收集失败结果。
            { // 逐行说明｜开始匿名函数代码块。
                var problems = new List<string>(); // 逐行说明｜准备记录各站的快停发送异常。
                foreach (byte id in targets) // 逐行说明｜向每个受控站点进行一次发送尝试。
                { // 逐行说明｜开始循环代码块。
                    try { adapter.SendQuickStop(id); } // 逐行说明｜调用底层接口写入快停控制字。
                    catch (Exception ex) { problems.Add($"站点 {id} 快停发送失败：{ex.Message}"); } // 逐行说明｜收集发送失败的站点号和原因，然后继续处理其他站点。
                } // 逐行说明｜结束循环代码块。
                return problems; // 逐行说明｜将底层发送中的问题返回给界面。
            }); // 逐行说明｜结束匿名函数代码块。
            foreach (string problem in results) Log(problem); // 逐行说明｜把收集到的所有发送异常写入事件日志。
            foreach (byte id in targets) // 逐行说明｜将本次全部目标加入停稳确认流程。
            { // 逐行说明｜开始循环代码块。
                waitingForStop[id] = DateTime.UtcNow.AddSeconds(3); // 逐行说明｜给该站设置 3 秒停稳反馈的等待期限。
                retry.Remove(id); // 逐行说明｜清除重试等待，让下轮能尽快检查停稳。
            } // 逐行说明｜结束循环代码块。
            if (results.Count == 0) // 逐行说明｜所有快停发送尝试成功后，显示等待反馈提示。
                Log($"已向站点 {string.Join(", ", targets)} 请求快停，等待零速反馈。"); // 逐行说明｜调用 Log，继续完成本段的条件分支。
            else Log("存在站点快停发送失败，请立即使用现场硬件急停。"); // 逐行说明｜前面的条件未满足时，执行备用分支。
        } // 逐行说明｜结束条件分支代码块。
        finally { stopping = false; stopRequested = false; } // 逐行说明｜清除快停执行与请求标志，真正停稳由之后的轮询确认。
    } // 逐行说明｜结束 ApplyStop 方法代码块。

    // 读取故障码或复位被勾选的站点。复位前检查受控轴状态并要求操作员确认。
    async Task FaultCommand(bool clear) // 逐行说明｜读取或清除勾选站点的故障。
    { // 逐行说明｜开始 FaultCommand 方法代码块。
        if (drive == null || clear && !owned.IsEmpty) throw new InvalidOperationException("请先连接，故障复位前须停止受控轴。"); // 逐行说明｜连接后可操作，执行复位时还要求没有受控轴。
        var ids = Selected().Select(row => Axis(row).Node).ToArray(); // 逐行说明｜取得此次要处理的站点编号快照。
        if (clear && MessageBox.Show(this, "确认故障原因已消除，并复位勾选站点？", "故障复位", // 逐行说明｜故障复位前弹窗，请操作者核实故障原因已经消除。
                MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return; // 逐行说明｜用户未确认时，结束复位命令。
        var controller = drive; // 逐行说明｜取出当前伺服控制层，供后台读故障或复位使用。
        foreach (byte id in ids) // 逐行说明｜按勾选列表逐台读故障或复位。
        { // 逐行说明｜开始循环代码块。
            if (clear) // 逐行说明｜clear 为 true 时进入复位分支。
            { // 逐行说明｜开始条件分支代码块。
                await Task.Run(() => controller.ResetFault(id)); // 逐行说明｜后台写故障复位控制字并验证故障位。
                Log($"站点 {id} 无有效故障位。"); // 逐行说明｜将复位结果写入站点日志。
            } // 逐行说明｜结束条件分支代码块。
            else // 逐行说明｜前面的条件未满足时，执行备用分支。
            { // 逐行说明｜开始条件分支代码块。
                int code = await Task.Run(() => controller.FaultCode(id)); // 逐行说明｜后台读取该驱动器的故障码。
                Log($"站点 {id} 故障码 0x{code:X4}"); // 逐行说明｜用四位十六进制显示故障码，便于对照 Eservo。
            } // 逐行说明｜结束条件分支代码块。
        } // 逐行说明｜结束循环代码块。
    } // 逐行说明｜结束 FaultCommand 方法代码块。

    // VS 设计器保留的空事件处理器。添加站点功能由构造函数中的 Click 绑定执行。
    private void addNode_Click(object sender, EventArgs e) // 逐行说明｜设计器绑定的空处理器，真实的新增站点事件在构造函数中。
    { // 逐行说明｜开始条件分支代码块。

    } // 逐行说明｜结束条件分支代码块。
} // 逐行说明｜结束类型代码块。
