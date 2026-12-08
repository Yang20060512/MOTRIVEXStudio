using System.Drawing.Drawing2D; // 逐行说明｜引入绘图质量设置，例如曲线的抗锯齿。

namespace MotrivexStudio; // 逐行说明｜声明这些类型所在的命名空间，便于项目组织和引用。

public sealed class CurrentTrend : Control // 逐行说明｜定义可以放在 WinForms 主窗口上的自绘电流波形控件。
{ // 逐行说明｜开始类型代码块。
    readonly Dictionary<byte, Queue<(double Time, double? Amps)>> points = []; // 逐行说明｜用站点号索引各自的采样队列，每条记录含时间与可为空的电流。
    readonly string unit = "A";
    readonly string emptyMessage = "连接适配器后等待站点电流反馈";
    static readonly Color[] palette = [StudioTheme.Accent, StudioTheme.Data,
        StudioTheme.Warning, Color.FromArgb(201, 158, 255), Color.FromArgb(250, 136, 158),
        Color.FromArgb(223, 217, 105), Color.FromArgb(115, 227, 244), Color.FromArgb(195, 207, 227)];
    const double WindowSeconds = 20; // 逐行说明｜图表始终展示最近 20 秒的数据。
    byte? focusNode; // 逐行说明｜保存当前筛选的站点。空值表示显示全部。
    internal void ShowNode(byte? node) // 逐行说明｜选择只看指定站点或切回全部曲线。
    { // 逐行说明｜开始 ShowNode 方法代码块。
        focusNode = node; // 逐行说明｜更新当前选中的站点筛选。
        Invalidate(); // 逐行说明｜提交一次重绘请求，显示新的筛选结果。
    } // 逐行说明｜结束 ShowNode 方法代码块。

    public CurrentTrend() // 逐行说明｜配置电流控件的绘图方式和辅助功能。
    { // 逐行说明｜开始 CurrentTrend 类型或构造器代码块。
        DoubleBuffered = true; // 逐行说明｜启用双缓冲，减少快速重绘时的闪烁。
        ResizeRedraw = true; // 逐行说明｜控件大小改变时重新计算坐标和曲线。
        BackColor = StudioTheme.Background; // 使用与数据面板相同的深色绘图区。
        AccessibleName = "各站点实际相电流有效值曲线"; // 逐行说明｜为屏幕阅读和自动化识别提供名称。
    } // 逐行说明｜结束 CurrentTrend 类型或构造器代码块。

    // 两个显示窗口共用同一批电流数据，各自独立绘制。
    internal CurrentTrend(CurrentTrend source) : this() => points = source.points;

    internal CurrentTrend(string unit, string emptyMessage) : this()
    {
        this.unit = unit;
        this.emptyMessage = emptyMessage;
        AccessibleName = "实时噪声波形";
    }

    internal static Color StationColor(byte node) => palette[(node - 1) % palette.Length]; // 逐行说明｜把站点编号映射到固定配色，编号较大时循环使用颜色。
    // 按站点记录采集时间和安培值。空值代表本次电流反馈缺失。
    internal void Record(byte node, double? amps, double time) // 逐行说明｜记录一个站点的新采样。
    { // 逐行说明｜开始 Record 方法代码块。
        if (!points.TryGetValue(node, out var series)) // 逐行说明｜查找该站点已经存在的曲线队列。
            points[node] = series = new(); // 逐行说明｜首次采到该站点时创建一条空队列。
        series.Enqueue((time, amps)); // 保存采样时刻，界面刷新延迟不改变横坐标。
        while (series.TryPeek(out var first) && (first.Time < time - WindowSeconds || series.Count > 2048))
            series.Dequeue();
        Invalidate(); // 逐行说明｜通知界面在下一次绘制时显示新数据。
    } // 逐行说明｜结束 Record 方法代码块。
    internal void Forget(byte node) // 逐行说明｜清除指定站点的曲线记录。
    { // 逐行说明｜开始 Forget 方法代码块。
        points.Remove(node); // 逐行说明｜把该站点的队列从字典移除。
        Invalidate(); // 逐行说明｜请求重绘以移除该站点旧曲线。
    } // 逐行说明｜结束 Forget 方法代码块。
    internal void Clear() // 逐行说明｜清空图表全部站点数据。
    { // 逐行说明｜开始 Clear 方法代码块。
        points.Clear(); // 逐行说明｜清除字典中的所有历史采样。
        Invalidate(); // 逐行说明｜请求刷新成空图表。
    } // 逐行说明｜结束 Clear 方法代码块。

    protected override void OnPaint(PaintEventArgs e) // 逐行说明｜重写 WinForms 绘制事件，画出坐标轴和曲线。
    { // 逐行说明｜开始 OnPaint 方法代码块。
        base.OnPaint(e); // 逐行说明｜先让父类完成默认绘制。
        int left = LogicalToDeviceUnits(66); // 逐行说明｜给纵轴数值留下左边空间，按 DPI 换算。
        int right = LogicalToDeviceUnits(25); // 逐行说明｜给右侧标签保留空间。
        int top = LogicalToDeviceUnits(13); // 逐行说明｜设置图区上边距。
        int bottom = LogicalToDeviceUnits(28); // 逐行说明｜给横轴刻度保留底部空间。
        var area = new Rectangle(left, top, Width - left - right, Height - top - bottom); // 逐行说明｜扣除边距得到真正绘制曲线的矩形。
        if (area.Width < 50 || area.Height < 30) return; // 逐行说明｜控件太小时提前结束，避免计算非法坐标。
        double now = TestClock.Seconds; // 逐行说明｜得到当前的横轴秒数。
        // 横轴保留最近 20 秒。纵轴根据当前显示范围的数据自动调整。
        double start = now - WindowSeconds; // 逐行说明｜用当前时间减去窗口跨度，得到左边界。
        double max = 1; // 逐行说明｜默认纵轴至少显示到 1 A。
        bool hasCurrent = false; // 逐行说明｜记录当前视图中是否存在有效样本。
        foreach (var (node, series) in points) // 逐行说明｜检查各站点采样的时间与电流范围。
        { // 逐行说明｜开始循环代码块。
            while (series.TryPeek(out var first) && first.Time < start) series.Dequeue(); // 逐行说明｜从每个队列头部丢弃早于显示窗口的样本。
            if (focusNode.HasValue && focusNode != node) continue; // 逐行说明｜启用单站显示时，跳过别的站点。
            foreach (var (_, amps) in series) // 逐行说明｜遍历该站点保留下来的电流样本。
            { // 逐行说明｜开始循环代码块。
                if (!amps.HasValue) continue; // 逐行说明｜缺少采样值的记录不参与纵轴量程统计。
                max = Math.Max(max, amps.Value); // 逐行说明｜用当前最大的电流值调整纵轴的上限。
                hasCurrent = true; // 逐行说明｜标记至少有一个有效样本。
            } // 逐行说明｜结束循环代码块。
        } // 逐行说明｜结束循环代码块。
        max = Math.Ceiling(max); // 逐行说明｜把纵轴上限向上取整，获得易读刻度。
        var g = e.Graphics; // 逐行说明｜取得本次绘制的画布。
        g.SmoothingMode = SmoothingMode.AntiAlias; // 逐行说明｜对线条启用抗锯齿。
        using var caption = new SolidBrush(StudioTheme.Muted); // 逐行说明｜创建轴标签文字所用的画刷。
        using var grid = new Pen(StudioTheme.Border); // 逐行说明｜创建网格线的画笔。
        for (int i = 0; i <= 4; i++) // 逐行说明｜绘制五条等距刻度线。
        { // 逐行说明｜开始循环代码块。
            int x = area.Left + area.Width * i / 4; // 逐行说明｜计算第 i 个时间刻度对应的水平坐标。
            int y = area.Bottom - area.Height * i / 4; // 逐行说明｜计算第 i 个电流刻度对应的垂直坐标。
            g.DrawLine(grid, area.Left, y, area.Right, y); // 逐行说明｜画一条电流刻度的水平网格线。
            g.DrawLine(grid, x, area.Top, x, area.Bottom); // 逐行说明｜画一条时间刻度的垂直网格线。
            g.DrawString((max * i / 4).ToString("0.##") + " " + unit, Font, caption, LogicalToDeviceUnits(5), y - Font.Height / 2); // 逐行说明｜标出纵轴刻度，采用当前图表单位。
            string tick = (i * 5 - 20).ToString() + " s"; // 逐行说明｜计算相对当前时刻的横轴文案，单位秒。
            var tickWidth = g.MeasureString(tick, Font).Width; // 逐行说明｜测量标签宽度，用于把文字居中到刻度线上。
            g.DrawString(tick, Font, caption, x - tickWidth / 2, area.Bottom + LogicalToDeviceUnits(4)); // 逐行说明｜在横轴下方绘制时间标签。
        } // 逐行说明｜结束循环代码块。
        if (!hasCurrent) // 逐行说明｜无有效电流可用时显示等待提示。
        { // 逐行说明｜开始条件分支代码块。
            string message = emptyMessage; // 逐行说明｜设置无采样时的提示内容。
            var size = g.MeasureString(message, Font); // 逐行说明｜测量这条提示所需的宽度。
            g.DrawString(message, Font, caption, area.Left + (area.Width - size.Width) / 2, area.Top + area.Height / 2); // 逐行说明｜把提示放到绘图区中央。
            return; // 逐行说明｜空图已经画完，退出本次绘制。
        } // 逐行说明｜结束条件分支代码块。
        foreach (var (node, series) in points) // 逐行说明｜逐台站点绘制可用的电流曲线。
        { // 逐行说明｜开始循环代码块。
            if (focusNode.HasValue && focusNode != node) continue; // 逐行说明｜如果筛选了单站，跳过其余曲线。
            using var pen = new Pen(StationColor(node), 2); // 逐行说明｜以该站点固定颜色创建绘线画笔。
            using var dot = new SolidBrush(pen.Color); // 逐行说明｜用同色画刷绘制一段曲线的起点。
            PointF? previous = null; // 逐行说明｜保存上一个有效点，初始状态为空。
            foreach (var (time, amps) in series) // 逐行说明｜按时间顺序取出该站点每个样本。
            { // 逐行说明｜开始循环代码块。
                // 反馈缺失时断开曲线，避免用直线跨过未采集到的区间。
                if (amps == null) { previous = null; continue; } // 逐行说明｜遇到空点时中断连线，并等待下一段有效数据。
                var point = new PointF(area.Left + area.Width * (float)((time - start) / WindowSeconds), // 逐行说明｜把相对采样时间换算成绘图区的水平坐标。
                    area.Bottom - area.Height * (float)(amps.Value / max)); // 逐行说明｜按纵轴量程将电流换成从底部向上的位置。
                if (previous.HasValue) g.DrawLine(pen, previous.Value, point); // 逐行说明｜有前一个有效点时，把两点连起来。
                else g.FillEllipse(dot, point.X - 2, point.Y - 2, 4, 4); // 逐行说明｜这一段刚开始时，在第一个点画一个标记。
                previous = point; // 逐行说明｜记住本次坐标，供下一条线段使用。
            } // 逐行说明｜结束循环代码块。
        } // 逐行说明｜结束循环代码块。
    } // 逐行说明｜结束 OnPaint 方法代码块。
} // 逐行说明｜结束类型代码块。
