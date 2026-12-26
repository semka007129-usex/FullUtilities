using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace FullUtilities.Modules.Diagnostics;

// WinIoCtl.h. Only query IOCTLs are exposed; no pass-through, self-test or write commands.
internal static class StorageNative
{
    private const uint QueryProperty = 0x002D1400;
    private const uint PredictFailure = 0x002D1100;
    private const uint DiskLength = 0x0007405C;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share,
        nint security, uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code,
        byte[]? input, int inputSize, [Out] byte[] output, int outputSize, out int returned, nint overlapped);

    internal static SafeFileHandle Open(string path, bool read) =>
        CreateFileW(path, read ? 0x80000000u : 0, 3, 0, 3, 0, 0); // GENERIC_READ, share RW, OPEN_EXISTING

    private static byte[] Query(SafeFileHandle handle, uint code, int size, byte[]? input = null)
    {
        if (handle.IsInvalid) return [];
        byte[] output = new byte[size];
        if (!DeviceIoControl(handle, code, input, input?.Length ?? 0, output, size, out int count, 0)
            || count < 0 || count > size) return [];
        return output[..count];
    }

    internal static long Length(SafeFileHandle h)
    {
        var bytes = Query(h, DiskLength, 8);
        return bytes.Length == 8 ? BitConverter.ToInt64(bytes) : 0;
    }

    internal sealed record Identity(int Bus, string Product, string Serial);

    internal static Identity? Descriptor(SafeFileHandle h)
    {
        var bytes = Query(h, QueryProperty, 4096, new byte[12]); // StorageDeviceProperty
        if (bytes.Length < 36) return null;
        string Field(int pos)
        {
            int offset = BitConverter.ToInt32(bytes, pos);
            if (offset < 36 || offset >= bytes.Length) return "";
            int end = Array.IndexOf(bytes, (byte)0, offset);
            return end < 0 ? "" : Encoding.ASCII.GetString(bytes, offset, end - offset).Trim();
        }
        return new(BitConverter.ToInt32(bytes, 28), Field(16), Field(24));
    }

    private static byte[] ProtocolQuery(SafeFileHandle h, bool nvme, bool health)
    {
        // STORAGE_PROPERTY_QUERY + STORAGE_PROTOCOL_SPECIFIC_DATA; offsets relative to the latter.
        const int header = 48;
        int length = nvme && !health ? 4096 : 512;
        var query = new byte[header + length];
        void Set(int pos, int value) => BitConverter.TryWriteBytes(query.AsSpan(pos), value);
        Set(0, nvme ? 49 : 50); // adapter (controller-wide NVMe data) / device (ATA)
        Set(8, nvme ? 3 : 2);
        Set(12, health ? 2 : 1); // LogPage / Identify
        Set(16, health ? 2 : nvme ? 1 : 0); // Health log / Identify controller
        Set(24, header - 8);
        Set(28, length);
        if (health) Set(44, 1); // RetainAsynEvent: leave notifications for the OS/driver.
        var answer = Query(h, QueryProperty, query.Length, query);
        if (answer.Length < header || BitConverter.ToInt32(answer) != header
            || BitConverter.ToInt32(answer, 4) != header
            || BitConverter.ToInt32(answer, 28) < length) return [];
        int offset = BitConverter.ToInt32(answer, 24);
        if (offset < header - 8 || offset > answer.Length - length - 8) return [];
        return answer.AsSpan(8 + offset, length).ToArray();
    }

    internal static string Model(SafeFileHandle h, bool nvme) =>
        ParseModel(ProtocolQuery(h, nvme, false), nvme);

    internal static string ParseModel(ReadOnlySpan<byte> identify, bool nvme)
    {
        if (identify.Length < 512) return "";
        byte[] field = identify.Slice(nvme ? 24 : 54, 40).ToArray();
        if (!nvme) // IDENTIFY_DEVICE_DATA words 27..46
            for (int i = 0; i < field.Length; i += 2)
                (field[i], field[i + 1]) = (field[i + 1], field[i]);
        if (field.Any(b => b > 126 || b is > 0 and < 32)) return "";
        return Encoding.ASCII.GetString(field).Trim('\0', ' ');
    }

    internal static byte[] Smart(SafeFileHandle h) => Query(h, PredictFailure, 516);
    internal static byte[] NvmeHealth(SafeFileHandle h) => ProtocolQuery(h, true, true);
}
