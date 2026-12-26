using System.Runtime.InteropServices;

namespace FullUtilities.Modules.Diagnostics;

// Win10/11 x64. Vtable indices include IUnknown + inherited methods, per dxgi.h,
// dxcore_interface.h and d3d11.h. No pointers to device objects survive a session.
internal static class ComputeGraphics
{
    internal record Adapter(string Name, long Luid, Compute.Pci Id, long Dedicated,
        long Shared, bool? Integrated, Compute.Pci? PhysicalId, bool Single)
    {
        internal (string Label, string Value)[] Details { get; init; } = [];
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Desc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
        public uint Vendor, Device, Subsystem, Revision;
        public long Dedicated, Reserved, Shared, Luid;
        public uint Flags;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(in Guid iid, out nint factory);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dxcore.dll")] private static extern int DXCoreCreateAdapterFactory(in Guid iid, out nint factory);
    private delegate int EnumAdapters1(nint factory, uint index, out nint adapter);
    private delegate int GetDesc1(nint adapter, out Desc desc);
    private delegate int ByLuid(nint factory, in long luid, in Guid iid, out nint adapter);
    private delegate int Property(nint adapter, uint property, nuint size, out byte value);

    private static T Method<T>(nint ptr, int index) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(ptr), index * IntPtr.Size));

    private static bool? IsIntegrated(long luid)
    {
        nint factory = 0, adapter = 0;
        try
        {
            if (DXCoreCreateAdapterFactory(new Guid("78ee5945-c36e-4b13-a669-005dd11c0f06"), out factory) >= 0 &&
                Method<ByLuid>(factory, 4)(factory, luid, new Guid("f0db4c7f-fe5a-42a2-bd62-f2a6cf6fc83e"), out adapter) >= 0 &&
                Method<Property>(adapter, 6)(adapter, 12, 1, out byte value) >= 0)
                return value != 0;
        }
        catch (DllNotFoundException) { } // DXCore is optional on older Windows 10
        catch (EntryPointNotFoundException) { }
        finally
        {
            if (adapter != 0) Marshal.Release(adapter);
            if (factory != 0) Marshal.Release(factory);
        }
        return null;
    }

    private static void Visit(Func<nint, Desc, bool> visitor)
    {
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(new Guid("770aae78-f26f-4dba-a829-253c83d1b387"), out var factory));
        try
        {
            var next = Method<EnumAdapters1>(factory, 12);
            for (uint i = 0; next(factory, i, out var adapter) == 0; i++)
            {
                try
                {
                    if (Method<GetDesc1>(adapter, 10)(adapter, out var d) == 0 &&
                        (d.Flags & 3) == 0 && visitor(adapter, d)) break; // exclude software & remote
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
    }

    internal static List<Adapter> Discover()
    {
        var found = new List<Adapter>();
        Visit((_, d) =>
        {
            using var kmt = new KernelAdapter(d.Luid);
            var ids = kmt.Read<PhysicalIds>(31);
            Compute.Pci? physical = ids is { Vendor: > 0, Device: > 0 } p
                ? new(p.Vendor, p.Device, (p.Subsystem << 16) | p.Subvendor) : null;
            found.Add(new(d.Name, d.Luid, new(d.Vendor, d.Device, d.Subsystem),
                d.Dedicated, d.Shared, IsIntegrated(d.Luid), physical, kmt.Read<uint>(30) == 1)
                { Details = kmt.Details(d.Revision) });
            return false;
        });
        return found;
    }

    // Windows SDK d3dkmthk.h. Inputs (physical adapter 0, node 0) zero-initialized.
    [StructLayout(LayoutKind.Sequential)] private struct Open { public long Luid; public uint Handle; }
    [StructLayout(LayoutKind.Sequential)] private struct Query { public uint Handle, Type; public nint Pointer; public uint Size; }
    [StructLayout(LayoutKind.Sequential)] private struct PhysicalIds { public uint Index, Vendor, Device, Subvendor, Subsystem, Revision, Bus; }
    [StructLayout(LayoutKind.Sequential)] private struct Address { public uint Bus, Device, Function; }
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct Perf
    {
        [FieldOffset(8)] public ulong MemoryHz;
        [FieldOffset(16)] public ulong MaxMemoryHz;
        [FieldOffset(48)] public uint Rpm;
        [FieldOffset(52)] public uint Power;
        [FieldOffset(56)] public uint Tenths;
    }
    [StructLayout(LayoutKind.Explicit, Size = 56)]
    private struct Node
    {
        [FieldOffset(8)] public ulong Hz;
        [FieldOffset(16)] public ulong MaxHz;
        [FieldOffset(32)] public uint Millivolts;
    }
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Caps
    {
        [FieldOffset(8)] public ulong MaxMemoryBandwidth;
        [FieldOffset(16)] public ulong MaxPcieBandwidth;
        [FieldOffset(24)] public uint MaxRpm;
    }

    [DllImport("gdi32.dll")] private static extern int D3DKMTOpenAdapterFromLuid(ref Open data);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryAdapterInfo(ref Query data);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref uint handle);

    private sealed class KernelAdapter : IDisposable
    {
        private uint _handle;

        public KernelAdapter(long luid)
        {
            var data = new Open { Luid = luid };
            if (D3DKMTOpenAdapterFromLuid(ref data) == 0) _handle = data.Handle;
        }

        public T? Read<T>(uint type) where T : unmanaged
            => Read<T>(type, Marshal.SizeOf<T>(), Marshal.PtrToStructure<T>);

        private T? Read<T>(uint type, int size, Func<nint,T> convert) where T : struct
        {
            if (_handle == 0) return null;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.Copy(new byte[size], 0, buffer, size);
                var q = new Query { Handle = _handle, Type = type, Pointer = buffer, Size = (uint)size };
                return D3DKMTQueryAdapterInfo(ref q) == 0 ? convert(buffer) : null;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        public (string, string)[] Details(uint revision)
        {
            List<(string, string)> result = [(L.T("Ревизия"), $"0x{revision:X2}")];
            if (Read<Address>(6) is { Device: <= 31, Function: <= 7, Bus: <= 255 } a)
                result.Add(("PCI · B:D.F", $"{a.Bus:X2}:{a.Device:X2}.{a.Function:X}"));
            if (Read<uint>(13) is >= 1000 and < 10000 and var wddm)
                result.Add(("WDDM", $"{wddm / 1000}.{wddm / 100 % 10}"));
            // D3DKMT_GPUVERSION = UINT32 adapter index + two WCHAR[32] fields.
            static string Field(nint p) => (Marshal.PtrToStringUni(p, 32) ?? "").Split('\0')[0].Trim();
            if (Read(64, 132, p => (Bios: Field(p + 4), Arch: Field(p + 68))) is { } version)
            {
                if (version.Arch.Length > 0) result.Add((L.T("Архитектура GPU"), version.Arch));
                if (version.Bios.Length > 0) result.Add(("VBIOS", version.Bios));
            }
            if (Read<Node>(61) is { MaxHz: > 0 and < 20_000_000_000 } node)
                result.Add((L.T("Предел частоты узла 0"), L.F("{0} МГц", node.MaxHz / 1e6)));
            if (Read<Perf>(62) is { MaxMemoryHz: > 0 and < 100_000_000_000 } perf)
                result.Add((L.T("Предел частоты памяти"), L.F("{0} МГц", perf.MaxMemoryHz / 1e6)));
            if (Read<Caps>(63) is { } caps)
            {
                if (caps.MaxMemoryBandwidth is > 0 and < 100_000_000_000_000)
                    result.Add((L.T("Пропускная способность памяти"), L.F("{0:N1} ГБ/с", caps.MaxMemoryBandwidth / 1e9)));
                if (caps.MaxPcieBandwidth is > 0 and < 10_000_000_000_000)
                    result.Add((L.T("Пропускная способность PCIe"), L.F("{0:N1} ГБ/с", caps.MaxPcieBandwidth / 1e9)));
                if (caps.MaxRpm is > 0 and < 50000)
                    result.Add((L.T("Предел вентилятора"), $"{caps.MaxRpm} RPM"));
            }
            return result.ToArray();
        }

        public void Dispose()
        {
            if (_handle != 0) D3DKMTCloseAdapter(ref _handle);
            _handle = 0;
        }
    }

    internal static Sample Measure(long luid, double? load)
    {
        using var kmt = new KernelAdapter(luid);
        var perf = kmt.Read<Perf>(62);
        var node = kmt.Read<Node>(61);
        var temp = perf?.Tenths;
        var hz = node?.Hz;
        return new(load, hz is > 0 and < 20_000_000_000 ? hz / 1e6 : null,
            temp is > 0 and <= 1500 ? temp / 10d : null)
        {
            Extra =
            [
                (L.T("Частота видеопамяти"), L.T("МГц"), perf?.MemoryHz is > 0 and < 100_000_000_000 ? perf.Value.MemoryHz / 1e6 : null),
                (L.T("Напряжение узла 0"), L.T("мВ"), node?.Millivolts is > 0 and < 5000 ? node.Value.Millivolts : null),
                (L.T("Вентилятор GPU"), "RPM", perf?.Rpm is > 0 and < 50000 ? perf.Value.Rpm : null),
                // Power is in tenths of a percentage, not watts.
                (L.T("Мощность WDDM"), "%", perf?.Power is > 0 and <= 3000 ? perf.Value.Power / 10d : null)
            ]
        };
    }

    // Diagnostic GPU workload: clear our private off-screen render target, copy it
    // and verify a pixel on readback. A synchronous Map bounds the queue to one frame.
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(nint adapter, int type, nint software, uint flags, nint levels,
        uint count, uint sdkVersion, out nint device, out uint level, out nint context);

    [StructLayout(LayoutKind.Sequential)]
    private struct Texture
    {
        public uint Width, Height, Mips, ArraySize, Format, Count, Quality, Usage, Bind, Access, Misc;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Mapped { public nint Data; public uint Pitch, Depth; }
    private delegate int CreateTexture(nint device, in Texture description, nint init, out nint texture);
    private delegate int CreateTarget(nint device, nint resource, nint desc, out nint target);
    private delegate void Clear(nint context, nint target, [In] float[] color);
    private delegate void Copy(nint context, nint destination, nint source);
    private delegate int Map(nint context, nint resource, uint sub, uint mode, uint flags, out Mapped mapped);
    private delegate void Unmap(nint context, nint resource, uint sub);

    internal sealed class Work : IDisposable
    {
        private nint _device, _context, _image, _target, _readback;
        private readonly float[] _color = [0, 0, 0, 1];
        private readonly Clear _clear;
        private readonly Copy _copy;
        private readonly Map _map;
        private readonly Unmap _unmap;

        public Work(Adapter selected)
        {
            try
            {
                Visit((adapter, desc) =>
                {
                    if (desc.Luid != selected.Luid || desc.Vendor != selected.Id.Vendor || desc.Device != selected.Id.Device)
                        return false;
                    Marshal.ThrowExceptionForHR(D3D11CreateDevice(adapter, 0, 0, 0, 0, 0, 7, out _device, out _, out _context));
                    return true;
                });
                if (_device == 0) throw new InvalidOperationException();
                var create = Method<CreateTexture>(_device, 5);
                var desc = new Texture { Width = 1024, Height = 1024, Mips = 1, ArraySize = 1, Format = 28, Count = 1, Bind = 32 };
                Marshal.ThrowExceptionForHR(create(_device, desc, 0, out _image));
                Marshal.ThrowExceptionForHR(Method<CreateTarget>(_device, 9)(_device, _image, 0, out _target));
                desc.Usage = 3; desc.Bind = 0; desc.Access = 0x20000; // STAGING, CPU_ACCESS_READ
                Marshal.ThrowExceptionForHR(create(_device, desc, 0, out _readback));
                _clear = Method<Clear>(_context, 50);
                _copy = Method<Copy>(_context, 47);
                _map = Method<Map>(_context, 14);
                _unmap = Method<Unmap>(_context, 15);
            }
            catch { Dispose(); throw; }
        }

        public void Step()
        {
            _color[0] = 1f - _color[0];
            _clear(_context, _target, _color);
            _copy(_context, _readback, _image);
            Marshal.ThrowExceptionForHR(_map(_context, _readback, 0, 1, 0, out var mapped));
            try
            {
                if (Marshal.ReadByte(mapped.Data) != (byte)(_color[0] * 255)) throw new InvalidOperationException();
            }
            finally { _unmap(_context, _readback, 0); }
        }

        public void Dispose()
        {
            foreach (var item in new[] { _readback, _target, _image, _context, _device })
                if (item != 0) Marshal.Release(item);
            _readback = _target = _image = _context = _device = 0;
        }
    }
}
