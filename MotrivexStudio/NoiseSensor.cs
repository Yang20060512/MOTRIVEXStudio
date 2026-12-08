using System.Diagnostics;
using System.IO.Ports;

namespace MotrivexStudio;

sealed record NoiseSettings(string Port, int BaudRate, byte Address, decimal Divisor, bool ScaleConfirmed,
    int PeriodMs, decimal AlarmThreshold);

readonly record struct NoiseReading(TestStamp Time, ushort? Raw, decimal? Decibels, bool Valid, string Status)
{
    public bool HasResponse => Raw.HasValue;

    public static NoiseReading Convert(NoiseSettings settings, ushort raw)
    {
        var time = TestClock.Now();
        if (!settings.ScaleConfirmed)
            return new(time, raw, null, false, "倍率未确认 · 仅原始值");

        decimal db = raw / settings.Divisor;
        return db is >= 30 and <= 130
            ? new(time, raw, db, true, "有效")
            : new(time, raw, db, false, "换算值超出 30～130 dB");
    }
}

static class NoiseSensor
{
    public static string[] GetPorts() => SerialPort.GetPortNames().Order(StringComparer.OrdinalIgnoreCase).ToArray();

    public static Task CollectAsync(NoiseSettings settings, IProgress<NoiseReading> progress, CancellationToken cancellation)
        => Task.Run(async () =>
        {
            // 独立工作任务拥有串口和请求循环。始终等当前请求结束后才发下一条。
            using var port = new SerialPort(settings.Port, settings.BaudRate, Parity.None, 8, StopBits.One)
            {
                ReadTimeout = 50,
                WriteTimeout = 250,
                Handshake = Handshake.None
            };
            port.Open();
            byte[] request = NoiseModbus.BuildRequest(settings.Address);
            while (!cancellation.IsCancellationRequested)
            {
                var cycle = Stopwatch.StartNew();
                try
                {
                    port.DiscardInBuffer();
                    port.Write(request, 0, request.Length);
                    ushort raw = ReadRegister(port.ReadByte, settings.Address, cancellation);
                    progress.Report(NoiseReading.Convert(settings, raw));
                }
                catch (Exception ex) when (ex is TimeoutException or InvalidDataException)
                {
                    progress.Report(new(TestClock.Now(), null, null, false, ex.Message));
                }

                // 通信较慢时仍留出间隔，避免连续失败时向总线密集发帧。
                int pause = Math.Max(10, settings.PeriodMs - (int)cycle.ElapsedMilliseconds);
                await Task.Delay(pause, cancellation).ConfigureAwait(false);
            }
        }, cancellation);

    internal static ushort ReadRegister(Func<int> readByte, byte address, CancellationToken cancellation)
    {
        var reader = new NoiseModbus.ReplyReader(address);
        var wait = Stopwatch.StartNew();
        while (wait.ElapsedMilliseconds < 400)
        {
            cancellation.ThrowIfCancellationRequested();
            int value;
            try { value = readByte(); }
            catch (TimeoutException) { continue; }
            if (value < 0) break;
            NoiseReply? reply = reader.Push((byte)value);
            if (reply is not { } response) continue;
            if (response.Raw is { } raw) return raw;
            throw new InvalidDataException($"Modbus 异常响应 0x{response.ExceptionCode:X2}");
        }
        throw new TimeoutException(reader.LastError ?? "等待传感器响应超时");
    }
}
