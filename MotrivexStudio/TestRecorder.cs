using System.Globalization;
using System.Text;
using System.Threading.Channels;

namespace MotrivexStudio;

readonly record struct TestSample(string Source, TestStamp Time, byte Station, ushort? Raw, double? Value,
    string Unit, bool Valid, string Status, bool Alarm);

sealed class TestRecorder
{
    Channel<TestSample>? samples;
    Task? writer;
    volatile string? error;
    public string? Error => error;
    public int Dropped { get; private set; }
    public bool IsRecording => writer != null;
    public string? FilePath { get; private set; }

    public void Start(string filePath)
    {
        if (IsRecording) throw new InvalidOperationException("请先停止当前记录。");
        var queue = Channel.CreateBounded<TestSample>(4096);
        error = null;
        Dropped = 0;
        FilePath = filePath;
        samples = queue;
        writer = Task.Run(async () =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
                await using var file = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096, useAsync: true);
                await using var output = new StreamWriter(file, new UTF8Encoding(true));
                await output.WriteLineAsync("类型,采集时间UTC,测试时间秒,站号,原始值,换算值,单位,有效,状态,噪声超限").ConfigureAwait(false);
                // 定期刷新缓冲，长时测试边采边写，不积累全部历史数据。
                var flush = System.Diagnostics.Stopwatch.StartNew();
                await foreach (var row in queue.Reader.ReadAllAsync().ConfigureAwait(false))
                {
                    await output.WriteLineAsync(Format(row)).ConfigureAwait(false);
                    if (flush.ElapsedMilliseconds >= 1000)
                    {
                        await output.FlushAsync().ConfigureAwait(false);
                        flush.Restart();
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                queue.Writer.TryComplete();
                error = ex.Message;
            }
        });
    }

    internal static string Format(TestSample row)
    {
        var culture = CultureInfo.InvariantCulture;
        string status = "\"" + row.Status.Replace("\"", "\"\"") + "\"";
        return string.Join(",", row.Source, row.Time.Utc.ToString("O", culture), row.Time.Seconds.ToString("0.000", culture),
            row.Station.ToString(culture), row.Raw?.ToString(culture), row.Value?.ToString("0.######", culture),
            row.Unit, row.Valid ? "1" : "0", status, row.Alarm ? "1" : "0");
    }

    public void Record(TestSample row)
    {
        if (samples is { } queue && !queue.Writer.TryWrite(row)) Dropped++;
    }

    public async Task StopAsync()
    {
        samples?.Writer.TryComplete();
        samples = null;
        if (writer is { } task) await task;
        writer = null;
    }
}
