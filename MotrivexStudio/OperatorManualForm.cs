using System.Text.Json; // 逐行说明｜引入 JSON 序列化工具，用于读取和保存本地数据。

namespace MotrivexStudio; // 逐行说明｜声明这些类型所在的命名空间，便于项目组织和引用。

sealed class OperatorManualForm : Form // 逐行说明｜定义软件内置的使用说明窗体。
{ // 逐行说明｜开始类型代码块。
    public sealed record Block(string Heading, string[] Lines); // 逐行说明｜描述一段说明，由小标题与若干正文句组成。
    public sealed record Chapter(string Title, string Intro, Block[] Blocks); // 逐行说明｜描述说明书的一章，包括标题、引言和小节列表。

    readonly ListBox chapters = new() { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = "说明书目录" }; // 逐行说明｜建立左侧目录列表并让它填满布局单元格。
    readonly RichTextBox article = new() // 逐行说明｜建立用于显示带样式正文的富文本控件。
    { // 逐行说明｜开始类型代码块。
        Dock = DockStyle.Fill, ReadOnly = true, BackColor = StudioTheme.Panel, BorderStyle = BorderStyle.None, // 逐行说明｜将阅读区设为只读、面板底色并填满右列。
        DetectUrls = false, ScrollBars = RichTextBoxScrollBars.Vertical, AccessibleName = "说明书章节正文" // 逐行说明｜使用纵向滚动条，并为辅助功能提供正文名称。
    }; // 逐行说明｜结束类型代码块。
    readonly Chapter[] manual; // 逐行说明｜保留反序列化后的完整章节列表。

    public OperatorManualForm() // 逐行说明｜读取内置资源并构造说明书界面。
    { // 逐行说明｜开始 OperatorManualForm 类型或构造器代码块。
        using var resource = typeof(OperatorManualForm).Assembly.GetManifestResourceStream("OperatorManual.json") // 逐行说明｜从程序集打开内置的说明书 JSON。
            ?? throw new IOException("软件内的说明书资源缺失。"); // 逐行说明｜资源缺失时给出明确错误，交由调用方记录。
        manual = JsonSerializer.Deserialize<Chapter[]>(resource) ?? throw new IOException("无法读取软件使用说明。"); // 逐行说明｜把 JSON 文本解析成章节对象数组。
        SuspendLayout(); // 逐行说明｜添加控件时暂缓计算布局。
        Text = "MOTRIVEX Studio · 使用说明"; // 逐行说明｜设置用户看到的帮助窗口标题。
        StartPosition = FormStartPosition.CenterParent; // 逐行说明｜打开时居中在主窗体上。
        ShowInTaskbar = false; // 逐行说明｜说明作为主窗口的附属窗体，不单独占用任务栏位置。
        ClientSize = new Size(830, 530); // 逐行说明｜设置说明窗体初始客户区大小。
        MinimumSize = new Size(580, 350); // 逐行说明｜设置说明窗体缩放时的最小尺寸。
        Font = new Font("Microsoft YaHei UI", 10F); // 逐行说明｜设置目录和正文使用的中文字体。

        var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(12) }; // 逐行说明｜构造带留白的两列布局，让它填满说明窗体。
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 29)); // 逐行说明｜左侧 29% 宽度用于目录。
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 71)); // 逐行说明｜右侧 71% 宽度用于正文。
        columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // 逐行说明｜让目录与正文占满可用高度。
        article.Margin = new Padding(12, 3, 3, 3); // 逐行说明｜在正文区和章节列表之间设置留白。
        columns.Controls.Add(chapters, 0, 0); // 逐行说明｜把章节目录放入左列。
        columns.Controls.Add(article, 1, 0); // 逐行说明｜把富文本正文放入右列。
        Controls.Add(columns); // 将布局添加到说明窗体。
        StudioTheme.Apply(this);

        chapters.Items.AddRange(manual.Select(chapter => (object)chapter.Title).ToArray()); // 逐行说明｜从章节数据中提取标题，填充左侧目录。
        chapters.SelectedIndexChanged += (_, _) => // 逐行说明｜用户切换章节时刷新右侧正文。
        { // 逐行说明｜开始匿名函数代码块。
            if (chapters.SelectedIndex >= 0) ShowChapter(manual[chapters.SelectedIndex]); // 逐行说明｜有有效选中项时，按索引取出对应的章节数据。
        }; // 逐行说明｜结束匿名函数代码块。
        if (chapters.Items.Count > 0) chapters.SelectedIndex = 0; // 逐行说明｜存在目录项时默认选中第一章。
        AutoScaleDimensions = new SizeF(96F, 96F); // 逐行说明｜以 96 DPI 为设计尺寸基准。
        AutoScaleMode = AutoScaleMode.Dpi; // 逐行说明｜让控件按照显示缩放比例调整。
        ResumeLayout(); // 逐行说明｜恢复并计算完整布局。
    } // 逐行说明｜结束 OperatorManualForm 类型或构造器代码块。

    protected override void OnLoad(EventArgs e) // 逐行说明｜在窗口载入时核对屏幕尺寸。
    { // 逐行说明｜开始 OnLoad 方法代码块。
        base.OnLoad(e); // 逐行说明｜先执行基类 WinForms 窗口加载行为。
        var area = (Owner is { } owner ? Screen.FromControl(owner) : Screen.FromControl(this)).WorkingArea; // 逐行说明｜取主窗口所在屏幕的可用范围，没有主窗口时取本窗体所在屏幕。
        MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height)); // 逐行说明｜小屏幕上把最小尺寸也限制在工作区之内。
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height)); // 逐行说明｜让窗体打开后能完整放进工作区。
    } // 逐行说明｜结束 OnLoad 方法代码块。

    void ShowChapter(Chapter chapter) // 逐行说明｜在右侧显示指定章节并为各层标题设置样式。
    { // 逐行说明｜开始 ShowChapter 方法代码块。
        article.Clear(); // 逐行说明｜切换章节前清空上一章内容。
        using var title = new Font(Font.FontFamily, 17F, FontStyle.Bold); // 逐行说明｜创建本章大标题使用的粗体字。
        using var heading = new Font(Font, FontStyle.Bold); // 逐行说明｜创建小节标题所用的粗体字。
        Append(chapter.Title + "\n\n", title, StudioTheme.Text); // 逐行说明｜追加章节大标题和两次换行。
        Append(chapter.Intro + "\n\n", Font, StudioTheme.Muted); // 逐行说明｜在标题下加入章节引言。
        foreach (var block in chapter.Blocks) // 逐行说明｜依次显示该章节里的小节。
        { // 逐行说明｜开始循环代码块。
            Append(block.Heading + "\n", heading, StudioTheme.Accent); // 逐行说明｜用绿色突出小节标题。
            foreach (var line in block.Lines) // 逐行说明｜逐条处理小节里的正文段落。
                Append("•  " + line + "\n\n", Font, StudioTheme.Text); // 逐行说明｜给每条说明加项目符号和空行。
        } // 逐行说明｜结束循环代码块。
        article.Select(0, 0); // 逐行说明｜切换完成后把光标移到章节开头。
        article.ScrollToCaret(); // 逐行说明｜将视图滚回正文顶部。
    } // 逐行说明｜结束 ShowChapter 方法代码块。

    void Append(string text, Font font, Color color) // 逐行说明｜按指定字体和颜色把一段内容追加到正文。
    { // 逐行说明｜开始 Append 方法代码块。
        article.Select(article.TextLength, 0); // 逐行说明｜把插入位置放在当前文本的末尾。
        article.SelectionFont = font; // 逐行说明｜设置接下来写入文本的字体。
        article.SelectionColor = color; // 逐行说明｜设置接下来写入文本的颜色。
        article.SelectedText = text; // 逐行说明｜把传入的段落插入光标位置。
    } // 逐行说明｜结束 Append 方法代码块。
} // 逐行说明｜结束类型代码块。
