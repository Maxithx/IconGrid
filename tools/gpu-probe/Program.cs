using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;

// Diagnostic probe: lists every GPU node LibreHardwareMonitor sees and the sensors each node
// exposes. Used to verify which card actually reports voltage/power/fan on a hybrid laptop
// (integrated APU + discrete NVIDIA). Read-only; no driver writes.
//
// Modes:
//   (default)  dump GPU sensors + all fan sensors + one ASUS ATKACPI fan read
//   fanwatch   sample the ASUS fan endpoints every 2 s for 60 s (run together with "burn")
//   burn       saturate every CPU core for 90 s (test load for fanwatch)

if (args.Length > 0 && args[0] == "burn")
{
    var end = DateTime.UtcNow.AddSeconds(90);
    var threads = Environment.ProcessorCount;
    for (var i = 0; i < threads; i++)
    {
        var thread = new Thread(() =>
        {
            double x = 0;
            while (DateTime.UtcNow < end)
            {
                for (var n = 0; n < 2_000_000; n++)
                {
                    x += Math.Sqrt(n);
                }
            }
        }) { IsBackground = true };
        thread.Start();
    }

    Console.WriteLine($"burning {threads} threads for 90 s...");
    Thread.Sleep(TimeSpan.FromSeconds(91));
    Console.WriteLine("burn done");
    return;
}

if (args.Length > 0 && args[0] == "scan")
{
    // Scan the ASUS DSTS device-ID space for values that look like fan RPM (1000-4000).
    for (uint id = 0x00110000; id <= 0x00110040; id++)
    {
        if (AsusAtk.TryReadRaw(id, out var raw) && raw is int value)
        {
            var low = value & 0xFFFF;
            if (low != 0 && low != 0xFFFF)
            {
                var hint = low is >= 500 and <= 5000 ? "  <-- RPM-like" : string.Empty;
                Console.WriteLine($"  0x{id:X8} = {low}{hint}");
            }
        }
    }

    return;
}

if (args.Length > 0 && args[0] == "fanwatch")
{
    for (var sample = 0; sample < 30; sample++)
    {
        if (AsusAtk.TryReadFans(out var cpu, out var gpu))
        {
            Console.WriteLine($"{DateTime.Now:HH:mm:ss}  cpu={cpu?.ToString() ?? "-"}  gpu={gpu?.ToString() ?? "-"}");
        }
        else
        {
            Console.WriteLine($"{DateTime.Now:HH:mm:ss}  ATKACPI unavailable");
        }

        Thread.Sleep(2000);
    }

    return;
}

var computer = new Computer
{
    IsCpuEnabled = true,
    IsGpuEnabled = true,
    IsMotherboardEnabled = true
};

var visitor = new UpdateVisitor();

try
{
    computer.Open();
}
catch (Exception ex)
{
    Console.WriteLine($"Open failed: {ex.Message}");
    return;
}

computer.Accept(visitor);

foreach (var hardware in computer.Hardware.Where(h => h.HardwareType.ToString().StartsWith("Gpu", StringComparison.OrdinalIgnoreCase)))
{
    Console.WriteLine($"GPU: {hardware.Name}  [{hardware.HardwareType}]");
    foreach (var sensor in hardware.Sensors.OrderBy(s => s.SensorType).ThenBy(s => s.Name))
    {
        var value = sensor.Value.HasValue ? sensor.Value.Value.ToString("0.###") : "null";
        Console.WriteLine($"   {sensor.SensorType,-12} {sensor.Name,-38} {value}");
    }

    Console.WriteLine();
}

computer.Close();

// Fan/temperature channels outside the GPU nodes (motherboard Super I/O, EC, CPU) — used to
// check whether a laptop fan can be read at all when the GPU exposes no fan sensor.
Console.WriteLine("=== All Fan sensors on the machine ===");
var fanProbe = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true, IsControllerEnabled = true };
fanProbe.Open();
fanProbe.Accept(new UpdateVisitor());
var anyFan = false;
void DumpHardware(IHardware hardware, string indent)
{
    Console.WriteLine($"{indent}{hardware.Name}  [{hardware.HardwareType}]  sensors={hardware.Sensors.Length}");
    foreach (var sub in hardware.SubHardware)
    {
        DumpHardware(sub, indent + "   ");
    }
}

foreach (var hardware in fanProbe.Hardware)
{
    DumpHardware(hardware, "");
}

Console.WriteLine();

void DumpFans(IHardware hardware)
{
    foreach (var sensor in hardware.Sensors.Where(s => s.SensorType == SensorType.Fan))
    {
        anyFan = true;
        Console.WriteLine($"   {hardware.Name}  [{hardware.HardwareType}]  {sensor.Name} = {sensor.Value?.ToString("0") ?? "null"}");
    }

    foreach (var sub in hardware.SubHardware)
    {
        DumpFans(sub);
    }
}

foreach (var hardware in fanProbe.Hardware)
{
    DumpFans(hardware);
}

if (!anyFan)
{
    Console.WriteLine("   (none — the machine exposes no fan tachometer to LibreHardwareMonitor)");
}

fanProbe.Close();

// ASUS laptops expose fan RPM through the ATKACPI driver (\\.\ATKACPI) — the same interface
// Armoury Crate / G-Helper use — because LibreHardwareMonitor sees no fan sensor at all.
Console.WriteLine();
Console.WriteLine("=== ASUS ATKACPI fan read ===");
if (AsusAtk.TryReadFans(out var cpuFanRpm, out var gpuFanRpm))
{
    Console.WriteLine($"   CPU fan = {cpuFanRpm?.ToString() ?? "null"} RPM");
    Console.WriteLine($"   GPU fan = {gpuFanRpm?.ToString() ?? "null"} RPM");
}
else
{
    Console.WriteLine("   ATKACPI device not available (not an ASUS laptop or driver missing).");
}

internal static class AsusAtk
{
    private const string DeviceName = @"\\.\ATKACPI";
    private const uint GenericReadWrite = 0xC0000000;
    private const uint OpenExisting = 3;
    private const uint IoctlAtkMethod = 0x0022240C;                  // G-Helper AsusACPI.CONTROL_CODE
    private const uint MethodDsts = 0x53545344;                      // "DSTS"
    private const int CpuFanId = 0x00110013;
    private const int GpuFanId = 0x00110014;

    public static bool TryReadFans(out int? cpuRpm, out int? gpuRpm)
    {
        cpuRpm = null;
        gpuRpm = null;

        var handle = CreateFile(DeviceName, GenericReadWrite, 0, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1))
        {
            return false;
        }

        try
        {
            cpuRpm = ReadDevice(handle, CpuFanId);
            gpuRpm = ReadDevice(handle, GpuFanId);
            return true;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static int? ReadDevice(IntPtr handle, int deviceId)
    {
        var raw = ReadRaw(handle, (uint)deviceId);
        if (!raw.HasValue)
        {
            Console.WriteLine($"      DeviceIoControl(0x{deviceId:X8}) failed: Win32 error {Marshal.GetLastWin32Error()}");
            return null;
        }

        var percent = raw.Value & 0xFFFF;
        Console.WriteLine($"      id=0x{deviceId:X8} raw={raw.Value} percent={percent}");
        return percent > 120 || (percent == 0 && raw.Value < 0) ? null : percent;
    }

    /// <summary>Reads any DSTS device ID once (used by the "scan" mode).</summary>
    public static bool TryReadRaw(uint deviceId, out int? raw)
    {
        raw = null;
        var handle = CreateFile(DeviceName, GenericReadWrite, 0, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1))
        {
            return false;
        }

        try
        {
            raw = ReadRaw(handle, deviceId);
            return raw.HasValue;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static int? ReadRaw(IntPtr handle, uint deviceId)
    {
        // Exact G-Helper layout (AsusACPI.CallMethod + DeviceGet):
        //   in  = [DSTS][argLength = 8][DeviceID][0]   (16 bytes)
        //   out = 16 bytes, first int = raw status (minus 65536 = the 0x10000 "value present" flag)
        var inBuffer = new byte[16];
        var outBuffer = new byte[16];
        BitConverter.GetBytes(MethodDsts).CopyTo(inBuffer, 0);
        BitConverter.GetBytes(8u).CopyTo(inBuffer, 4);
        BitConverter.GetBytes(deviceId).CopyTo(inBuffer, 8);

        if (!DeviceIoControl(handle, IoctlAtkMethod, inBuffer, inBuffer.Length, outBuffer, outBuffer.Length, out _, IntPtr.Zero))
        {
            return null;
        }

        return BitConverter.ToInt32(outBuffer, 0) - 65536;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr device, uint ioControlCode, byte[] inBuffer, int inBufferSize,
        byte[] outBuffer, int outBufferSize, out int bytesReturned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}

internal sealed class UpdateVisitor : IVisitor
{
    public void VisitComputer(IComputer computer) => computer.Traverse(this);

    public void VisitHardware(IHardware hardware)
    {
        hardware.Update();
        foreach (var subHardware in hardware.SubHardware)
        {
            subHardware.Accept(this);
        }
    }

    public void VisitSensor(ISensor sensor)
    {
    }

    public void VisitParameter(IParameter parameter)
    {
    }
}
