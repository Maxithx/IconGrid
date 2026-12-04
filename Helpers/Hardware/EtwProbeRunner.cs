using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace IconGrid.Helpers.Hardware;

/// <summary>
/// Diagnostic ETW probe: starts a short-lived realtime session, enables the three graphics
/// providers and reports the result codes, then stops the session again.
///
/// <para>This is the only ETW code left in the managed app. The real FPS measurement runs in
/// the native worker (<c>IconGridFpsAgent.exe</c>); the probe exists so the FPS setup page and
/// the installer can prove whether Windows currently allows ETW tracing (elevated process or
/// membership of "Performance Log Users") instead of guessing from group membership.</para>
///
/// <para>The output format (<c>[EtwProbe] ... =&gt; &lt;code&gt;</c>) is parsed by
/// <see cref="FpsSetupService"/> and by <c>installer/icongrid-fps-setup.ps1</c>; keep it
/// stable.</para>
/// </summary>
internal static class EtwProbeRunner
{
    private const string ProbeSessionNamePrefix = "FPSOverlay_ETW_IconGrid_UIProbe_";
    private const uint EventTraceControlStop = 1;
    private const ulong DxgKrnlKeywordPresent = 0x8000000;
    private const ulong DxgKrnlKeywordBase = 0x1;
    private const uint ProcessTraceModeRealTime = 0x00000100;
    private const uint ProcessTraceModeEventRecord = 0x10000000;
    private const uint EventControlCodeEnableProvider = 1;
    private const byte TraceLevelInformation = 4;
    private const uint EventTraceRealTimeMode = 0x00000100;
    private const uint WnodeFlagTracedGuid = 0x00020000;
    private const ulong InvalidTraceHandle = ulong.MaxValue;

    private static readonly Guid DxgiProvider = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9Provider = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private static readonly Guid DxgKrnlProvider = new("802EC45A-1E99-4B83-9920-87C98277BA9D");

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void EventRecordCallback([In] ref EventRecord eventRecord);

    [DllImport("advapi32.dll", CharSet = CharSet.Ansi)]
    private static extern uint StartTrace(out ulong sessionHandle, string sessionName, IntPtr properties);

    [DllImport("advapi32.dll", EntryPoint = "ControlTraceA", CharSet = CharSet.Ansi)]
    private static extern uint ControlTrace(ulong sessionHandle, string? sessionName, IntPtr properties, uint controlCode);

    [DllImport("advapi32.dll")]
    private static extern uint EnableTraceEx2(
        ulong traceHandle, [In] ref Guid providerId, uint controlCode, byte level,
        ulong matchAnyKeyword, ulong matchAllKeyword, uint timeout, IntPtr enableParameters);

    [DllImport("advapi32.dll", CharSet = CharSet.Ansi)]
    private static extern ulong OpenTrace([In, Out] ref EventTraceLogfile logFile);

    [DllImport("advapi32.dll")]
    private static extern uint CloseTrace(ulong traceHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out SafeFileHandle tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(SafeHandle tokenHandle, int tokenInformationClass, IntPtr tokenInformation, int tokenInformationLength, out int returnLength);

    /// <summary>
    /// Runs the probe and returns the human-readable log block (one line per step).
    /// Expected failures are reported through the return codes, not exceptions.
    /// </summary>
    public static string RunStartupProbe(Action<string>? log = null)
    {
        var lines = new List<string>();
        var sessionName = ProbeSessionNamePrefix + Environment.ProcessId;

        void Write(string message)
        {
            lines.Add(message);
            log?.Invoke(message);
        }

        Write($"[EtwProbe] PID={Environment.ProcessId} Elevated={IsCurrentProcessElevated()} Integrity={GetCurrentIntegrityLevel()} SessionName={sessionName}");

        var size = Marshal.SizeOf<EventTraceProperties>() + 256;
        var buffer = Marshal.AllocHGlobal(size);
        ulong sessionHandle = 0;
        ulong traceHandle = InvalidTraceHandle;

        try
        {
            InitializeSessionProperties(buffer, size, sessionName);
            try
            {
                var stopHr = ControlTrace(0, sessionName, buffer, EventTraceControlStop);
                Write($"[EtwProbe] ControlTrace(stop-existing) => {stopHr}");
            }
            catch (Exception ex)
            {
                Write($"[EtwProbe] ControlTrace(stop-existing) threw: {ex.Message}");
            }

            InitializeSessionProperties(buffer, size, sessionName);
            var startHr = StartTrace(out sessionHandle, sessionName, buffer);
            Write($"[EtwProbe] StartTrace => {startHr}");
            if (startHr != 0)
            {
                return string.Join(Environment.NewLine, lines);
            }

            var dxgKrnlProvider = DxgKrnlProvider;
            var dxgKrnlHr = EnableTraceEx2(sessionHandle, ref dxgKrnlProvider, EventControlCodeEnableProvider, TraceLevelInformation,
                DxgKrnlKeywordPresent | DxgKrnlKeywordBase, 0, 0, IntPtr.Zero);
            Write($"[EtwProbe] EnableTraceEx2(DxgKrnl) => {dxgKrnlHr}");

            var dxgiProvider = DxgiProvider;
            var dxgiHr = EnableTraceEx2(sessionHandle, ref dxgiProvider, EventControlCodeEnableProvider, TraceLevelInformation, 0, 0, 0, IntPtr.Zero);
            Write($"[EtwProbe] EnableTraceEx2(DXGI) => {dxgiHr}");

            var d3d9Provider = D3D9Provider;
            var d3d9Hr = EnableTraceEx2(sessionHandle, ref d3d9Provider, EventControlCodeEnableProvider, TraceLevelInformation, 0, 0, 0, IntPtr.Zero);
            Write($"[EtwProbe] EnableTraceEx2(D3D9) => {d3d9Hr}");

            var logFile = new EventTraceLogfile
            {
                LoggerName = sessionName,
                ProcessTraceMode = ProcessTraceModeRealTime | ProcessTraceModeEventRecord
            };

            traceHandle = OpenTrace(ref logFile);
            Write($"[EtwProbe] OpenTrace => {(traceHandle == InvalidTraceHandle ? "INVALID" : traceHandle.ToString())}");

            return string.Join(Environment.NewLine, lines);
        }
        finally
        {
            if (traceHandle != 0 && traceHandle != InvalidTraceHandle)
            {
                CloseTrace(traceHandle);
            }

            if (sessionHandle != 0)
            {
                InitializeSessionProperties(buffer, size, sessionName);
                try
                {
                    var stopHr = ControlTrace(sessionHandle, sessionName, buffer, EventTraceControlStop);
                    Write($"[EtwProbe] ControlTrace(stop-own) => {stopHr}");
                }
                catch (Exception ex)
                {
                    Write($"[EtwProbe] ControlTrace(stop-own) threw: {ex.Message}");
                }
            }

            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void InitializeSessionProperties(IntPtr buffer, int size, string sessionName)
    {
        var zero = new byte[size];
        Marshal.Copy(zero, 0, buffer, size);

        var props = new EventTraceProperties
        {
            Wnode = new WnodeHeader
            {
                BufferSize = (uint)size,
                Flags = WnodeFlagTracedGuid,
                ClientContext = 1
            },
            LogFileMode = EventTraceRealTimeMode,
            LoggerNameOffset = (uint)Marshal.SizeOf<EventTraceProperties>()
        };

        Marshal.StructureToPtr(props, buffer, false);
        var namePtr = IntPtr.Add(buffer, (int)props.LoggerNameOffset);
        Marshal.Copy(Encoding.ASCII.GetBytes(sessionName + "\0"), 0, namePtr, sessionName.Length + 1);
    }

    private static bool IsCurrentProcessElevated()
    {
        try
        {
            return GetCurrentIntegrityLevel() is "High" or "System";
        }
        catch
        {
            return false;
        }
    }

    private static string GetCurrentIntegrityLevel()
    {
        const uint tokenQuery = 0x0008;
        const int tokenIntegrityLevel = 25;

        if (!OpenProcessToken(Process.GetCurrentProcess().Handle, tokenQuery, out var tokenHandle))
        {
            return $"Unknown(OpenProcessToken:{Marshal.GetLastWin32Error()})";
        }

        using (tokenHandle)
        {
            GetTokenInformation(tokenHandle, tokenIntegrityLevel, IntPtr.Zero, 0, out var size);
            if (size <= 0)
            {
                return "Unknown";
            }

            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (!GetTokenInformation(tokenHandle, tokenIntegrityLevel, buffer, size, out _))
                {
                    return $"Unknown(GetTokenInformation:{Marshal.GetLastWin32Error()})";
                }

                var tokenLabel = Marshal.PtrToStructure<TOKEN_MANDATORY_LABEL>(buffer);
                if (tokenLabel.Label.Sid == IntPtr.Zero)
                {
                    return "Unknown";
                }

                var sid = tokenLabel.Label.Sid;
                var sidCount = Marshal.ReadByte(sid, 1);
                if (sidCount <= 0)
                {
                    return "Unknown";
                }

                var subAuthority = Marshal.ReadInt32(sid, 8 + ((sidCount - 1) * 4));

                return subAuthority switch
                {
                    >= 0x00004000 => "System",
                    >= 0x00003000 => "High",
                    >= 0x00002000 => "Medium",
                    >= 0x00001000 => "Low",
                    _ => $"RID:{subAuthority}"
                };
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WnodeHeader { public uint BufferSize, ProviderId; public ulong HistoricalContext; public long TimeStamp; public Guid Guid; public uint ClientContext, Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventTraceProperties { public WnodeHeader Wnode; public uint BufferSize, MinimumBuffers, MaximumBuffers, MaximumFileSize, LogFileMode, FlushTimer, EnableFlags; public int AgeLimit; public uint NumberOfBuffers, FreeBuffers, EventsLost, BuffersWritten, LogBuffersLost, RealTimeBuffersLost; public IntPtr LoggerThreadId; public uint LogFileNameOffset, LoggerNameOffset; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct EventTraceLogfile { public string? LogFileName, LoggerName; public long CurrentTime; public uint BuffersRead, ProcessTraceMode; public EventTrace CurrentEvent; public TraceLogfileHeader LogfileHeader; public IntPtr BufferCallback, BufferSize2, Filled, EventsLost2; public EventRecordCallback? EventRecordCallback; public uint IsKernelTrace; public IntPtr Context; }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventTrace { public EventTraceHeader Header; public uint InstanceId, ParentInstanceId; public Guid ParentGuid; public IntPtr MofData; public uint MofLength, ClientContext; }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventTraceHeader { public ushort Size, FieldTypeFlags; public uint VersionThreadId, ProcessId; public long TimeStamp; public Guid Guid; public uint KernelTime, UserTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TraceLogfileHeader { public uint BufferSize, Version, ProviderVersion, NumberOfProcessors; public long EndTime; public uint TimerResolution, MaximumFileSize, LogFileMode, BuffersWritten; public Guid LogInstanceGuid; public string? LoggerName, LogFileName; public TimeZoneInformation TimeZone; public long BootTime, PerfFreq, StartTime; public uint ReservedFlags, BuffersLost; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TimeZoneInformation { public int Bias; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string StandardName; public System.Runtime.InteropServices.ComTypes.FILETIME StandardDate; public int StandardBias; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DaylightName; public System.Runtime.InteropServices.ComTypes.FILETIME DaylightDate; public int DaylightBias; }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventRecord { public EventHeader EventHeader; public EtwBufferContext BufferContext; public ushort ExtendedDataCount, UserDataLength; public IntPtr ExtendedData, UserData, UserContext; }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventHeader { public ushort Size, HeaderType, Flags, EventProperty; public uint ThreadId, ProcessId; public long TimeStamp; public Guid ProviderId; public EventDescriptor EventDescriptor; public ulong ProcessorTime; public Guid ActivityId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventDescriptor { public ushort Id; public byte Version, Channel, Level, Opcode; public ushort Task; public ulong Keyword; }

    [StructLayout(LayoutKind.Sequential)]
    private struct EtwBufferContext { public ushort ProcessorIndex, LoggerId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_MANDATORY_LABEL
    {
        public SID_AND_ATTRIBUTES Label;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SID_AND_ATTRIBUTES
    {
        public IntPtr Sid;
        public int Attributes;
    }
}
