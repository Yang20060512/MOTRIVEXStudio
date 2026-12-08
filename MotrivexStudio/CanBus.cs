using System.Diagnostics; // 逐行说明｜引入诊断命名空间，供 Stopwatch 测量等待时间。
using System.Runtime.InteropServices; // 逐行说明｜引入原生函数和结构体封送所需类型。
using System.Buffers.Binary; // 逐行说明｜引入小端读写工具，供 CANopen 报文字节转换。

namespace MotrivexStudio; // 逐行说明｜声明这些类型所在的命名空间，便于项目组织和引用。

sealed class CanBus(uint device, uint channel, byte node) : IDisposable // 逐行说明｜定义 USB-CAN 通信对象，构造参数指定设备、通道及初始站点。
{ // 逐行说明｜开始类型代码块。
    const uint Type = 4; // USB-CAN-II // 逐行说明｜厂商设备类型 4 对应本项目使用的 USB-CAN-II。
    bool opened; // 逐行说明｜记录设备已打开，关闭时据此判断是否需要释放。
    [StructLayout(LayoutKind.Sequential)] // 逐行说明｜指定字段按声明顺序排列，以匹配厂商 DLL 的内存布局。
    struct Config { public uint Code, Mask, Reserved; public byte Filter, Timing0, Timing1, Mode; } // 逐行说明｜定义传给厂商初始化函数的接收过滤、波特率和通道模式字段。
    [StructLayout(LayoutKind.Sequential)] // 逐行说明｜指定字段按声明顺序排列，以匹配厂商 DLL 的内存布局。
    // CAN 帧按厂商 DLL 的原生布局封送，Data 保存最多 8 个数据字节。
    struct Frame // 逐行说明｜定义厂商收发函数使用的 CAN 帧结构。
    { // 逐行说明｜开始类型代码块。
        public uint Id, Timestamp; // 逐行说明｜保存 CAN 帧标识符与适配器时间戳。
        public byte TimeFlag, SendType, Remote, Extended, Length; // 逐行说明｜保存时间戳有效标志、发送类型、远程帧和扩展帧标志及数据长度。
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] Data; // 逐行说明｜按固定 8 字节数组传送 CAN 数据区。
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)] public byte[] Reserved; // 逐行说明｜保留厂商规定的三个对齐／保留字节。
    } // 逐行说明｜结束类型代码块。
    // 通过 P/Invoke 调用 32 位 ControlCAN.dll，函数参数与厂商接口对应。
    [DllImport("ControlCAN.dll", CallingConvention = CallingConvention.StdCall)] static extern uint VCI_OpenDevice(uint type, uint index, uint reserved); // 逐行说明｜声明 ControlCAN.dll 的接口，用于打开指定型号和编号的 USB-CAN 设备。
    [DllImport("ControlCAN.dll", CallingConvention = CallingConvention.StdCall)] static extern uint VCI_CloseDevice(uint type, uint index); // 逐行说明｜声明 ControlCAN.dll 的接口，用于关闭指定 USB-CAN 设备。
    [DllImport("ControlCAN.dll", CallingConvention = CallingConvention.StdCall)] static extern uint VCI_InitCAN(uint type, uint index, uint channel, ref Config config); // 逐行说明｜声明 ControlCAN.dll 的接口，用于设置指定 CAN 通道的接收过滤和位定时。
    [DllImport("ControlCAN.dll", CallingConvention = CallingConvention.StdCall)] static extern uint VCI_StartCAN(uint type, uint index, uint channel); // 逐行说明｜声明 ControlCAN.dll 的接口，用于启动选定 CAN 通道。
    [DllImport("ControlCAN.dll", CallingConvention = CallingConvention.StdCall)] static extern uint VCI_Transmit(uint type, uint index, uint channel, ref Frame frame, uint count); // 逐行说明｜声明 ControlCAN.dll 的接口，用于向通道提交待发送的 CAN 帧。
    [DllImport("ControlCAN.dll", CallingConvention = CallingConvention.StdCall)] static extern uint VCI_Receive(uint type, uint index, uint channel, out Frame frame, uint count, int wait); // 逐行说明｜声明 ControlCAN.dll 的接口，用于从通道接收 CAN 帧。

    readonly HashSet<byte> blockedNodes = []; // 逐行说明｜记录写入结果不确定的节点，重连前挡住其普通写入。
    public Action<byte, string>? NodeFault; // 逐行说明｜由上层注册的事件回调，用于接收紧急报文及重启通知。
    public Func<bool>? Cancel; // 逐行说明｜由调用方提供取消条件，使通信等待能响应停机请求。
    public int TimeoutMs { get; set; } = 350; // 逐行说明｜指定 SDO 等待回复的毫秒数，可由上层调整。
    public void SelectNode(byte target) => node = target; // 逐行说明｜替换下一次读写要使用的目标 Node ID。

    // 依次打开设备、配置所选 CAN 通道和波特率，再启动通道收发。
    public void Open(int bitrate) // 逐行说明｜按所选波特率打开、初始化并启动 CAN 通道。
    { // 逐行说明｜开始 Open 方法代码块。
        Require(VCI_OpenDevice(Type, device, 0), "打开设备"); // 逐行说明｜调用原生函数打开指定设备，检查其返回值。
        opened = true; // 逐行说明｜设备打开成功后登记状态。
        try // 逐行说明｜开始需要处理异常或释放资源的操作。
        { // 逐行说明｜开始条件分支代码块。
            var config = new Config { Mask = uint.MaxValue, Filter = 1, Timing0 = (byte)(bitrate == 250 ? 1 : 0), // 逐行说明｜构造适配器配置，并按波特率选择第一定时寄存器值。
                Timing1 = (byte)(bitrate == 1000 ? 0x14 : 0x1C) }; // 逐行说明｜按波特率填第二定时寄存器，其余未赋值字段保持默认。
            Require(VCI_InitCAN(Type, device, channel, ref config), "初始化通道"); // 逐行说明｜把接收过滤和波特率参数交给厂商接口。
            Require(VCI_StartCAN(Type, device, channel), "启动通道"); // 逐行说明｜开始接收与发送 CAN 帧。
        } // 逐行说明｜结束条件分支代码块。
        catch { Dispose(); throw; } // 逐行说明｜打开设备后的初始化失败时释放设备，再把错误抛给上层。
    } // 逐行说明｜结束 Open 方法代码块。

    static void Require(uint result, string action) // 逐行说明｜统一检测厂商 API 调用的返回值。
    { // 逐行说明｜开始 Require 方法代码块。
        if (result != 1) throw new IOException($"USB-CAN {action}失败，返回 0x{result:X8}"); // 逐行说明｜返回值不是 1 时生成含操作名称与原始状态码的异常。
    } // 逐行说明｜结束 Require 方法代码块。

    bool Receive(out Frame frame, int wait) // 逐行说明｜取一帧标准数据并检查驱动器事件。
    { // 逐行说明｜开始 Receive 方法代码块。
        uint result = VCI_Receive(Type, device, channel, out frame, 1, wait); // 逐行说明｜从选定通道最多读取一帧，把数据通过 out 写到 frame。
        if (result == uint.MaxValue) throw new IOException("USB-CAN 接收失败"); // 逐行说明｜将厂商接口报告的接收错误转换成 IOException。
        if (result == 0 || frame.Remote != 0 || frame.Extended != 0) return false; // 逐行说明｜无数据或收到远程帧、扩展帧时，本次没有可用的标准数据帧。
        // 识别站点的 EMCY 紧急报文和随后检查的节点启动报文，交给上层决定如何处理。
        if (frame.Id is > 0x80 and <= 0xFF && frame.Length == 8) // 逐行说明｜按 CAN ID 和数据长度判断该帧是否为 EMCY 紧急报文。
        { // 逐行说明｜开始条件分支代码块。
            ushort code = BinaryPrimitives.ReadUInt16LittleEndian(frame.Data); // 逐行说明｜按低字节在前读取两字节紧急码。
            byte source = (byte)(frame.Id - 0x80); // 逐行说明｜从紧急报文 CAN ID 中减去基址，取得站点编号。
            if (code != 0) // 逐行说明｜只有非零紧急码才通知上层处理。
            { // 逐行说明｜开始条件分支代码块。
                NodeFault?.Invoke(source, $"EMCY 0x{code:X4}，错误寄存器 0x{frame.Data[2]:X2}"); // 逐行说明｜带上站点号、紧急码及错误寄存器值通知上层。
            } // 逐行说明｜结束条件分支代码块。
        } // 逐行说明｜结束条件分支代码块。
        if (frame.Id is > 0x700 and <= 0x77F && frame.Length == 1 && frame.Data[0] == 0) // 逐行说明｜根据心跳 ID 区间和数据 0 判断节点启动报文。
        { // 逐行说明｜开始条件分支代码块。
            NodeFault?.Invoke((byte)(frame.Id - 0x700), "节点已重启"); // 逐行说明｜从启动报文 ID 解出站点号并报告重启。
        } // 逐行说明｜结束条件分支代码块。
        return true; // 逐行说明｜返回这一行计算的结果，结束当前方法。
    } // 逐行说明｜结束 Receive 方法代码块。

    void Send(uint id, byte[] data, byte length) // 逐行说明｜组装并发送一帧 CAN 数据。
    { // 逐行说明｜开始 Send 方法代码块。
        var frame = new Frame { Id = id, Length = length, Data = data, Reserved = new byte[3] }; // 逐行说明｜填入 CAN ID、长度、数据及保留字段。
        Require(VCI_Transmit(Type, device, channel, ref frame, 1), "发送"); // 逐行说明｜发送一帧报文并检查是否成功提交。
    } // 逐行说明｜结束 Send 方法代码块。

    // 直接发出 SDO 下载帧，请求把控制字 6040h 写成 0x0002。停稳由随后轮询确认。
    public void SendQuickStop(byte target) // 逐行说明｜为指定站点发送快停控制字。
        => Send(0x600u + target, [0x2B, 0x40, 0x60, 0, 2, 0, 0, 0], 8); // 逐行说明｜经 SDO 下载把 6040h 的值写成 0x0002，目标为该 Node ID。

    // 构造一次 SDO 读或写请求，并按站点、对象索引和子索引匹配回复。
    (int Value, int Size) Exchange(ushort index, byte sub, int size, int value) // 逐行说明｜执行一轮 SDO 请求和回复，并返回原始数据及有效字节数。
    { // 逐行说明｜开始 Exchange 方法代码块。
        // 曾有写入超时或取消时，结果可能未知。重连前该站点的普通写入会被挡住。
        if (size != 0 && blockedNodes.Contains(node)) throw new IOException($"站点 {node} SDO 写入结果不确定，请断开后重连。"); // 逐行说明｜对上一条写入结果未知的站点，先要求重新连接。
        if (Cancel?.Invoke() == true) throw new OperationCanceledException(); // 逐行说明｜发现上层请求取消时，结束当前发送或接收流程。
        for (int i = 0; i < 64 && Receive(out _, 0); i++) { } // 逐行说明｜最多试读 64 帧以处理积压数据，再开始新请求。
        if (Cancel?.Invoke() == true) throw new OperationCanceledException(); // 逐行说明｜发现上层请求取消时，结束当前发送或接收流程。
        byte[] data = new byte[8]; // 逐行说明｜为标准 SDO 帧分配 8 字节数据区。
        // 0x40 是读请求。写请求的命令字含有效字节数。对象索引和数据使用小端字节序。
        data[0] = size == 0 ? (byte)0x40 : (byte)(0x23 | ((4 - size) << 2)); // 逐行说明｜读请求用 0x40，写请求的命令字包含有效数据长度。
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(1), index); // 逐行说明｜按小端顺序把对象索引写入第 1、2 字节。
        data[3] = sub; // 逐行说明｜第 3 字节保存对象的子索引。
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), value); // 逐行说明｜从第 4 字节开始填写小端的原始数值。
        // 请求 CAN ID 为 0x600 + Node ID，回复 CAN ID 为 0x580 + Node ID。
        Send(0x600u + node, data, 8); // 逐行说明｜向该 Node ID 的 SDO 请求地址发送报文。
        var elapsed = Stopwatch.StartNew(); // 逐行说明｜启动计时器，用于限制当前等待的最长时间。
        while (elapsed.ElapsedMilliseconds < TimeoutMs) // 逐行说明｜在配置的 SDO 超时期限内持续等待匹配回复。
        { // 逐行说明｜开始循环代码块。
            if (Cancel?.Invoke() == true) // 逐行说明｜发现上层请求取消时，结束当前发送或接收流程。
            { // 逐行说明｜开始条件分支代码块。
                if (size != 0) blockedNodes.Add(node); // 逐行说明｜普通写入取消或超时后，标记其结果未知。
                throw new OperationCanceledException(); // 逐行说明｜以 OperationCanceledException 报告本行给出的具体错误，上层负责记录或处理。
            } // 逐行说明｜结束条件分支代码块。
            if (!Receive(out var reply, 8) || reply.Id != 0x580u + node || reply.Length != 8) continue; // 逐行说明｜只接收来自当前节点 SDO 回复地址的 8 字节帧，其他帧跳过。
            var bytes = reply.Data; // 逐行说明｜取得回复帧的有效数据区。
            if (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(1)) != index || bytes[3] != sub) continue; // 逐行说明｜对象索引或子索引与请求不符时，继续找正确回复。
            int raw = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)); // 逐行说明｜从回复第 4 字节起读取原始 32 位数值。
            // 0x80 携带驱动器的中止码，0x60 是写入确认。读回复需解码出有效数据长度。
            if (bytes[0] == 0x80) throw new SdoAbortException(index, sub, unchecked((uint)raw)); // 逐行说明｜SDO 中止帧转换成含索引、子索引和中止码的异常。
            if (size != 0 && bytes[0] == 0x60) return (0, 0); // 逐行说明｜收到写入确认时直接返回，写操作无数据要读取。
            if (size == 0 && (bytes[0] & 0xF3) == 0x43) // 逐行说明｜检查读回复是否属于支持的快速传输格式。
                return (raw, 4 - ((bytes[0] >> 2) & 3)); // 逐行说明｜按命令字里的空余字节数计算真实数据长度。
            throw new InvalidOperationException($"SDO {index:X4}:{sub:X2} 返回不支持的命令 0x{bytes[0]:X2}"); // 逐行说明｜以 InvalidOperationException 报告本行给出的具体错误，上层负责记录或处理。
        } // 逐行说明｜结束循环代码块。
        if (size != 0) blockedNodes.Add(node); // 逐行说明｜普通写入取消或超时后，标记其结果未知。
        throw new TimeoutException($"SDO {index:X4}:{sub:X2} 超时"); // 逐行说明｜以 TimeoutException 报告本行给出的具体错误，上层负责记录或处理。
    } // 逐行说明｜结束 Exchange 方法代码块。

    public (int Value, int Size) Read(ushort index, byte sub = 0) => Exchange(index, sub, 0, 0); // 逐行说明｜发起指定对象的 SDO 读取，省略子索引时默认 0。
    public int ReadAs(ushort index, int size) // 逐行说明｜读取对象并校验它返回的字节数。
    { // 逐行说明｜开始 ReadAs 方法代码块。
        var result = Read(index); // 逐行说明｜执行读请求，取得值和实际长度。
        if (result.Size != size) throw new IOException($"对象 {index:X4} 数据长度异常"); // 逐行说明｜返回长度与对象预期不一致时报告异常。
        return size switch { 1 => (sbyte)result.Value, 2 => (ushort)result.Value, _ => result.Value }; // 逐行说明｜按对象字节数解释回复，1 字节转有符号、2 字节保留无符号值。
    } // 逐行说明｜结束 ReadAs 方法代码块。
    public void Write(ushort index, int size, int value, byte sub = 0) // 逐行说明｜写入指定索引和子索引，size 指实际写入字节数。
        => Exchange(index, sub, size, value); // 逐行说明｜复用 SDO 请求处理并检查写入确认。

    public void Dispose() // 逐行说明｜关闭厂商设备并释放连接。
    { // 逐行说明｜开始 Dispose 方法代码块。
        if (!opened) return; // 逐行说明｜未成功打开过或已经关闭时直接返回。
        opened = false; // 逐行说明｜清除打开标志，防止重复关闭设备。
        Require(VCI_CloseDevice(Type, device), "关闭设备"); // 逐行说明｜调用厂商函数释放 USB-CAN 设备。
    } // 逐行说明｜结束 Dispose 方法代码块。
} // 逐行说明｜结束类型代码块。


sealed class SdoAbortException(ushort index, byte sub, uint code) // 逐行说明｜定义专用异常，保留设备返回的 SDO 中止码。
    : InvalidOperationException($"SDO {index:X4}:{sub:X2} 中止 0x{code:X8}") // 逐行说明｜继承操作异常，并用对象地址与中止码组成提示。
{ // 逐行说明｜开始 InvalidOperationException 方法代码块。
    public uint Code { get; } = code; // 逐行说明｜公开原始中止码，供日志或诊断使用。
} // 逐行说明｜结束 InvalidOperationException 方法代码块。
