using System;
using System.Collections.Generic;
using System.Linq;
using IconGrid.Helpers;
using IconGrid.Helpers.Settings;
using LibreHardwareMonitor.Hardware;

namespace IconGrid.Helpers.Hardware;

public sealed class HardwareSnapshotCollector : IDisposable
{
    private readonly Computer _computer;
    private readonly UpdateVisitor _visitor = new();
    private double? _cpuUsageEma;
    private string? _gpuName;

    // PawnIO presence does not change while IconGrid runs, and the check enumerates every
    // process on the machine. Re-check only occasionally instead of on every snapshot.
    private static readonly TimeSpan PawnIoCheckInterval = TimeSpan.FromMinutes(5);
    private bool? _pawnIoInstalled;
    private DateTime _pawnIoCheckedUtc = DateTime.MinValue;

    // Windows "busy time" CPU sampling (GetSystemTimes). Task Manager's CPU % is busy time
    // relative to idle — LibreHardwareMonitor's "CPU Total" is utility/frequency weighted and
    // reads far too high on this APU (99% while Task Manager showed 79%), so the launcher and
    // the gaming overlay use the Windows numbers instead.
    private ulong _lastIdleTime;
    private ulong _lastKernelTime;
    private ulong _lastUserTime;
    private bool _hasCpuTimeSample;

    public HardwareSnapshotCollector()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMotherboardEnabled = true
        };

        try
        {
            _computer.Open();
        }
        catch
        {
        }
    }

    public HardwareMonitorSnapshot Capture()
    {
        // The PawnIO probe enumerates every running process, so it used to add a full
        // process scan to the 1 Hz capture loop AND to the very first snapshot — which is
        // exactly the snapshot that makes CPU/GPU temperatures appear in the launcher.
        if (!_pawnIoInstalled.HasValue || DateTime.UtcNow - _pawnIoCheckedUtc > PawnIoCheckInterval)
        {
            try
            {
                _pawnIoInstalled = PawnIoHelper.IsPawnIoInstalled();
            }
            catch
            {
                _pawnIoInstalled = false;
            }

            _pawnIoCheckedUtc = DateTime.UtcNow;
        }

        var pawnIoAvailable = _pawnIoInstalled == true;
        // One sensor update per snapshot. Calling Accept() inside every helper
        // updated all CPU/GPU/motherboard sensors six times per capture, which
        // took ~500 ms and kept a full core busy.
        try
        {
            _computer.Accept(_visitor);
        }
        catch
        {
        }

        // One policy for every GPU metric: report the PRIMARY (discrete) card. Previously each
        // helper picked the first GPU node LibreHardwareMonitor enumerated, which on a hybrid
        // laptop is the AMD/Intel APU: its clock appeared in the gaming overlay while the
        // discrete card's voltage/power/fan sensors were never read (they showed "—").
        // A machine with a single GPU resolves to that GPU, so desktop behaviour is unchanged.
        var primaryGpu = SelectPrimaryGpu();
        var (cpuTemp, gpuTemp, gpuHotspot) = CaptureTemperatures(primaryGpu);
        // Task Manager-compatible CPU load (busy time). LHM's "CPU Total" utility reading is
        // frequency-weighted and reported 99 % on this APU where Windows showed 79 %.
        var cpuUsage = ReadWindowsCpuUsage();
        var gpuUsage = CaptureGpuUsage(primaryGpu);
        var cpuClock = CaptureCpuClock();
        var gpuClock = primaryGpu == null ? null : ReadGpuClock(primaryGpu);
        var gpuMemoryClock = primaryGpu == null ? null : ReadGpuMemoryClock(primaryGpu);
        var gpuMemoryUsage = primaryGpu == null ? null : ReadGpuMemoryUsage(primaryGpu);
        var gpuPower = primaryGpu == null ? null : ReadGpuPower(primaryGpu);
        var gpuFan = primaryGpu == null ? null : ReadGpuFan(primaryGpu);
        var cpuVoltage = CaptureCpuVoltage();
        var cpuPower = CaptureCpuPower();
        var cpuFan = CaptureCpuFan();

        // ASUS laptops expose no fan channel to LibreHardwareMonitor or NVML; the vendor ATKACPI
        // driver returns the fan speeds in 100 RPM steps (value 34 = 3400 RPM, verified against
        // Armoury Crate). User-mode read-only call — no EC port access.
        if (cpuFan == null || gpuFan == null)
        {
            var (asusCpuFan, asusGpuFan) = AsusAtkFanReader.TryReadRpm();
            cpuFan ??= asusCpuFan;
            gpuFan ??= asusGpuFan;
        }
        var gpuVoltage = primaryGpu == null ? null : ReadGpuVoltage(primaryGpu);
        var smoothedCpuUsage = cpuUsage.HasValue ? SmoothCpuUsage(cpuUsage.Value) : (double?)null;
        var displayCpuUsage = smoothedCpuUsage.HasValue ? Math.Clamp(smoothedCpuUsage.Value, 1d, 100d) : (double?)null;
        var displayGpuUsage = gpuUsage.HasValue ? Math.Clamp(gpuUsage.Value, 0d, 100d) : (double?)null;

        return new HardwareMonitorSnapshot
        {
            CapturedAtUtc = DateTime.UtcNow,
            CpuTemp = cpuTemp,
            GpuTemp = gpuTemp,
            GpuHotspot = gpuHotspot,
            GpuHotspotDeltaC = ComputeTemperatureDelta(gpuTemp, gpuHotspot),
            CpuUsage = displayCpuUsage.HasValue ? $"{displayCpuUsage.Value:F0}%" : null,
            CpuUsagePercent = displayCpuUsage.HasValue ? displayCpuUsage.Value : null,
            GpuUsage = displayGpuUsage.HasValue ? $"{displayGpuUsage.Value:F0}%" : null,
            GpuUsagePercent = displayGpuUsage.HasValue ? displayGpuUsage.Value : null,
            CpuClock = cpuClock,
            GpuClock = gpuClock,
            GpuMemoryClock = gpuMemoryClock,
            GpuMemoryUsage = gpuMemoryUsage,
            GpuPower = gpuPower,
            GpuFan = gpuFan,
            CpuVoltage = cpuVoltage,
            CpuPower = cpuPower,
            CpuFan = cpuFan,
            GpuVoltage = gpuVoltage,
            GpuName = _gpuName,
            Gpus = CaptureGpuDevices(primaryGpu, gpuFan),
            IsPawnIoAvailable = pawnIoAvailable
        };
    }

    /// <summary>
    /// One entry per graphics device, primary card first. Hybrid laptops have an integrated
    /// APU/iGPU plus a discrete card, and the APU genuinely has no voltage/power/fan sensors —
    /// showing both rows is what makes that difference visible instead of looking like a bug.
    /// </summary>
    private List<GpuSnapshot> CaptureGpuDevices(IHardware? primaryGpu, string? primaryGpuFan)
    {
        var devices = new List<GpuSnapshot>();

        try
        {
            foreach (var hardware in _computer.Hardware)
            {
                if (!IsGpuHardwareType(hardware.HardwareType))
                {
                    continue;
                }

                var (temp, hotspot) = ReadGpuTemperatures(hardware);
                var usage = ReadGpuUsage(hardware);

                devices.Add(new GpuSnapshot
                {
                    Name = hardware.Name,
                    IsPrimary = ReferenceEquals(hardware, primaryGpu),
                    Temp = temp,
                    Hotspot = hotspot,
                    Usage = usage.HasValue ? $"{Math.Clamp(usage.Value, 0d, 100d):F0}%" : null,
                    Clock = ReadGpuClock(hardware),
                    MemoryClock = ReadGpuMemoryClock(hardware),
                    MemoryUsage = ReadGpuMemoryUsage(hardware),
                    Power = ReadGpuPower(hardware),
                    Fan = ReferenceEquals(hardware, primaryGpu)
                        ? ReadGpuFan(hardware) ?? primaryGpuFan
                        : ReadGpuFan(hardware),
                    Voltage = ReadGpuVoltage(hardware)
                });
            }
        }
        catch
        {
        }

        return devices
            .OrderByDescending(device => device.IsPrimary)
            .ThenBy(device => device.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private (string? cpu, string? gpu, string? gpuHotspot) CaptureTemperatures(IHardware? gpuHardware)
    {
        string? cpu = null;
        string? gpu = null;
        string? gpuHotspot = null;

        try
        {
            foreach (var hardware in _computer.Hardware)
            {
                if (hardware.HardwareType != HardwareType.Cpu)
                {
                    continue;
                }

                // Tjek for Intel N150 (SoC) arkitektur vs. traditionel Ryzen/CPU
                if (hardware.Name.Contains("N150", StringComparison.OrdinalIgnoreCase))
                {
                    // Intel N150: Brug en mere generel tilgang til SoC-sensorer
                    cpu ??= SelectPreferredTemperatureSensor(hardware.Sensors, (name) => 1);
                }
                else
                {
                    // Din eksisterende, optimerede Ryzen-logik (prioriterer Tctl)
                    cpu ??= SelectPreferredTemperatureSensor(hardware.Sensors, GetCpuSensorPriority);
                }
            }

            if (gpuHardware != null)
            {
                (gpu, gpuHotspot) = ReadGpuTemperatures(gpuHardware);
            }
        }
        catch
        {
        }

        return (cpu, gpu, gpuHotspot);
    }

    /// <summary>Edge + hotspot temperature of ONE GPU node (shared by the primary card and the
    /// per-device list so both always report the same numbers).</summary>
    private static (string? temp, string? hotspot) ReadGpuTemperatures(IHardware gpu) =>
        (SelectPreferredTemperatureSensor(gpu.Sensors, GetGpuSensorPriority),
         SelectHotspotTemperatureSensor(gpu.Sensors));

    /// <summary>
    /// Picks the GPU that represents "the" graphics card in the launcher and on the Hardware
    /// page. Hybrid laptops enumerate the integrated APU/iGPU first, and that node has no
    /// voltage/power/fan sensors — so the old first-node policy reported APU clocks (wrong
    /// MHz in the gaming overlay) and left those three values empty.
    /// <para>
    /// Scoring: an NVIDIA card always wins (NvAPI/NVML is the only source that exposes
    /// voltage/power/fan on those machines), then any GPU with its own dedicated video memory;
    /// known integrated names are pushed down so a shared-memory reading cannot outrank the
    /// discrete card. A single-GPU machine always resolves to that GPU.
    /// </para>
    /// </summary>
    private IHardware? SelectPrimaryGpu()
    {
        IHardware? best = null;
        var bestScore = int.MinValue;

        try
        {
            foreach (var hardware in _computer.Hardware)
            {
                if (!IsGpuHardwareType(hardware.HardwareType))
                {
                    continue;
                }

                var score = ScoreGpu(hardware);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = hardware;
                }
            }
        }
        catch
        {
        }

        return best;
    }

    private static int ScoreGpu(IHardware gpu)
    {
        var name = gpu.Name ?? string.Empty;
        var score = 0;

        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
        {
            score += 400;
        }

        var dedicatedGb = ReadDedicatedMemoryGb(gpu.Sensors);
        if (dedicatedGb >= 1)
        {
            score += 100 + (int)Math.Min(100, dedicatedGb * 10);
        }
        else if (dedicatedGb > 0)
        {
            score += 20;
        }

        if (IsIntegratedGpuName(name))
        {
            score -= 300;
        }

        return score;
    }

    /// <summary>True for the marketing names integrated GPUs report in LibreHardwareMonitor.</summary>
    private static bool IsIntegratedGpuName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        // "AMD Radeon(TM) Vega 8 Graphics", "AMD Radeon(TM) Graphics" (Renoir/Cezanne),
        // "Intel(R) UHD/Iris(R) Xe Graphics" etc. A discrete card name never contains these.
        return name.Contains("Vega", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("UHD Graphics", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("HD Graphics", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Iris", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Radeon Graphics", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Dedicated (not shared) video memory reported by the GPU node, in GB.</summary>
    private static double ReadDedicatedMemoryGb(IEnumerable<ISensor> sensors)
    {
        var total = sensors
            .Where(sensor => sensor.SensorType == SensorType.SmallData && sensor.Value.HasValue)
            .Where(sensor => sensor.Name.Contains("GPU Memory Total", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(sensor => sensor.Value)
            .FirstOrDefault();

        if (total?.Value is not float megabytes || megabytes <= 0)
        {
            return 0;
        }

        return megabytes / 1024d;
    }

    /// <summary>
    /// Hotspot minus edge temperature. A large delta (roughly &gt; 15-20 °C) means the
    /// cooler is not making proper contact with the die (thermal paste/pads or
    /// mounting pressure), which caps the boost clock long before the power limit.
    /// </summary>
    private static double? ComputeTemperatureDelta(string? edgeText, string? hotspotText)
    {
        var edge = ParseTemperature(edgeText);
        var hotspot = ParseTemperature(hotspotText);

        if (!edge.HasValue || !hotspot.HasValue || hotspot.Value < edge.Value)
        {
            return null;
        }

        return Math.Round(hotspot.Value - edge.Value, 1);
    }

    private static double? ParseTemperature(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (char.IsDigit(character) || character == '.' || character == ',')
            {
                builder.Append(character == ',' ? '.' : character);
            }
        }

        return double.TryParse(
            builder.ToString(),
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var value)
            ? value
            : null;
    }

    /// <summary>
    /// Reads the GPU "hot spot" sensor. The hotspot is the temperature the driver
    /// actually throttles on, so it is the number that explains missing boost clocks.
    /// </summary>
    private static string? SelectHotspotTemperatureSensor(IEnumerable<ISensor> sensors)
    {
        var candidate = sensors
            .Where(sensor => sensor.SensorType == SensorType.Temperature && sensor.Value.HasValue)
            .FirstOrDefault(sensor =>
            {
                var name = (sensor.Name ?? string.Empty).Replace(" ", string.Empty);
                return name.Contains("hotspot", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("hotspot", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("junction", StringComparison.OrdinalIgnoreCase);
            });

        return candidate == null ? null : FormatTemperature(candidate.Value);
    }

    /// <summary>
    /// CPU busy percentage computed the same way Task Manager does it:
    /// 100 * (1 - idleDelta / totalDelta) over the time since the previous capture.
    /// </summary>
    private float? ReadWindowsCpuUsage()
    {
        try
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user))
            {
                return null;
            }

            var idleTime = ToUInt64(idle);
            var kernelTime = ToUInt64(kernel);
            var userTime = ToUInt64(user);

            if (!_hasCpuTimeSample)
            {
                _lastIdleTime = idleTime;
                _lastKernelTime = kernelTime;
                _lastUserTime = userTime;
                _hasCpuTimeSample = true;
                return null;
            }

            var idleDelta = idleTime - _lastIdleTime;
            var totalDelta = (kernelTime - _lastKernelTime) + (userTime - _lastUserTime);
            _lastIdleTime = idleTime;
            _lastKernelTime = kernelTime;
            _lastUserTime = userTime;

            if (totalDelta == 0)
            {
                return null;
            }

            var busy = 1d - (idleDelta / (double)totalDelta);
            return (float)Math.Clamp(busy * 100d, 0d, 100d);
        }
        catch
        {
            return null;
        }
    }

    private static ulong ToUInt64(System.Runtime.InteropServices.ComTypes.FILETIME value) =>
        ((ulong)(uint)value.dwHighDateTime << 32) | (uint)value.dwLowDateTime;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(
        out System.Runtime.InteropServices.ComTypes.FILETIME idleTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME kernelTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME userTime);

    /// <summary>
    /// Reads the live GPU core voltage (for example "0,9875 V") from the PRIMARY card.
    /// The settings page shows it next to the stock/profile curve voltages so the user can
    /// see the effect of an applied undervolt without opening Afterburner.
    /// </summary>
    private static string? ReadGpuVoltage(IHardware gpu)
    {
        try
        {
            var voltageSensor = gpu.Sensors
                .Where(sensor => sensor.SensorType == SensorType.Voltage && sensor.Value.HasValue)
                .OrderByDescending(sensor => GetGpuVoltagePriority(sensor.Name))
                .ThenByDescending(sensor => sensor.Value)
                .FirstOrDefault();

            return FormatVoltage(voltageSensor?.Value);
        }
        catch
        {
        }

        return null;
    }

    private static int GetGpuVoltagePriority(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        if (name.Contains("GPU Core Voltage", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Core Voltage", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        if (name.Contains("GPU", StringComparison.OrdinalIgnoreCase) &&
            name.Contains("Voltage", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (name.Contains("Voltage", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return 0;
    }

    private string? CaptureCpuVoltage()
    {
        try
        {
            string? bestCpuNode = null;
            string? bestBoardNode = null;

            foreach (var hardware in _computer.Hardware)
            {
                if (hardware.HardwareType == HardwareType.Cpu)
                {
                    bestCpuNode ??= SelectCpuVoltageSensor(hardware.Sensors, requireCpuRelevance: false);
                }
                else if (hardware.HardwareType == HardwareType.Motherboard)
                {
                    bestBoardNode ??= SelectCpuVoltageSensor(hardware.Sensors, requireCpuRelevance: true);
                }
            }

            return bestCpuNode ?? bestBoardNode;
        }
        catch
        {
        }

        return null;
    }

    private static string? SelectCpuVoltageSensor(IEnumerable<ISensor> sensors, bool requireCpuRelevance)
    {
        var candidates = sensors.Where(sensor => sensor.SensorType == SensorType.Voltage && sensor.Value.HasValue);
        if (requireCpuRelevance)
        {
            candidates = candidates.Where(sensor => IsCpuVoltageCandidate(sensor.Name));
        }

        var voltageSensor = candidates
            .OrderByDescending(sensor => GetCpuVoltagePriority(sensor.Name))
            .ThenByDescending(sensor => sensor.Value)
            .FirstOrDefault();

        return FormatVoltage(voltageSensor?.Value);
    }

    private static bool IsCpuVoltageCandidate(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return name.Contains("VID", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Vcore", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Core Voltage", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("CPU", StringComparison.OrdinalIgnoreCase);
    }

    private static int GetCpuVoltagePriority(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        if (name.Contains("VID", StringComparison.OrdinalIgnoreCase))
        {
            return 4;
        }

        if (name.Contains("Vcore", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Core Voltage", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        if (name.Contains("CPU", StringComparison.OrdinalIgnoreCase) &&
            name.Contains("Voltage", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (name.Contains("Voltage", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return 0;
    }

    /// <summary>
    /// Current CPU clock, averaged over the per-core clock sensors.
    /// LibreHardwareMonitor's aggregate sensors are not used for this: on Ryzen the "Core Max"
    /// sensor reports the highest P-state ratio, which sits at the CPU's rated boost (e.g. 4.20 GHz
    /// for a Ryzen 5 3600) even while every core idles at a few hundred MHz — that made the live
    /// clock look like a fixed spec value. Averaging the core sensors follows the real clock.
    /// </summary>
    private string? CaptureCpuClock()
    {
        try
        {
            foreach (var hardware in _computer.Hardware)
            {
                if (hardware.HardwareType != HardwareType.Cpu)
                {
                    continue;
                }

                var clocks = hardware.Sensors
                    .Where(sensor => sensor.SensorType == SensorType.Clock && sensor.Value.HasValue)
                    .Where(sensor => sensor.Value!.Value > 0)
                    .ToList();

                var coreClocks = clocks
                    .Where(sensor => IsCoreClockSensor(sensor.Name))
                    .Select(sensor => sensor.Value!.Value)
                    .ToList();

                if (coreClocks.Count > 0)
                {
                    return FormatClock((float)coreClocks.Average());
                }

                // No per-core sensors (drivers not loaded / unsupported CPU): best remaining guess.
                var clockSensor = clocks
                    .OrderByDescending(sensor => GetCpuClockPriority(sensor.Name))
                    .ThenByDescending(sensor => sensor.Value)
                    .FirstOrDefault();

                return FormatClock(clockSensor?.Value);
            }
        }
        catch
        {
        }

        return null;
    }

    /// <summary>True for one sensor per core ("Core #1", "CPU Core #1"), not the aggregates.</summary>
    private static bool IsCoreClockSensor(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Contains("Core #", StringComparison.OrdinalIgnoreCase);

    private float? CaptureGpuUsage(IHardware? primaryGpu)
    {
        _gpuName = null;
        try
        {
            if (primaryGpu == null)
            {
                return null;
            }

            _gpuName = primaryGpu.Name;
            return ReadGpuUsage(primaryGpu);
        }
        catch
        {
        }

        return null;
    }

    private static float? ReadGpuUsage(IHardware gpu)
    {
        var usageSensor = gpu.Sensors
            .Where(sensor => sensor.SensorType == SensorType.Load && sensor.Value.HasValue)
            .OrderByDescending(sensor => GetGpuUsagePriority(sensor.Name))
            .FirstOrDefault();

        return usageSensor?.Value;
    }

    private static int GetGpuUsagePriority(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        if (name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("D3D", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        if (name.Contains("GPU", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (name.Contains("Core", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return 0;
    }

    private static string? ReadGpuClock(IHardware gpu)
    {
        try
        {
            var clockSensor = gpu.Sensors
                .Where(sensor => sensor.SensorType == SensorType.Clock && sensor.Value.HasValue)
                .OrderByDescending(sensor => GetGpuClockPriority(sensor.Name))
                .ThenByDescending(sensor => sensor.Value)
                .FirstOrDefault();

            return FormatGpuClock(clockSensor?.Value);
        }
        catch
        {
        }

        return null;
    }

    private static string? ReadGpuMemoryClock(IHardware gpu)
    {
        try
        {
            var sensor = gpu.Sensors
                .Where(sensor => sensor.SensorType == SensorType.Clock &&
                                 sensor.Value.HasValue &&
                                 sensor.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(sensor => sensor.Value)
                .FirstOrDefault();

            return sensor?.Value is float value && value > 0
                ? $"{value:F0} MHz"
                : null;
        }
        catch
        {
        }

        return null;
    }

    private static string? ReadGpuMemoryUsage(IHardware gpu)
    {
        try
        {
            var smallData = gpu.Sensors
                .Where(sensor => sensor.SensorType == SensorType.SmallData && sensor.Value.HasValue)
                .ToList();

            var used = smallData.FirstOrDefault(sensor =>
                sensor.Name.Contains("GPU Memory Used", StringComparison.OrdinalIgnoreCase))?.Value ??
                smallData.FirstOrDefault(sensor =>
                    sensor.Name.Contains("D3D Dedicated Memory Used", StringComparison.OrdinalIgnoreCase))?.Value;
            var total = smallData.FirstOrDefault(sensor =>
                sensor.Name.Contains("GPU Memory Total", StringComparison.OrdinalIgnoreCase))?.Value;

            if (used.HasValue && total.HasValue && total.Value > 0)
            {
                return $"{used.Value / 1024f:F1} / {total.Value / 1024f:F1} GB";
            }

            // An APU/iGPU has no dedicated VRAM of its own — LibreHardwareMonitor reports the
            // shared system-memory counters instead ("D3D Shared Memory ..."). Fall back to those
            // so the integrated GPU still shows a memory figure instead of "—".
            var sharedUsed = smallData.FirstOrDefault(sensor =>
                sensor.Name.Contains("D3D Shared Memory Used", StringComparison.OrdinalIgnoreCase))?.Value;
            var sharedTotal = smallData.FirstOrDefault(sensor =>
                sensor.Name.Contains("D3D Shared Memory Total", StringComparison.OrdinalIgnoreCase))?.Value;

            if (sharedUsed.HasValue && sharedTotal.HasValue && sharedTotal.Value > 0)
            {
                return $"{sharedUsed.Value / 1024f:F1} / {sharedTotal.Value / 1024f:F1} GB";
            }
        }
        catch
        {
        }

        return null;
    }

    private static string? ReadGpuPower(IHardware gpu)
    {
        try
        {
            var sensor = gpu.Sensors
                .Where(sensor => sensor.SensorType == SensorType.Power && sensor.Value.HasValue)
                .OrderByDescending(sensor => GetGpuPowerPriority(sensor.Name))
                .FirstOrDefault();

            return sensor?.Value is float value && value > 0
                ? $"{value:F0} W"
                : null;
        }
        catch
        {
        }

        return null;
    }

    private static int GetGpuPowerPriority(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        if (name.Contains("GPU Package", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        if (name.Contains("GPU Power", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("GPU Board Power", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        return name.Contains("Power", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private static string? ReadGpuFan(IHardware gpu)
    {
        try
        {
            var sensor = gpu.Sensors
                .Where(sensor => sensor.SensorType == SensorType.Fan && sensor.Value.HasValue)
                .OrderByDescending(sensor => sensor.Value)
                .FirstOrDefault();

            return sensor?.Value is float value && value > 0
                ? $"{value:F0} RPM"
                : null;
        }
        catch
        {
        }

        return null;
    }

    /// <summary>
    /// CPU package power from the CPU's own power sensors (AMD "Package", Intel "Package").
    /// Falls back to the aggregate core power when the package sensor is not exposed.
    /// </summary>
    private string? CaptureCpuPower()
    {
        try
        {
            foreach (var hardware in _computer.Hardware)
            {
                if (hardware.HardwareType != HardwareType.Cpu)
                {
                    continue;
                }

                var sensor = hardware.Sensors
                    .Where(sensor => sensor.SensorType == SensorType.Power && sensor.Value.HasValue)
                    .OrderByDescending(sensor => GetCpuPowerPriority(sensor.Name))
                    .FirstOrDefault();

                return sensor?.Value is float value && value > 0
                    ? $"{value:F0} W"
                    : null;
            }
        }
        catch
        {
        }

        return null;
    }

    private static int GetCpuPowerPriority(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        if (name.Contains("Package", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        return name.Contains("Cores", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
    }

    /// <summary>
    /// CPU fan speed. Fans are wired to the motherboard's Super I/O chip, which LibreHardwareMonitor
    /// exposes as a sub-hardware of the motherboard (not on the CPU itself). A sensor labelled "CPU"
    /// is preferred; otherwise the fastest reporting fan channel is used (the CPU cooler is normally
    /// the one spinning hardest, and a board without channel labels only exposes "Fan #n").
    /// </summary>
    private string? CaptureCpuFan()
    {
        try
        {
            var candidates = new List<(string? Name, float Value)>();
            foreach (var hardware in _computer.Hardware)
            {
                CollectFanSensors(hardware, candidates);

                foreach (var subHardware in hardware.SubHardware)
                {
                    CollectFanSensors(subHardware, candidates);
                }
            }

            if (candidates.Count == 0)
            {
                return null;
            }

            var selected = candidates
                .OrderByDescending(candidate => GetCpuFanPriority(candidate.Name))
                .ThenByDescending(candidate => candidate.Value)
                .First();

            return $"{selected.Value:F0} RPM";
        }
        catch
        {
        }

        return null;
    }

    private static void CollectFanSensors(IHardware hardware, List<(string? Name, float Value)> candidates)
    {
        if (hardware.HardwareType is not (HardwareType.Motherboard or HardwareType.SuperIO))
        {
            return;
        }

        foreach (var sensor in hardware.Sensors)
        {
            if (sensor.SensorType == SensorType.Fan && sensor.Value is float value && value > 0)
            {
                candidates.Add((sensor.Name, value));
            }
        }
    }

    private static int GetCpuFanPriority(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        if (name.Contains("CPU", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        return name.Contains("Pump", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
    }

    private double SmoothCpuUsage(double latestValue)
    {
        const double alpha = 0.35;
        if (!_cpuUsageEma.HasValue)
        {
            _cpuUsageEma = latestValue;
            return latestValue;
        }

        _cpuUsageEma = _cpuUsageEma.Value + alpha * (latestValue - _cpuUsageEma.Value);
        return _cpuUsageEma.Value;
    }

    private static string? SelectPreferredTemperatureSensor(IEnumerable<ISensor> sensors, Func<string?, int> prioritySelector)
    {
        var candidate = sensors
            .Where(sensor => sensor.SensorType == SensorType.Temperature && sensor.Value.HasValue)
            .OrderByDescending(sensor => prioritySelector(sensor.Name))
            .FirstOrDefault();

        return candidate == null ? null : FormatTemperature(candidate.Value);
    }

    private static int GetCpuUsagePriority(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        if (name.Contains("Total", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        if (name.Contains("Package", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (name.Contains("CPU", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return 0;
    }

    private static int GetCpuClockPriority(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        if (name.Contains("Core Max", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Max Clock", StringComparison.OrdinalIgnoreCase))
        {
            return 4;
        }

        if (name.Contains("Bus Speed", StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        if (name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Effective Clock", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("CPU", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        if (name.Contains("Clock", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        return 0;
    }

    private static int GetCpuSensorPriority(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        if (name.Contains("Tctl", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        if (name.Contains("Package", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (name.Contains("CPU", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return 0;
    }

    private static int GetGpuSensorPriority(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        if (name.Contains("GPU", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (name.Contains("Core", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return 0;
    }

    private static int GetGpuClockPriority(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        if (name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("GPU Clock", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Graphics", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        if (name.Contains("Clock", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (name.Contains("Memory", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return 0;
    }

    private static string? FormatTemperature(float? value)
    {
        if (!value.HasValue)
        {
            return null;
        }

        return $"{value.Value:F0}°C";
    }

    private static string? FormatVoltage(float? value)
    {
        if (!value.HasValue || value.Value <= 0)
        {
            return null;
        }

        return $"{value.Value:F4} V";
    }

    private static string? FormatClock(float? value)
    {
        if (!value.HasValue || value.Value <= 0)
        {
            return null;
        }

        if (value.Value >= 1000f)
        {
            return $"{value.Value / 1000f:F2} GHz";
        }

        return $"{value.Value:F0} MHz";
    }

    /// <summary>
    /// GPU core clock is always shown in MHz (never GHz) so undervolt/clock tuning can be read
    /// directly off the gaming overlay, the same way tuning tools display it.
    /// </summary>
    private static string? FormatGpuClock(float? value)
    {
        if (!value.HasValue || value.Value <= 0)
        {
            return null;
        }

        return $"{value.Value:F0} MHz";
    }

    private static bool IsGpuHardwareType(HardwareType hardwareType)
    {
        var name = hardwareType.ToString();
        return name.StartsWith("Gpu", StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        try
        {
            _computer.Close();
        }
        catch
        {
        }
    }
}
