using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace IconGrid.Helpers.Monitoring;

internal readonly record struct ProcessWriteCounter(int Pid, long WriteBytes);

/// <summary>
/// Reads the cumulative number of bytes a process has written since it started, using the
/// documented <c>GetProcessIoCounters</c> API (the same source Process Explorer shows as
/// "I/O Writes").
///
/// The value covers all write I/O for the process (files, pipes and sockets), not just C: —
/// isolating a single volume needs ETW. It is used to build a "who writes a lot over time"
/// leaderboard by accumulating deltas between polls.
/// </summary>
internal sealed class ProcessIoReader
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessIoCounters(IntPtr processHandle, out IoCounters ioCounters);

    public IReadOnlyList<ProcessWriteCounter> Read()
    {
        var results = new List<ProcessWriteCounter>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                var handle = OpenProcess(ProcessQueryLimitedInformation, false, process.Id);
                if (handle == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    if (GetProcessIoCounters(handle, out var counters))
                    {
                        results.Add(new ProcessWriteCounter(process.Id, (long)counters.WriteTransferCount));
                    }
                }
                finally
                {
                    CloseHandle(handle);
                }
            }
            catch
            {
                // Process exited or is protected: skip it for this tick.
            }
            finally
            {
                process.Dispose();
            }
        }

        return results;
    }
}
