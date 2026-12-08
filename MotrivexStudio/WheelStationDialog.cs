namespace MotrivexStudio; // 逐行说明｜声明这些类型所在的命名空间，便于项目组织和引用。

sealed class
    WheelStationDialog : Form // 逐行说明｜定义站点配置弹窗及它的控件。
{ // 逐行说明｜开始类型代码块。
    readonly NumericUpDown node = Number(1, 127), pulses = Number(0, uint.MaxValue), // 逐行说明｜建立站点 ID 和每圈脉冲数的输入控件，分别限定整数范围。
        maxRpm = Number(0, 600000, 2), travel = Number(0, int.MaxValue), positionRpm = Number(0, 600000, 2); // 逐行说明｜创建最高速度、位置范围与定位速度输入框，速度允许保留两位小数。
    readonly TextBox name = new() { MaxLength = 32 }; // 逐行说明｜轴名称输入限制为 32 个字符。
    readonly ComboBox encoder = new() { DropDownStyle = ComboBoxStyle.DropDownList }; // 逐行说明｜编码器只允许从下拉列表选择。
    decimal customPulses; // 逐行说明｜保存切换预设前用户自定义的每圈脉冲数。

    public WheelAxis Result => new((byte)node.Value, name.Text.Trim(), (uint)pulses.Value, // 逐行说明｜将弹窗填写的站点号、轴名称和每圈脉冲数装入站点配置。
        maxRpm.Value, (int)travel.Value, positionRpm.Value) // 逐行说明｜继续装入速度上限、位置范围和定位速度。
    { Encoder = (EncoderPreset)encoder.SelectedIndex }; // 逐行说明｜同时记录从下拉列表选中的编码器预设。

    public WheelStationDialog(WheelAxis axis) // 逐行说明｜使用当前站点配置初始化弹窗。
    { // 逐行说明｜开始 WheelStationDialog 类型或构造器代码块。
        SuspendLayout(); // 逐行说明｜暂缓布局，避免添加每个控件时重复计算位置。
        Text = "舵轮站点设置"; // 逐行说明｜设置站点设置对话框标题。
        Font = new Font("Microsoft YaHei UI", 9); // 逐行说明｜设置弹窗的中文字体和字号。
        ClientSize = new Size(540, 408); // 逐行说明｜指定弹窗客户区起始大小。
        StartPosition = FormStartPosition.CenterParent; // 逐行说明｜让弹窗居中显示在主窗口上。
        FormBorderStyle = FormBorderStyle.FixedDialog; // 逐行说明｜使用固定的对话框边框。
        MaximizeBox = MinimizeBox = false; // 逐行说明｜关闭最大化和最小化按钮。
        node.Value = axis.Node; // 逐行说明｜将现有 Node ID 填到界面。
        name.Text = axis.Name; // 逐行说明｜将现有轴名称填到界面。
        pulses.Value = customPulses = axis.PulsesPerTurn; // 逐行说明｜用已保存的脉冲数初始化输入框和自定义缓存。
        // 预设给出上位机的每电机圈指令脉冲数。现场电子齿轮比例不同可选自定义。
        encoder.Items.AddRange(["自定义", "17 位绝对值", "2500 线增量式（四倍频）"]); // 逐行说明｜列出支持的两种编码器预设及自定义。
        encoder.SelectedIndex = axis.Encoder switch // 逐行说明｜根据编码器和实际每圈脉冲数恢复下拉选中项。
        { // 逐行说明｜开始 WheelStationDialog 类型或构造器代码块。
            EncoderPreset.Absolute17Bit when axis.PulsesPerTurn == 131072 => (int)axis.Encoder, // 逐行说明｜只有配置与 17 位预设一致时才选中该预设。
            EncoderPreset.Incremental2500Line when axis.PulsesPerTurn == 10000 => (int)axis.Encoder, // 逐行说明｜只有配置与 2500 线四倍频预设一致时才选中该预设。
            _ => (int)EncoderPreset.Custom // 逐行说明｜其他比例保留为自定义，避免覆盖现场值。
        }; // 逐行说明｜结束 WheelStationDialog 类型或构造器代码块。
        pulses.Enabled = encoder.SelectedIndex == (int)EncoderPreset.Custom; // 逐行说明｜自定义模式下才允许直接填写每圈脉冲数。
        pulses.ValueChanged += (_, _) => // 逐行说明｜监听脉冲数输入值变化。
        { // 逐行说明｜开始匿名函数代码块。
            if (encoder.SelectedIndex == (int)EncoderPreset.Custom) customPulses = pulses.Value; // 逐行说明｜只在自定义模式下记住用户的脉冲数。
        }; // 逐行说明｜结束匿名函数代码块。
        // 切换编码器预设时更新脉冲数，回到自定义时恢复之前填写的值。
        encoder.SelectedIndexChanged += (_, _) => // 逐行说明｜监听编码器预设更改。
        { // 逐行说明｜开始匿名函数代码块。
            var preset = (EncoderPreset)encoder.SelectedIndex; // 逐行说明｜把选中项位置转换成内部编码器枚举。
            pulses.Enabled = preset == EncoderPreset.Custom; // 逐行说明｜按选项启用或禁用脉冲数手动编辑。
            pulses.Value = preset switch // 逐行说明｜根据所选编码器更新每圈指令脉冲数。
            { // 逐行说明｜开始匿名函数代码块。
                EncoderPreset.Absolute17Bit => 131072, // 逐行说明｜17 位绝对值预设回填 131072。
                EncoderPreset.Incremental2500Line => 10000, // 逐行说明｜2500 线增量式预设回填四倍频后的 10000。
                _ => customPulses // 逐行说明｜重新选自定义时恢复原先输入的值。
            }; // 逐行说明｜结束匿名函数代码块。
        }; // 逐行说明｜结束匿名函数代码块。
        maxRpm.Value = axis.MaxRpm; // 逐行说明｜加载该轴已保存的速度上限。
        travel.Value = axis.TravelLimit; // 逐行说明｜加载该轴已保存的位置范围。
        positionRpm.Value = axis.PositionRpm; // 逐行说明｜加载该轴已保存的定位速度。
        var layout = new TableLayoutPanel // 逐行说明｜创建容纳表单滚动区和底部按钮的布局。
        { // 逐行说明｜开始初始化代码块。
            Dock = DockStyle.Fill, // 逐行说明｜让外层布局填满弹窗客户区。
            ColumnCount = 1, // 逐行说明｜外层布局只用一列。
            RowCount = 2, // 逐行说明｜外层包含表单及按钮两行。
            Padding = new Padding(12) // 逐行说明｜在弹窗内侧留下间距。
        }; // 逐行说明｜结束初始化代码块。
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // 逐行说明｜让单列占满可用宽度。
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // 逐行说明｜让第一行占用扣除按钮区后的空间。
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 逐行说明｜底部按钮行按实际内容自动确定高度。

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty }; // 逐行说明｜增加可滚动面板，缩放后空间不足时仍可访问底部字段。
        var fields = new TableLayoutPanel // 逐行说明｜建立两列表格，左边显示标签，右边放输入框。
        { // 逐行说明｜开始初始化代码块。
            Dock = DockStyle.Top, // 逐行说明｜字段区域贴在滚动容器顶部。
            AutoSize = true, // 逐行说明｜根据字段内容计算表格高度。
            AutoSizeMode = AutoSizeMode.GrowAndShrink, // 逐行说明｜允许字段区根据字体或内容伸缩。
            ColumnCount = 2, // 逐行说明｜指定两列分别放名称与输入。
            RowCount = 8, // 逐行说明｜预留七组字段及一行说明。
            Padding = new Padding(4, 4, 12, 0) // 逐行说明｜在表格四周留出内边距。
        }; // 逐行说明｜结束初始化代码块。
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54)); // 逐行说明｜字段标签列占可用宽度的 54%。
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46)); // 逐行说明｜输入区占可用宽度的 46%。
        var rows = new (string Caption, Control Control)[] // 逐行说明｜建立字段标签与对应输入控件的配对列表。
        { // 逐行说明｜开始初始化代码块。
            ("CANopen Node ID", node), ("轴名称", name), ("编码器类型", encoder), // 逐行说明｜定义站点号、名称与编码器选项的标签和输入列。
            ("每电机圈指令脉冲数", pulses), ("速度绝对上限 (RPM)", maxRpm), // 逐行说明｜定义每圈脉冲数和限速的标签及输入列。
            ("位置绝对上限 (脉冲)", travel), ("定位运行速度 (RPM)", positionRpm) // 逐行说明｜定义位置上限和定位速度的标签及输入列。
        }; // 逐行说明｜结束初始化代码块。
        for (int i = 0; i < rows.Length; i++) // 逐行说明｜遍历每组字段，按顺序把它们加入表格。
        { // 逐行说明｜开始循环代码块。
            var (caption, field) = rows[i]; // 逐行说明｜解构得到当前字段的说明文字和控件。
            fields.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 逐行说明｜使这一行自动适应控件和字体高度。
            var label = new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 8, 6) }; // 逐行说明｜构造左侧字段标签，并设置对齐和留白。
            field.Anchor = AnchorStyles.Left | AnchorStyles.Right; // 逐行说明｜横向拉伸输入框，使它随该列变化。
            field.Margin = new Padding(3, 6, 3, 6); // 逐行说明｜在每个输入框周围留出间隔。
            field.AccessibleName = caption; // 逐行说明｜为键盘辅助和自动识别提供字段名称。
            fields.Controls.Add(label, 0, i); // 逐行说明｜把字段说明放进当前行左列。
            fields.Controls.Add(field, 1, i); // 逐行说明｜把实际输入控件放进当前行右列。
        } // 逐行说明｜结束循环代码块。
        var note = new Label // 逐行说明｜创建关于编码器比例和速度单位的说明文字。
        { // 逐行说明｜开始初始化代码块。
            AutoSize = true, // 逐行说明｜根据说明文字内容调整控件大小。
            Dock = DockStyle.Top, // 逐行说明｜将说明文字从单元格顶部开始排版。
            Margin = new Padding(3, 12, 3, 6), // 逐行说明｜在说明段落周围留白。
            Text = "预设按每电机圈 131072 或 10000 个指令脉冲换算。若电子齿轮改变了实际每圈指令数，请用自定义。速度指令 = RPM × 每圈指令脉冲数 ÷ 60。" // 逐行说明｜提醒使用正确的每圈指令脉冲数，并在界面显示 RPM 换算公式。
        }; // 逐行说明｜结束初始化代码块。
        fields.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 逐行说明｜给说明文字添加一个自适应高度的行。
        fields.Controls.Add(note, 0, rows.Length); // 逐行说明｜将说明放在最后一个字段后面。
        fields.SetColumnSpan(note, 2); // 逐行说明｜让说明文字跨越表格的两列。
        fields.ClientSizeChanged += (_, _) => // 逐行说明｜字段区域大小变化时重新限制说明宽度。
            note.MaximumSize = new Size(Math.Max(1, fields.ClientSize.Width - fields.Padding.Horizontal - note.Margin.Horizontal), 0); // 逐行说明｜减去边距并设置最大宽度，使过长文本自动换行。
        scroll.Controls.Add(fields); // 逐行说明｜把字段表格放入滚动面板。

        var footer = new FlowLayoutPanel // 逐行说明｜创建底部的保存和取消按钮区域。
        { // 逐行说明｜开始初始化代码块。
            Dock = DockStyle.Fill, // 逐行说明｜将按钮栏填满最下方的单元格。
            AutoSize = true, // 逐行说明｜按按钮和间距确定按钮栏高度。
            AutoSizeMode = AutoSizeMode.GrowAndShrink, // 逐行说明｜让按钮区域能跟随按钮实际高度改变。
            FlowDirection = FlowDirection.RightToLeft, // 逐行说明｜把按钮从右向左靠边排列。
            WrapContents = false, // 逐行说明｜让保存和取消始终在同一行。
            Padding = new Padding(0, 6, 0, 0), // 逐行说明｜按钮上方留出间隔。
            Margin = Padding.Empty // 逐行说明｜清除按钮栏的额外外边距。
        }; // 逐行说明｜结束初始化代码块。
        var ok = new Button { Text = "保存站点", AutoSize = true, MinimumSize = new Size(96, 32) }; // 逐行说明｜创建具有最小尺寸的保存按钮。
        var cancel = new Button { Text = "取消", AutoSize = true, MinimumSize = new Size(96, 32), DialogResult = DialogResult.Cancel }; // 逐行说明｜创建取消按钮，点击时返回 Cancel。
        footer.Controls.AddRange([cancel, ok]); // 逐行说明｜将取消和保存按钮加入底栏，对应从右到左的排列。
        layout.Controls.Add(scroll, 0, 0); // 逐行说明｜将可以滚动的输入区放到弹窗第一行。
        layout.Controls.Add(footer, 0, 1); // 逐行说明｜将固定的按钮栏放在弹窗第二行。
        Controls.Add(layout); // 将布局添加到弹窗。
        StudioTheme.Apply(this);
        // 确认填写了轴名称，并保证定位 RPM 在该轴的速度上限以内。
        ok.Click += (_, _) => // 逐行说明｜绑定保存按钮的验证逻辑。
        { // 逐行说明｜开始匿名函数代码块。
            if (string.IsNullOrWhiteSpace(name.Text) || positionRpm.Value > maxRpm.Value) // 逐行说明｜轴名称必须有内容，定位 RPM 也不能超过该轴最高速度。
            { // 逐行说明｜开始条件分支代码块。
                MessageBox.Show(this, "请填写轴名称，定位速度不得超过速度上限。"); // 逐行说明｜显示发现的填写问题。
                return; // 逐行说明｜保留弹窗，允许用户修正输入。
            } // 逐行说明｜结束条件分支代码块。
            DialogResult = DialogResult.OK; // 逐行说明｜校验通过时以 OK 结果返回主窗口。
        }; // 逐行说明｜结束匿名函数代码块。
        AcceptButton = ok; // 逐行说明｜Enter 键触发保存按钮。
        CancelButton = cancel; // 逐行说明｜Esc 键触发取消按钮。
        AutoScaleDimensions = new SizeF(96F, 96F); // 逐行说明｜指定界面初始尺寸以 96 DPI 为设计基准。
        AutoScaleMode = AutoScaleMode.Dpi; // 逐行说明｜显示缩放变化时按 DPI 调整布局。
        ResumeLayout(); // 逐行说明｜恢复布局并按最新的控件配置计算位置。

    } // 逐行说明｜结束 WheelStationDialog 类型或构造器代码块。
    protected override void OnLoad(EventArgs e) // 逐行说明｜弹窗载入时把尺寸限制在所在屏幕的工作区。
    { // 逐行说明｜开始 OnLoad 方法代码块。
        base.OnLoad(e); // 逐行说明｜先处理 WinForms 的默认载入事件。
        var area = (Owner is { } owner ? Screen.FromControl(owner) : Screen.FromControl(this)).WorkingArea; // 逐行说明｜优先取主窗口所在屏幕，获得可用显示区域。
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height)); // 逐行说明｜将弹窗尺寸限制在可用工作区内。
    } // 逐行说明｜结束 OnLoad 方法代码块。

    private void InitializeComponent() // 逐行说明｜设计器保留的空初始化方法，实际弹窗布局由构造函数创建。
    { // 逐行说明｜开始 InitializeComponent 方法代码块。

    } // 逐行说明｜结束 InitializeComponent 方法代码块。

    static NumericUpDown Number(decimal minimum, decimal maximum, int decimals = 0) => // 逐行说明｜用统一方法创建指定数值范围和小数位的输入框。
        new() { Minimum = minimum, Maximum = maximum, DecimalPlaces = decimals }; // 逐行说明｜给新建的数值控件设置最小值、最大值和小数精度。
} // 逐行说明｜结束类型代码块。
