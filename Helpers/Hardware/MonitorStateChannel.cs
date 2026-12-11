using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.Json;

namespace IconGrid.Helpers.Hardware;

/// <summary>
/// Publishes the live hardware snapshot over a named shared-memory buffer instead of a file.
///
/// The elevated monitor agent rewrites the snapshot once per second so the launcher's
/// monitor row and the Hardware page can display live temperatures. Writing that JSON to
/// disk (32 KB per second, ~2.7 GB per day) was by far the largest source of disk writes in
/// the app. The payload now lives in RAM only:
///
/// * the agent publishes into <see cref="MapName"/> (per-session, same pattern as the native
///   FPS shared memory), and
/// * the readers fall back to the (much slower) file, which the agent still refreshes every
///   few seconds so the watchdog heartbeat and older builds keep working.
///
/// Concurrent access uses a single-writer sequence lock: the writer bumps the sequence to an
/// odd value while the payload is being rewritten and to the next even value afterwards, so a
/// reader that observed an odd or changed sequence simply retries and never parses a torn
/// payload.
/// </summary>
internal static class MonitorStateChannel
{
    public const string MapName = @"Local\IconGrid.MonitorState.Live";

    private const uint Magic = 0x49474D53; // "IGMS"
    private const uint Version = 1;

    private const int MagicOffset = 0;
    private const int VersionOffset = 4;
    private const int LengthOffset = 8;
    private const int CapturedTicksOffset = 16;
    private const int SequenceOffset = 24;
    private const int HeaderSize = 32;

    /// <summary>Maximum payload size. The snapshot is ~32 KB today; 256 KB leaves room for SMART detail.</summary>
    private const int PayloadCapacity = 256 * 1024;

    private const int MapSize = HeaderSize + PayloadCapacity;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static MemoryMappedFile? _map;
    private static MemoryMappedViewAccessor? _accessor;
    private static long _sequence;
    private static bool _publishUnavailable;

    /// <summary>
    /// Writes <paramref name="json"/> into the shared buffer. Never throws: a failure only
    /// means the readers use the file fallback.
    /// </summary>
    public static void Publish(string json, DateTime capturedAtUtc)
    {
        if (_publishUnavailable || string.IsNullOrEmpty(json))
        {
            return;
        }

        try
        {
            if (_accessor == null)
            {
                _map = MemoryMappedFile.CreateOrOpen(MapName, MapSize, MemoryMappedFileAccess.ReadWrite);
                _accessor = _map.CreateViewAccessor(0, MapSize, MemoryMappedFileAccess.ReadWrite);
            }

            var bytes = Utf8.GetBytes(json);
            if (bytes.Length > PayloadCapacity)
            {
                // Too large for the channel: the file fallback carries this snapshot.
                return;
            }

            // Odd sequence = a write is in progress.
            _accessor.Write(SequenceOffset, _sequence + 1);
            _accessor.Write(MagicOffset, unchecked((int)Magic));
            _accessor.Write(VersionOffset, unchecked((int)Version));
            _accessor.Write(CapturedTicksOffset, capturedAtUtc.Ticks);
            _accessor.WriteArray(HeaderSize, bytes, 0, bytes.Length);
            _accessor.Write(LengthOffset, bytes.Length);

            // Even sequence = the payload is complete and stable.
            _sequence += 2;
            _accessor.Write(SequenceOffset, _sequence);
        }
        catch
        {
            // Shared memory is best-effort (restricted sessions, capacity, ...). The agent
            // keeps writing the file fallback, so diagnostics and the UI still work.
            _publishUnavailable = true;
        }
    }

    /// <summary>Reads the current payload, or null when the agent has not published yet.</summary>
    public static string? TryReadJson()
    {
        try
        {
            using var map = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read);
            using var accessor = map.CreateViewAccessor(0, MapSize, MemoryMappedFileAccess.Read);

            for (var attempt = 0; attempt < 3; attempt++)
            {
                var sequenceBefore = accessor.ReadInt64(SequenceOffset);
                if (sequenceBefore <= 0 || (sequenceBefore & 1) != 0)
                {
                    continue;
                }

                if (accessor.ReadInt32(MagicOffset) != unchecked((int)Magic) ||
                    accessor.ReadInt32(VersionOffset) != unchecked((int)Version))
                {
                    return null;
                }

                var length = accessor.ReadInt32(LengthOffset);
                if (length <= 0 || length > PayloadCapacity)
                {
                    return null;
                }

                var buffer = new byte[length];
                accessor.ReadArray(HeaderSize, buffer, 0, length);

                var sequenceAfter = accessor.ReadInt64(SequenceOffset);
                if (sequenceBefore != sequenceAfter || (sequenceAfter & 1) != 0)
                {
                    // The agent wrote while we were reading: retry.
                    continue;
                }

                return Utf8.GetString(buffer);
            }
        }
        catch
        {
            // Map not created yet (agent starting) or unreadable: fall back to the file.
        }

        return null;
    }

    /// <summary>
    /// Returns the snapshot JSON from shared memory when available, otherwise from the
    /// <paramref name="stateFilePath"/> fallback file.
    /// </summary>
    public static string? TryReadJson(string stateFilePath)
    {
        var json = TryReadJson();
        if (json != null)
        {
            return json;
        }

        try
        {
            return File.Exists(stateFilePath) ? File.ReadAllText(stateFilePath) : null;
        }
        catch
        {
            return null;
        }
    }

    private static readonly JsonSerializerOptions SnapshotJsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Reads and deserializes the live snapshot: shared memory first, then the fallback file.
    /// Returns null when there is no snapshot or the newest one is older than
    /// <paramref name="maxAge"/> (a dead agent must not freeze the monitor row).
    /// </summary>
    public static HardwareMonitorSnapshot? TryReadSnapshot(string stateFilePath, TimeSpan maxAge)
    {
        try
        {
            var json = TryReadJson();
            if (json == null)
            {
                if (!File.Exists(stateFilePath) ||
                    DateTime.UtcNow - File.GetLastWriteTimeUtc(stateFilePath) > maxAge)
                {
                    return null;
                }

                json = ReadSharedTextFile(stateFilePath);
            }

            var snapshot = JsonSerializer.Deserialize<HardwareMonitorSnapshot>(json, SnapshotJsonOptions);
            if (snapshot == null || DateTime.UtcNow - snapshot.CapturedAtUtc > maxAge)
            {
                return null;
            }

            return snapshot;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Reads a file another process may be replacing at the same time (the agent writes to a
    /// temp file and renames it, so readers must allow both write and delete sharing).
    /// </summary>
    private static string ReadSharedTextFile(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
