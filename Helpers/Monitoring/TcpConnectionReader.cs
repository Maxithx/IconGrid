using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace IconGrid.Helpers.Monitoring;

internal readonly record struct TcpConnection(
    int Pid,
    string LocalAddress,
    int LocalPort,
    string RemoteAddress,
    int RemotePort,
    string State);

/// <summary>
/// Enumerates the active IPv4 TCP connections together with their owning PID using the
/// documented IP Helper API <c>GetExtendedTcpTable</c> (TCP_TABLE_OWNER_PID_ALL).
///
/// This is the "who is talking to the internet" view of the Windows Resource Monitor's
/// Network tab (process, local/remote endpoint, state). It works without elevation.
/// Per-process byte rates are NOT available from this API — those come from an ETW
/// kernel-network session and are a later phase.
/// </summary>
internal sealed class TcpConnectionReader
{
    private const int AfInet = 2;
    private const int TcpTableOwnerPidAll = 5;
    private const uint ErrorInsufficientBuffer = 122;

    private static readonly Dictionary<uint, string> StateNames = new()
    {
        [1] = "CLOSED",
        [2] = "LISTEN",
        [3] = "SYN_SENT",
        [4] = "SYN_RCVD",
        [5] = "ESTAB",
        [6] = "FIN_WAIT1",
        [7] = "FIN_WAIT2",
        [8] = "CLOSE_WAIT",
        [9] = "CLOSING",
        [10] = "LAST_ACK",
        [11] = "TIME_WAIT",
        [12] = "DELETE_TCB",
    };

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref int pdwSize,
        bool bOrder,
        int ulAf,
        int tableClass,
        uint reserved);

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
        public uint OwningPid;
    }

    public IReadOnlyList<TcpConnection> Read()
    {
        var results = new List<TcpConnection>();
        var buffer = IntPtr.Zero;
        try
        {
            // First call sizes the buffer; it returns ERROR_INSUFFICIENT_BUFFER by design.
            int size = 0;
            var result = GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
            if (size <= 0 || (result != ErrorInsufficientBuffer && result != 0))
            {
                return results;
            }

            buffer = Marshal.AllocHGlobal(size);
            result = GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
            if (result != 0)
            {
                return results;
            }

            var count = Marshal.ReadInt32(buffer);
            var rowPointer = IntPtr.Add(buffer, sizeof(int));
            var rowSize = Marshal.SizeOf<MibTcpRowOwnerPid>();

            for (var index = 0; index < count; index++)
            {
                var row = Marshal.PtrToStructure<MibTcpRowOwnerPid>(
                    IntPtr.Add(rowPointer, index * rowSize));

                var state = StateNames.TryGetValue(row.State, out var stateName)
                    ? stateName
                    : row.State.ToString();

                results.Add(new TcpConnection(
                    (int)row.OwningPid,
                    FormatAddress(row.LocalAddr),
                    FormatPort(row.LocalPort),
                    FormatAddress(row.RemoteAddr),
                    FormatPort(row.RemotePort),
                    state));
            }
        }
        catch
        {
            // API unavailable: return what we have (nothing).
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return results;
    }

    private static string FormatAddress(uint address)
    {
        // The API stores IPv4 addresses in network byte order; reading the DWORD on a
        // little-endian machine already yields the four octets in memory order.
        var bytes = BitConverter.GetBytes(address);
        return $"{bytes[0]}.{bytes[1]}.{bytes[2]}.{bytes[3]}";
    }

    private static int FormatPort(uint portField)
    {
        // The port is stored in network byte order in the low 16 bits of the DWORD.
        var low = portField & 0xFFFF;
        return (int)(((low & 0xFF) << 8) | ((low >> 8) & 0xFF));
    }
}
