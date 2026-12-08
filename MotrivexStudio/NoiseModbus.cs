using System.Buffers.Binary;

namespace MotrivexStudio;

readonly record struct NoiseReply(ushort? Raw, byte? ExceptionCode);

static class NoiseModbus
{
    public static byte[] BuildRequest(byte address)
    {
        if (address is < 1 or > 249)
            throw new ArgumentOutOfRangeException(nameof(address), "SM8765B 站号必须为 1～249。");

        // 功能码 03，从 0000h 开始读取一个保持寄存器。
        byte[] request = [address, 0x03, 0, 0, 0, 1, 0, 0];
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(6), Crc16(request.AsSpan(0, 6)));
        return request;
    }

    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (ushort)((crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1);
        }
        return crc;
    }

    // 随串口分批读入字节。遇到错误数据后滑动查找下一条完整响应。
    internal sealed class ReplyReader(byte address)
    {
        readonly List<byte> pending = new(7);
        public string? LastError { get; private set; }

        public NoiseReply? Push(byte value)
        {
            pending.Add(value);
            while (pending.Count > 0)
            {
                if (pending[0] != address)
                {
                    Reject("响应地址不符或收到无关字节");
                    continue;
                }
                if (pending.Count < 2) break;
                bool exception = pending[1] == 0x83;
                if (!exception && pending[1] != 0x03)
                {
                    Reject("响应功能码不符");
                    continue;
                }
                if (pending.Count < 3) break;
                if (!exception && pending[2] != 2)
                {
                    Reject("响应字节数不符");
                    continue;
                }
                int length = exception ? 5 : 7;
                if (pending.Count < length) break;

                ReadOnlySpan<byte> frame = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(pending)[..length];
                if (Crc16(frame[..^2]) != BinaryPrimitives.ReadUInt16LittleEndian(frame[^2..]))
                {
                    Reject("CRC 校验失败");
                    continue;
                }

                NoiseReply reply = exception
                    ? new(null, frame[2])
                    : new(BinaryPrimitives.ReadUInt16BigEndian(frame[3..5]), null);
                pending.Clear();
                return reply;
            }
            return null;
        }

        void Reject(string error)
        {
            // 保留较有诊断价值的 CRC 错误，后续滑动时的无效字节不会覆盖它。
            if (LastError != "CRC 校验失败") LastError = error;
            pending.RemoveAt(0);
        }
    }
}
