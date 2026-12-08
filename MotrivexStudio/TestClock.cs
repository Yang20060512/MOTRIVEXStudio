using System.Diagnostics;

namespace MotrivexStudio;

readonly record struct TestStamp(DateTimeOffset Utc, double Seconds);

static class TestClock
{
    // 用同一个单调时钟关联 CAN 和 RS485 样本，避免校时造成波形倒退。
    static readonly DateTimeOffset epoch = DateTimeOffset.UtcNow;
    static readonly Stopwatch clock = Stopwatch.StartNew();

    public static double Seconds => clock.Elapsed.TotalSeconds;
    public static TestStamp Now()
    {
        var elapsed = clock.Elapsed;
        return new(epoch + elapsed, elapsed.TotalSeconds);
    }
}
