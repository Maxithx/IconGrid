using System;
using System.Runtime.InteropServices;

namespace IconGrid.Helpers.Hardware;

/// <summary>
/// Reads the ASUS laptop fan speeds through the vendor ATKACPI driver (\\.\ATKACPI), the same
/// user-mode interface Armoury Crate uses. LibreHardwareMonitor exposes no fan channel on these
/// machines and nvidia-smi reports N/A, but the DSTS endpoints 0x00110013 (CPU fan) and
/// 0x00110014 (GPU fan) return the fan speed in steps of 100 RPM — verified against Armoury
/// Crate: value 24 ↔ 2400 RPM.
/// <para>
/// Read-only: only DSTS (device status) calls are made; no EC port access and no writes.
/// </para>
/// </summary>
public static class AsusAtkFanReader
{
    private const string DeviceName = @"\\.\ATKACPI";
    private const uint GenericReadWrite = 0xC0000000;
    private const uint OpenExisting = 3;
    private const uint IoctlAtkMethod = 0x0022240C;
    private const uint MethodDsts = 0x53545344; // "DSTS"
    private const uint CpuFanId = 0x00110013;
    private const uint GpuFanId = 0x00110014;

    /// <summary>
    /// Reads both fan speeds. Returns null strings when the driver is missing, the call fails,
    /// or the value is outside the plausible fan-step range (1-150 → 100-15000 RPM).
    /// </summary>
    public static (string? cpuFan, string? gpuFan) TryReadRpm()
    {
        var handle = CreateFile(DeviceName, GenericReadWrite, 0, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1))
        {
            return (null, null);
        }

        try
        {
            return (ReadFanRpm(handle, CpuFanId), ReadFanRpm(handle, GpuFanId));
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static string? ReadFanRpm(IntPtr handle, uint deviceId)
    {
        var input = new byte[16];
        var output = new byte[16];
        BitConverter.GetBytes(MethodDsts).CopyTo(input, 0);
        BitConverter.GetBytes(8u).CopyTo(input, 4);
        BitConverter.GetBytes(deviceId).CopyTo(input, 8);

        if (!DeviceIoControl(handle, IoctlAtkMethod, input, input.Length, output, output.Length, out _, IntPtr.Zero))
        {
            return null;
        }

        // The DSTS result carries a 0x10000 "value present" flag; the low word is the fan step
        // (100 RPM per unit, e.g. 24 = 2400 RPM).
        var raw = BitConverter.ToInt32(output, 0) - 65536;
        var step = raw & 0xFFFF;
        if (step is < 1 or > 150)
        {
            return null;
        }

        return $"{step * 100} RPM";
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr handle, uint ioControlCode, byte[] inBuffer, int inBufferSize,
        byte[] outBuffer, int outBufferSize, out int bytesReturned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
