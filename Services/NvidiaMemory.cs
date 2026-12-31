using System.Runtime.InteropServices;
using System.Text;

namespace Dockhaven.Services;

/// <summary>
/// Name and video memory of the first NVIDIA card, read from the driver's own library (nvml.dll, in System32). It used to come from
/// nvidia-smi.exe: a new process every two seconds, which cost more than everything else the widget does.
/// </summary>
internal static class NvidiaMemory
{
    // The sampler's thread and the Settings question share the library: everything goes through this lock.
    private static readonly object Gate = new();
    private static nint _card;
    private static string _name = "";
    private static bool _open;

    /// <summary>Null when there is no NVIDIA card or driver. The first call loads the library: make it off the UI thread.</summary>
    internal static (string Name, double UsedMb, double TotalMb)? Read()
    {
        lock (Gate)
        {
            var answer = Ask();
            if (answer is null) Close(); // a stale handle (driver update, reset) is not kept
            return answer;
        }
    }

    internal static bool IsOpen { get { lock (Gate) return _open; } }

    /// <summary>Gives the library up (nvmlShutdown). The next <see cref="Read"/> opens it again.</summary>
    internal static void Close()
    {
        lock (Gate)
        {
            if (_open) _ = nvmlShutdown(); // only open when the library loaded
            _open = false;
            _card = 0;
        }
    }

    /// <summary>Is there a temperature to watch? Leaves the library as it found it.</summary>
    internal static bool HasTemperature()
    {
        lock (Gate)
        {
            var was = _open;
            var has = Read() is not null && Temperature() is not null;
            if (!was) Close();
            return has;
        }
    }

    private static (string Name, double UsedMb, double TotalMb)? Ask()
    {
        try
        {
            if (_card == 0)
            {
                if (!_open && nvmlInit_v2() != 0) return null;
                _open = true;
                if (nvmlDeviceGetHandleByIndex_v2(0, out var card) != 0) return null;
                var name = new byte[96];
                _name = nvmlDeviceGetName(card, name, (uint)name.Length) == 0 ? Encoding.UTF8.GetString(name).TrimEnd('\0') : "NVIDIA";
                _card = card;
            }
            // The second version leaves out what the driver keeps for itself, as nvidia-smi does; a driver before 510 only knows the first.
            var memory = new Memory2 { Version = (uint)Marshal.SizeOf<Memory2>() | 2u << 24 };
            try { if (nvmlDeviceGetMemoryInfo_v2(_card, ref memory) == 0) return (_name, memory.Used / 1048576d, memory.Total / 1048576d); }
            catch (EntryPointNotFoundException) { }
            return nvmlDeviceGetMemoryInfo(_card, out var old) == 0 ? (_name, old.Used / 1048576d, old.Total / 1048576d) : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
    }

    /// <summary>°C of the card <see cref="Read"/> found, or null. The same thread as <see cref="Read"/>, after it.</summary>
    internal static int? Temperature()
    {
        lock (Gate)
        {
            try { return _card != 0 && nvmlDeviceGetTemperature(_card, 0 /* the chip */, out var degrees) == 0 && degrees is > 0 and < 150 ? (int)degrees : null; }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { return null; }
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Memory1 { public ulong Total, Free, Used; }
    [StructLayout(LayoutKind.Sequential)] private struct Memory2 { public uint Version; public ulong Total, Reserved, Free, Used; }

    private const string Library = "nvml.dll";
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlInit_v2();
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlShutdown();
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint card);
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetTemperature(nint card, int sensor, out uint degrees);
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetName(nint card, [Out] byte[] name, uint size);
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetMemoryInfo(nint card, out Memory1 memory);
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern int nvmlDeviceGetMemoryInfo_v2(nint card, ref Memory2 memory);
}
