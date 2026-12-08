namespace MotrivexStudio; // 逐行说明｜声明这些类型所在的命名空间，便于项目组织和引用。

enum EncoderPreset // 逐行说明｜定义上位机支持的每圈指令脉冲配置类型。
{ // 逐行说明｜开始当前结构代码块。
    Custom, // 逐行说明｜自定义模式使用用户填写的每电机圈指令脉冲数。
    Absolute17Bit, // 逐行说明｜17 位绝对值预设按每电机圈 131072 指令脉冲换算。
    Incremental2500Line // 逐行说明｜2500 线增量预设按四倍频的每圈 10000 脉冲换算。
} // 逐行说明｜结束当前结构代码块。

// 保存单个站点的 Node ID、编码器换算比例和运动限制。
sealed record WheelAxis(byte Node, string Name, uint PulsesPerTurn, decimal MaxRpm, int TravelLimit, decimal PositionRpm) // 逐行说明｜定义一台轴的站点号、名称、换算比例、限速、行程和定位速度。
{ // 逐行说明｜开始 WheelAxis 类型或构造器代码块。
    public EncoderPreset Encoder { get; init; } // 逐行说明｜用 init 属性在创建站点配置时保存编码器选项。

    // 按 RPM × 每圈指令脉冲数 ÷ 60 换算，驱动器接收有符号的每秒指令脉冲数。
    public int ToPulseRate(decimal rpm) // 逐行说明｜将界面输入的 RPM 换算成驱动器接收的脉冲每秒。
    { // 逐行说明｜开始 ToPulseRate 方法代码块。
        if (PulsesPerTurn == 0 || MaxRpm <= 0 || Math.Abs(rpm) > MaxRpm) // 逐行说明｜每圈脉冲、限速无效或目标越过限速时阻止换算。
            throw new InvalidOperationException($"站点 {Node}：请核对每圈脉冲数和 RPM 限速。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
        decimal rate = Math.Round(rpm * PulsesPerTurn / 60, MidpointRounding.AwayFromZero); // 逐行说明｜用十进制算出脉冲速率，再按最近的整数取整。
        if (rate < int.MinValue || rate > int.MaxValue) // 逐行说明｜确认换算结果可写入驱动器的有符号 32 位字段。
            throw new InvalidOperationException($"站点 {Node}：换算后的脉冲/秒超出驱动器目标速度范围。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
        return (int)rate; // 逐行说明｜返回已经取整并校验的脉冲速率。
    } // 逐行说明｜结束 ToPulseRate 方法代码块。

    // 速度反馈使用同一站点的每圈脉冲数反算。比例尚未配置时返回空值。
    public decimal? ToRpm(int pulseRate) => PulsesPerTurn == 0 ? null : (decimal)pulseRate * 60 / PulsesPerTurn; // 逐行说明｜按每圈脉冲反算 RPM，未配置换算比例时返回空。
} // 逐行说明｜结束 WheelAxis 类型或构造器代码块。

readonly record struct WheelSample(int Word, int Position, int Speed, double? Current); // 逐行说明｜封装一次轮询得到的状态字、实际位置、实际速度及可选电流。
sealed record WheelCommand(WheelAxis Axis, bool PositionMode, decimal Target); // 逐行说明｜保存用户这次选中的轴、模式和目标值。
sealed record WheelPlan(WheelCommand Command, int StartPosition, int PulseRate); // 逐行说明｜保存校验过的请求、初始坐标及换算后的脉冲速率。

sealed class WheelDrive(CanBus bus) // 逐行说明｜定义伺服控制层，所有对象读写都经由传入的 CAN 通道。
{ // 逐行说明｜开始类型代码块。
    // 只有本次使能会话已触发过定位，才检查上一次定位的完成位。
    readonly HashSet<byte> positionStarted = []; // 逐行说明｜记录本次使能期间已经触发过定位的 Node ID。
    // 6041h 是状态字，6064h 是实际位置，606Ch 是速度反馈。
    public WheelSample Sample(byte node, out string? currentIssue) // 逐行说明｜读取一台轴的运行反馈，电流错误通过额外参数返回。
    { // 逐行说明｜开始 Sample 方法代码块。
        bus.SelectNode(node); // 逐行说明｜把后续对象访问指向指定的 Node ID。
        int word = bus.ReadAs(0x6041, 2); // 逐行说明｜读取 6041h 状态字，用来识别故障、使能或目标状态。
        int position = bus.ReadAs(0x6064, 4); // 逐行说明｜从 6064h 读取驱动器反馈的绝对位置。
        int speed = bus.ReadAs(0x606C, 4); // 逐行说明｜从 606Ch 读取有符号速度反馈，单位为指令脉冲每秒。
        currentIssue = null; // 逐行说明｜先清除本次采样的电流异常信息。
        double? current; // 逐行说明｜准备一个可为空的电流值，用空值表示缺少反馈。
        try // 逐行说明｜开始需要处理异常或释放资源的操作。
        { // 逐行说明｜开始条件分支代码块。
            // 2005h:2Bh 是 U 相电流有效值，驱动器每个计数代表 0.1 A。
            var amperes = bus.Read(0x2005, 0x2B); // 逐行说明｜读取 PLD2W 的 U 相电流有效值对象 2005h:2Bh。
            if (amperes.Size != 2 || (short)amperes.Value < 0) // 逐行说明｜确认电流数据长度为两字节且读值有效。
                throw new IOException("相电流反馈格式异常"); // 逐行说明｜以 IOException 报告本行给出的具体错误，上层负责记录或处理。
            current = (short)amperes.Value / 10.0; // 逐行说明｜原始电流每计数为 0.1 A，除以 10 换算成安培。
        } // 逐行说明｜结束条件分支代码块。
        catch (Exception ex) when (ex is SdoAbortException or TimeoutException or IOException) // 逐行说明｜捕获该分支指定的异常，并按下面的代码处理。
        { // 逐行说明｜开始条件分支代码块。
            currentIssue = ex.Message; // 逐行说明｜保存电流读取失败的详细原因。
            current = null; // 逐行说明｜将这次缺少的电流反馈记为空，绘图时显示断点。
        } // 逐行说明｜结束条件分支代码块。
        return new(word, position, speed, current); // 逐行说明｜把本次采样的数据打包返回给主窗口。
    } // 逐行说明｜结束 Sample 方法代码块。

    // 读取实际状态并检查运动条件。通过后返回计划，供后续准备和触发阶段使用。
    public WheelPlan Prepare(WheelCommand command, bool owned) // 逐行说明｜在下发前确认配置、实际状态和目标范围。
    { // 逐行说明｜开始 Prepare 方法代码块。
        var axis = command.Axis; // 逐行说明｜提取这次请求的完整轴配置。
        bus.SelectNode(axis.Node); // 逐行说明｜把后续对象访问指向指定的 Node ID。
        int state = bus.ReadAs(0x6041, 2); // 逐行说明｜读取 6041h 状态字，用来识别故障、使能或目标状态。
        Check(state); // 逐行说明｜检查状态字的故障、限位和位置偏差位。
        int actualSpeed = bus.ReadAs(0x606C, 4); // 逐行说明｜从 606Ch 读取有符号速度反馈，单位为指令脉冲每秒。
        int actualPosition = bus.ReadAs(0x6064, 4); // 逐行说明｜从 6064h 读取驱动器反馈的绝对位置。
        int speed = axis.ToPulseRate(command.PositionMode ? axis.PositionRpm : command.Target); // 逐行说明｜位置模式换算站点的定位速度，速度模式换算目标 RPM。
        CheckTravel(axis, actualPosition); // 逐行说明｜验证读取到的实际位置处于该轴配置的行程内。
        int mode = command.PositionMode ? 1 : 3; // 逐行说明｜CiA 402 模式代码 1 对应位置，3 对应速度。
        // 用掩码保留运行状态位，0x27 表示运行已使能。
        bool enabled = (state & 0x6F) == 0x27; // 逐行说明｜利用状态位掩码判断该轴是否处于运行使能。
        if (enabled && (!owned || bus.ReadAs(0x6061, 1) != mode)) // 逐行说明｜已使能的节点须由本软件接管且当前模式一致。
            throw new InvalidOperationException($"站点 {axis.Node}：当前由其他控制器使能，或需要先停止再切换模式。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
        if (command.PositionMode && actualSpeed != 0) // 逐行说明｜定位时遇到非零反馈，进入连续停稳确认。
            actualPosition = ReadStablePosition(axis, actualPosition, enabled, actualSpeed); // 逐行说明｜用确认停稳时的新坐标更新定位起点。
        if (!command.PositionMode && !enabled && actualSpeed != 0) // 逐行说明｜速度模式下给未使能轴发指令前先确认其停稳。
            throw new InvalidOperationException($"站点 {axis.Node}：速度反馈 {axis.ToRpm(actualSpeed):0.###} RPM（{actualSpeed} 脉冲/秒），请确认轴停稳后重试。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
        if (command.PositionMode && enabled && positionStarted.Contains(axis.Node) && (state & 0x0400) == 0) // 逐行说明｜只有之前已触发定位的轴，才要求上次目标已到达。
            throw new InvalidOperationException($"站点 {axis.Node}：驱动器尚未报告上一次定位到达。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
        if (command.PositionMode) // 逐行说明｜接下来只处理位置模式特有的速度和终点条件。
        { // 逐行说明｜开始条件分支代码块。
            if (speed <= 0 || command.Target == 0) // 逐行说明｜定位必须使用正的定位速度及非零位移。
                throw new InvalidOperationException($"站点 {axis.Node}：请设置正的定位速度和非零位移。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
            _ = PositionEndpoint(command, actualPosition); // 逐行说明｜先执行终点计算以检查行程，校验成功后正式下发时再计算。
        } // 逐行说明｜结束条件分支代码块。
        return new(command, actualPosition, speed); // 逐行说明｜返回用于后续准备和触发的规划数据。
    } // 逐行说明｜结束 Prepare 方法代码块。

    public void CheckEnable(WheelAxis axis, bool positionMode, bool owned) // 逐行说明｜在手动使能前确认通信、所有权、位置及停稳情况。
    { // 逐行说明｜开始 CheckEnable 方法代码块。
        bus.SelectNode(axis.Node); // 逐行说明｜把后续对象访问指向指定的 Node ID。
        int state = bus.ReadAs(0x6041, 2); // 逐行说明｜读取 6041h 状态字，用来识别故障、使能或目标状态。
        Check(state); // 逐行说明｜检查状态字的故障、限位和位置偏差位。
        _ = axis.ToPulseRate(0); // 逐行说明｜用零速换算检查每圈脉冲配置和速度限值。
        int position = bus.ReadAs(0x6064, 4); // 逐行说明｜从 6064h 读取驱动器反馈的绝对位置。
        CheckTravel(axis, position); // 逐行说明｜验证读取到的实际位置处于该轴配置的行程内。
        if ((state & 0x6F) == 0x27 && (!owned || bus.ReadAs(0x6061, 1) != (positionMode ? 1 : 3))) // 逐行说明｜已经使能时，检查控制来源和选定模式。
            throw new InvalidOperationException($"站点 {axis.Node}：当前已使能，请核对控制来源，切换模式前先停稳。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
        int speed = bus.ReadAs(0x606C, 4); // 逐行说明｜从 606Ch 读取有符号速度反馈，单位为指令脉冲每秒。
        if (positionMode && speed != 0) // 逐行说明｜位置使能准备时若遇到非零速度，执行停稳复核。
            _ = ReadStablePosition(axis, position, (state & 0x6F) == 0x27, speed); // 逐行说明｜等待有限时间内连续确认零速，并校验位置变化。
        if (!positionMode && speed != 0) // 逐行说明｜速度模式单独使能时，轴必须已停稳。
            throw new InvalidOperationException($"站点 {axis.Node}：速度反馈为 {axis.ToRpm(speed):0.##} RPM，请确认电机停稳后重试。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
    } // 逐行说明｜结束 CheckEnable 方法代码块。

    static void CheckTravel(WheelAxis axis, int position) // 逐行说明｜检查软件配置的允许位置区间。
    { // 逐行说明｜开始 CheckTravel 方法代码块。
        if (axis.TravelLimit <= 0) // 逐行说明｜位置绝对上限需要设置成正数。
            throw new InvalidOperationException($"站点 {axis.Node}：位置绝对上限未配置或为 0，当前坐标 {position} 脉冲。请按设备的实际行程配置。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
        if (Math.Abs((long)position) > axis.TravelLimit) // 逐行说明｜把位置转为 long 再取绝对值，检查正反向行程。
            throw new InvalidOperationException($"站点 {axis.Node}：当前坐标 {position} 脉冲，超出允许范围 ±{axis.TravelLimit} 脉冲。请核对机械行程与驱动器坐标零点。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
    } // 逐行说明｜结束 CheckTravel 方法代码块。

    // 按 0x06、0x07、0x0F 推进尚未使能的轴，每一步都用状态字确认。
    public void Enable(byte node, bool positionMode, Action? beforeWrite = null) // 逐行说明｜使驱动器进入选定模式的运行使能状态。
    { // 逐行说明｜开始 Enable 方法代码块。
        bus.SelectNode(node); // 逐行说明｜把后续对象访问指向指定的 Node ID。
        int state = bus.ReadAs(0x6041, 2); // 逐行说明｜读取 6041h 状态字，用来识别故障、使能或目标状态。
        Check(state); // 逐行说明｜检查状态字的故障、限位和位置偏差位。
        if ((state & 0x6F) != 0x27) // 逐行说明｜只有尚未运行使能时才执行状态转换序列。
        { // 逐行说明｜开始条件分支代码块。
            beforeWrite?.Invoke(); // 逐行说明｜开始写入前，通知调用者当前批次已经进入下发阶段。
            positionStarted.Remove(node); // 逐行说明｜重新使能时重置该站点以前的定位记录。
            bus.Write(0x6040, 2, 6); // 逐行说明｜写控制字 0x0006，请求进入准备状态。
            Wait(0x6F, 0x21); // 逐行说明｜轮询状态字，等驱动器报告准备状态。
            bus.Write(0x6060, 1, positionMode ? 1 : 3); // 逐行说明｜写 6060h 选择位置或速度模式。
            bus.Write(0x6040, 2, 7); // 逐行说明｜写控制字 0x0007，进入接通状态。
            Wait(0x6F, 0x23); // 逐行说明｜等驱动器确认接通状态。
            if (!positionMode) bus.Write(0x60FF, 4, 0); // 逐行说明｜速度模式先写零速目标，再进入使能。
            bus.Write(0x6040, 2, 15); // 逐行说明｜写 0x000F，请求运行使能。
            Wait(0x6F, 0x27); // 逐行说明｜等待状态字确认运行使能。
        } // 逐行说明｜结束条件分支代码块。
        if (bus.ReadAs(0x6061, 1) != (positionMode ? 1 : 3)) // 逐行说明｜用模式显示对象确认驱动器实际切入所选模式。
            throw new IOException($"站点 {node} 未确认已选模式。"); // 逐行说明｜以 IOException 报告本行给出的具体错误，上层负责记录或处理。
    } // 逐行说明｜结束 Enable 方法代码块。

    public void Stage(WheelPlan plan, Action? beforeWrite = null) // 逐行说明｜准备轴和本次目标，位置模式在该阶段写目标参数。
    { // 逐行说明｜开始 Stage 方法代码块。
        var cmd = plan.Command; // 逐行说明｜从计划取回原始站点、模式和目标输入。
        Enable(cmd.Axis.Node, cmd.PositionMode, beforeWrite); // 逐行说明｜先确认该节点已经按本次模式使能。
        if (!cmd.PositionMode) // 逐行说明｜速度模式无需预写定位参数。
        { // 逐行说明｜开始条件分支代码块。
            beforeWrite?.Invoke(); // 逐行说明｜开始写入前，通知调用者当前批次已经进入下发阶段。
            return; // 逐行说明｜结束当前方法，将执行权返回给调用者。
        } // 逐行说明｜结束条件分支代码块。

        // 在已使能的轴上先完成定位校验，再写控制字或目标值。
        int origin = ReadStablePosition(cmd.Axis, plan.StartPosition, expectedEnabled: true); // 逐行说明｜定位前用最新稳定采样作为实际起点。
        int target = PositionEndpoint(cmd, origin); // 逐行说明｜用停稳坐标加位移，得到经过行程校验的绝对终点。
        beforeWrite?.Invoke(); // 逐行说明｜开始写入前，通知调用者当前批次已经进入下发阶段。
        bus.Write(0x6040, 2, 0x2F); // 逐行说明｜把新目标触发位清零，准备下一次触发。
        Wait(0x1000, 0); // 逐行说明｜等待状态字的目标接收确认位回到零。
        // 用停稳后的最新坐标计算终点，再写入定位速度和已校验的终点。
        bus.Write(0x6081, 4, plan.PulseRate); // 逐行说明｜写入定位运行速度，单位为每秒指令脉冲。
        bus.Write(0x607A, 4, target); // 逐行说明｜写入本次定位的绝对终点。
    } // 逐行说明｜结束 Stage 方法代码块。

    static int PositionEndpoint(WheelCommand command, int origin) // 逐行说明｜计算并校验目标终点，返回驱动器可用的整数坐标。
    { // 逐行说明｜开始 PositionEndpoint 方法代码块。
        var axis = command.Axis; // 逐行说明｜提取这次请求的完整轴配置。
        long target = (long)origin + (long)command.Target; // 逐行说明｜用 64 位整数相加，避免当前位置加大位移时溢出。
        if (Math.Abs(target) > axis.TravelLimit) // 逐行说明｜确认新终点仍在软件允许的正反向范围内。
            throw new InvalidOperationException($"站点 {axis.Node}：当前 {origin} 脉冲 + 位移 {command.Target} 脉冲 = 终点 {target} 脉冲，超出允许范围 ±{axis.TravelLimit} 脉冲。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
        return (int)target; // 逐行说明｜行程已校验后，将终点转换为驱动器需要的整数格式。
    } // 逐行说明｜结束 PositionEndpoint 方法代码块。

    int ReadStablePosition(WheelAxis axis, int startPosition, bool expectedEnabled, int observedSpeed = 0) // 逐行说明｜确认停稳后返回最新位置，并检查使能与软件行程。
    { // 逐行说明｜开始 ReadStablePosition 方法代码块。
        // 等待有限时间内连续 3 次零速，任何一次非零反馈都会重新开始计数。
        // 位置波动仍限定在约 0.05° 电机轴角度，至少 2 个指令脉冲。
        long tolerance = Math.Max(2, ((long)axis.PulsesPerTurn + 7199) / 7200); // 逐行说明｜计算允许的位置变化幅度，约为 0.05° 电机轴角度且至少 2 脉冲。
        int min = startPosition; // 逐行说明｜将初始坐标作为目前观察到的最小位置。
        int max = startPosition; // 逐行说明｜将初始坐标作为目前观察到的最大位置。
        int consecutiveZero = 0; // 逐行说明｜初始化连续读到零速的次数。
        var elapsed = System.Diagnostics.Stopwatch.StartNew(); // 逐行说明｜启动计时器，用于限制当前等待的最长时间。
        while (elapsed.ElapsedMilliseconds < 500) // 逐行说明｜在约 500 毫秒的确认窗口内不断复核反馈。
        { // 逐行说明｜开始循环代码块。
            int state = bus.ReadAs(0x6041, 2); // 逐行说明｜读取 6041h 状态字，用来识别故障、使能或目标状态。
            Check(state); // 逐行说明｜检查状态字的故障、限位和位置偏差位。
            if (((state & 0x6F) == 0x27) != expectedEnabled) // 逐行说明｜确认轴在等待停稳时没有改变使能状态。
                throw new IOException($"站点 {axis.Node}：确认停稳期间使能状态发生变化，状态字 0x{state:X4}。"); // 逐行说明｜以 IOException 报告本行给出的具体错误，上层负责记录或处理。

            int speed = bus.ReadAs(0x606C, 4); // 逐行说明｜从 606Ch 读取有符号速度反馈，单位为指令脉冲每秒。
            int position = bus.ReadAs(0x6064, 4); // 逐行说明｜从 6064h 读取驱动器反馈的绝对位置。
            if (Math.Abs((long)position) > axis.TravelLimit) // 逐行说明｜把位置转为 long 再取绝对值，检查正反向行程。
                throw new IOException($"站点 {axis.Node}：确认停稳期间坐标 {position} 脉冲超出允许范围 ±{axis.TravelLimit} 脉冲。"); // 逐行说明｜以 IOException 报告本行给出的具体错误，上层负责记录或处理。
            min = Math.Min(min, position); // 逐行说明｜把当前读数纳入位置变化范围的下端。
            max = Math.Max(max, position); // 逐行说明｜把当前读数纳入位置变化范围的上端。
            if ((long)max - min > tolerance) // 逐行说明｜位置变化跨度超过允许值时阻止定位。
                throw new IOException($"站点 {axis.Node}：定位准备期间位置从 {min} 到 {max} 脉冲，波动超过 {tolerance} 脉冲，请确认停稳后重试。"); // 逐行说明｜以 IOException 报告本行给出的具体错误，上层负责记录或处理。

            if (speed == 0) // 逐行说明｜只有这次原始读数为零才累加连续次数。
            { // 逐行说明｜开始条件分支代码块。
                if (++consecutiveZero == 3) return position; // 逐行说明｜连续三个零速样本并且位置条件通过后，返回最新位置。
            } // 逐行说明｜结束条件分支代码块。
            else // 逐行说明｜前面的条件未满足时，执行备用分支。
            { // 逐行说明｜开始条件分支代码块。
                observedSpeed = speed; // 逐行说明｜记录最新的非零速度，超时后用于诊断。
                consecutiveZero = 0; // 逐行说明｜任何一次非零样本都会重新开始连续零速计数。
            } // 逐行说明｜结束条件分支代码块。
            Thread.Sleep(25); // 逐行说明｜间隔 25 ms 再采下一组反馈。
        } // 逐行说明｜结束循环代码块。
        throw new InvalidOperationException($"站点 {axis.Node}：500 ms 内未连续确认零速，最近一次非零速度为 {observedSpeed} 脉冲/秒。请确认停稳后重试。"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
    } // 逐行说明｜结束 ReadStablePosition 方法代码块。

    // 速度模式提交 60FFh 的目标速度，位置模式通过 6040h 的新目标位触发定位。
    public void Trigger(WheelPlan plan) // 逐行说明｜向速度模式提交目标，或为位置模式置位新目标触发位。
    { // 逐行说明｜开始 Trigger 方法代码块。
        bus.SelectNode(plan.Command.Axis.Node); // 逐行说明｜把后续对象访问指向指定的 Node ID。
        if (!plan.Command.PositionMode) bus.Write(0x60FF, 4, plan.PulseRate); // 逐行说明｜速度模式直接写 60FFh 的目标脉冲速率。
        else // 逐行说明｜前面的条件未满足时，执行备用分支。
        { // 逐行说明｜开始条件分支代码块。
            positionStarted.Add(plan.Command.Axis.Node); // 逐行说明｜记录此站点已发出定位触发，后续要求确认目标到达。
            bus.Write(0x6040, 2, 0x3F); // 逐行说明｜将新目标触发位置 1，让驱动器接收目标位置。
        } // 逐行说明｜结束条件分支代码块。
    } // 逐行说明｜结束 Trigger 方法代码块。

    // 位置模式等待驱动器应答新目标，再清除触发位，完成这次目标接收握手。
    public void Confirm(WheelPlan plan) // 逐行说明｜在位置模式下完成驱动器接收目标后的握手。
    { // 逐行说明｜开始 Confirm 方法代码块。
        if (!plan.Command.PositionMode) return; // 逐行说明｜速度写入已有 SDO 应答，此处只处理位置握手。
        bus.SelectNode(plan.Command.Axis.Node); // 逐行说明｜把后续对象访问指向指定的 Node ID。
        Wait(0x1000, 0x1000); // 逐行说明｜等待驱动器将目标接收应答位置 1。
        bus.Write(0x6040, 2, 0x2F); // 逐行说明｜把新目标触发位清零，准备下一次触发。
        Wait(0x1000, 0); // 逐行说明｜等待状态字的目标接收确认位回到零。
    } // 逐行说明｜结束 Confirm 方法代码块。

    public int FaultCode(byte node) // 逐行说明｜读取指定节点的当前故障码。
    { // 逐行说明｜开始 FaultCode 方法代码块。
        bus.SelectNode(node); // 逐行说明｜把后续对象访问指向指定的 Node ID。
        return bus.ReadAs(0x603F, 2); // 逐行说明｜读驱动器错误码对象 603Fh。
    } // 逐行说明｜结束 FaultCode 方法代码块。

    // 先检查故障位，再通过控制字的一次故障复位脉冲清除。
    public void ResetFault(byte node) // 逐行说明｜向指定节点发送故障复位脉冲，随后重新检查故障位。
    { // 逐行说明｜开始 ResetFault 方法代码块。
        bus.SelectNode(node); // 逐行说明｜把后续对象访问指向指定的 Node ID。
        if ((bus.ReadAs(0x6041, 2) & 8) == 0) return; // 逐行说明｜无故障标志时直接结束。
        bus.Write(0x6040, 2, 0); // 逐行说明｜清零控制字，构成故障复位脉冲的起点或收尾。
        bus.Write(0x6040, 2, 0x80); // 逐行说明｜将故障复位位置 1 触发复位。
        bus.Write(0x6040, 2, 0); // 逐行说明｜清零控制字，构成故障复位脉冲的起点或收尾。
        if ((bus.ReadAs(0x6041, 2) & 8) != 0) // 逐行说明｜复位后再次检查驱动器是否仍有故障标志。
            throw new IOException($"站点 {node} 仍报告故障。"); // 逐行说明｜以 IOException 报告本行给出的具体错误，上层负责记录或处理。
    } // 逐行说明｜结束 ResetFault 方法代码块。

    void Wait(int mask, int expected) // 逐行说明｜用掩码从状态字中取对应位，等待它变成指定的预期值。
    { // 逐行说明｜开始 Wait 方法代码块。
        for (int i = 0; i < 20; i++) // 逐行说明｜最多轮询 20 次等待状态变化，防止等待无限延长。
        { // 逐行说明｜开始循环代码块。
            int word = bus.ReadAs(0x6041, 2); // 逐行说明｜读取 6041h 状态字，用来识别故障、使能或目标状态。
            Check(word); // 逐行说明｜读状态期间发现故障、限位或位置偏差时立即中止。
            if ((word & mask) == expected) return; // 逐行说明｜掩码后的状态匹配预期时结束等待。
            Thread.Sleep(12); // 逐行说明｜隔 12 ms 再尝试读取驱动器状态。
        } // 逐行说明｜结束循环代码块。
        throw new IOException("伺服状态转换超时。"); // 逐行说明｜以 IOException 报告本行给出的具体错误，上层负责记录或处理。
    } // 逐行说明｜结束 Wait 方法代码块。
    // 掩码 0x2808 提取状态字中的故障位、限位位和位置偏差位。
    static void Check(int word) // 逐行说明｜集中识别状态字中的故障、行程限位和位置偏差。
    { // 逐行说明｜开始 Check 方法代码块。
        if ((word & 0x2808) != 0) throw new IOException($"故障、限位或位置偏差，状态字 0x{word:X4}。"); // 逐行说明｜掩码检查第 3、11、13 位，任一有效时报告保护性异常。
    } // 逐行说明｜结束 Check 方法代码块。
} // 逐行说明｜结束类型代码块。
