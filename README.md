# MOTRIVEX Studio

**Precision in Motion.**

MOTRIVEX Studio 是面向伺服调试与运行监测的 Windows WinForms 软件。工作台提供站点配置、速度和位置控制、电流趋势及事件日志。左侧的「噪声监测与记录」打开已有的 SM8765B 采集和电流、噪声 CSV 导出功能。

## 编译与启动

1. 在装有 .NET 10 SDK 和「.NET 桌面开发」工作负载的 Visual Studio 中打开 MOTRIVEXStudio.slnx，按 F5。
2. 已发布的 Windows x86 自包含版本位于 artifacts/publish。运行 MOTRIVEX Studio.exe 时，保留发布目录中的全部文件。
3. 连接 USB-CAN-II 前，根据适配器型号安装厂商驱动，并将有权使用的 32 位 ControlCAN.dll 及厂商要求的随附组件放在个人版 EXE 同一目录。通过源码调试时，也可以将独立取得的 DLL 放入 MotrivexStudio 项目目录，由 MSBuild 复制到调试输出。

在仓库根目录运行以下命令可重新编译和发布。

    dotnet build MOTRIVEXStudio.slnx -c Release
    dotnet publish MotrivexStudio/MotrivexStudio.csproj -c Release -r win-x86 --self-contained true -o artifacts/publish

个人版配置位于 %LOCALAPPDATA%\MOTRIVEXStudio\wheel-stations.json。CSV 默认目录是当前 Windows 用户的「文档」目录下的 MOTRIVEXStudio\测试记录。首次启动的站点 1 从内置配置读取，运动许可默认关闭。

## 源码分工

- WheelWorkbench.cs 负责现有调试流程。WheelWorkbench.Layout.cs、StudioTheme.cs 和 BrandForm.cs 负责界面与品牌。
- CanBus.cs 和 WheelDrive.cs 分别负责 USB-CAN／CANopen SDO、伺服使能与运动控制。
- CurrentTrend.cs 绘制带时间戳的实时曲线。NoiseModbus.cs、NoiseSensor.cs 和 NoiseMonitorForm.cs 负责 SM8765B 读数和监测界面。
- TestClock.cs、TestRecorder.cs 为电流和噪声提供统一时间基准与 CSV 记录。后续传感器可以各自实现采集，并接入相同的时间和记录接口。

## 迁移范围

已迁移本项目对话中编写的通用 WinForms 调试、CANopen SDO、数据采集及说明书代码，以及用户提供的 MOTRIVEX 图像。公司标识、原配置及导出数据、内部资料、厂商文档与第三方 DLL、公司工程的 Visual Studio 工作区文件均未迁移。厂商组件的个人使用和分发范围需由持有人确认。

现有通信实现包含 SDO 读写及紧急报文、节点重启通知处理。PDO 数据链路、逐帧原始 CAN 报文日志、自动化老化调度、振动监测、多设备同步、自动报告和历史数据分析仍待开发。SM8765B 已有监测功能，只在倍率经现场确认后显示有效分贝并用于阈值提示。
