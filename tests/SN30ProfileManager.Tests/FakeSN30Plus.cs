using System;
using System.Collections.Generic;

namespace SN30Fix.ProfileManager.Tests;

/// <summary>
/// A simulated SN30 Pro+ on firmware 6.02, as observed on real hardware:
/// it streams button reports while the stream is on, always answers the version request, executes Reportstate, and only
/// answers profile reads and writes after a version request that arrived while the stream was paused.
/// </summary>
internal sealed class FakeSN30Plus : IControllerLink
{
    private readonly Queue<byte[]> pending = new();
    private byte[] storedRecord;
    private bool streamOn = true;
    private bool handshakeDone;

    public FakeSN30Plus(byte[]? storedRecord = null)
    {
        this.storedRecord = storedRecord ?? TestRecords.Sample(0x11);
    }

    public bool Connected { get; set; } = true;

    /// <summary>Make the next write appear to succeed but store different bytes (simulates a bad write).</summary>
    public bool CorruptNextWrite { get; set; }

    /// <summary>Make reads fail after this many successful ones (simulates the controller dropping off).</summary>
    public int? ReadsBeforeFailure { get; set; }

    public List<string> Log { get; } = new();

    public byte[] StoredRecord => (byte[])storedRecord.Clone();

    public bool StreamOn => streamOn;

    public bool Connect() => Connected;

    public bool WriteReport(byte[] report, int length)
    {
        if (report[0] == 0x81 && report[1] == 0x05 && report[3] == 0x21)
        {
            Log.Add("version");
            handshakeDone = !streamOn;     // the 6.02 rule: only a version request sent while paused counts
            pending.Enqueue(VersionReply());
            return true;
        }

        if (report[0] == 0x81 && report[2] == 0x04 && report[3] == 0x07)
        {
            streamOn = report[7] != 0;
            Log.Add(streamOn ? "stream on" : "stream off");
            if (handshakeDone)
            {
                pending.Enqueue(Ack(0x07));
            }

            return true;
        }

        Log.Add("unknown report");
        return true;
    }

    public bool TryReadReport(byte[] buffer)
    {
        Array.Clear(buffer, 0, buffer.Length);
        if (pending.Count > 0)
        {
            pending.Dequeue().CopyTo(buffer, 0);
            return true;
        }

        if (streamOn)
        {
            buffer[0] = 0x03;   // idle gamepad state: 03 0F 7F 7F 7F 7F
            buffer[1] = 0x0F;
            buffer[2] = buffer[3] = buffer[4] = buffer[5] = 0x7F;
            return true;
        }

        return false;
    }

    public bool ReadRecord(byte[] record)
    {
        Log.Add("read record");
        if (!handshakeDone || ReadsBeforeFailure == 0)
        {
            return false;
        }

        if (ReadsBeforeFailure.HasValue)
        {
            ReadsBeforeFailure--;
        }

        storedRecord.CopyTo(record, 0);
        return true;
    }

    public bool WriteRecord(byte[] record)
    {
        Log.Add("write record");
        if (!handshakeDone)
        {
            return false;
        }

        storedRecord = (byte[])record.Clone();
        if (CorruptNextWrite)
        {
            storedRecord[100] ^= 0xFF;
            CorruptNextWrite = false;
        }

        return true;
    }

    private static byte[] VersionReply()
    {
        var reply = new byte[ControllerProtocol.ReportLength];
        reply[0] = 0x02;
        reply[1] = 0x22;
        reply[2] = 0x5A;   // 0x025A = 602
        reply[3] = 0x02;
        return reply;
    }

    private static byte[] Ack(byte command)
    {
        var reply = new byte[ControllerProtocol.ReportLength];
        reply[0] = 0x02;
        reply[1] = 0x04;
        reply[2] = 0x04;
        reply[6] = command;
        return reply;
    }
}

internal static class TestRecords
{
    /// <summary>A plausible 1952-byte record: the real header (flag 0xA2FFFFFF, data_len 1946) then a fill pattern.</summary>
    public static byte[] Sample(byte fill)
    {
        var record = new byte[ProfileRecord.Size];
        for (var i = 0; i < record.Length; i++)
        {
            record[i] = (byte)(fill + i);
        }

        BitConverter.GetBytes(0xA2FFFFFFu).CopyTo(record, 0);
        BitConverter.GetBytes((ushort)1946).CopyTo(record, 4);
        return record;
    }
}
