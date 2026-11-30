// SN30Probe5: test the "wrong length byte" theory and, if it holds, read the full profile record.
//   1. Reportstate(0)
//   2. DLL-style read request  : 81 3E 04 | hdr | 45 x 0xCC   (what 8BitDoAdvance.dll sends)
//   3. Correct read request    : 81 11 04 | hdr               (header only)
//   4. If 3 is answered: read all 0x7A0 bytes in 45-byte chunks and save SN30Profile_backup_<time>.bin
//   5. Reportstate(1)
// Read-only. Do not press buttons while it runs. Output: SN30Probe5.log

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

static class SN30Probe5
{
    [DllImport("8BitDoAdvance.dll", EntryPoint = "FindHid")] static extern bool FindHid(ushort vid, ushort pid);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "Open_Hid")] static extern bool OpenHid();
    [DllImport("8BitDoAdvance.dll", EntryPoint = "WriteHidAdvance")] static extern uint Write(byte[] d, uint n);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "ReadHidAdvance")] static extern uint Read(byte[] d, uint n);

    const int TOTAL = 0x7A0, CHUNK = 45;
    static StreamWriter log;
    static void L(string s) { Console.WriteLine(s); log.WriteLine(s); log.Flush(); }
    static string Hex(byte[] b, int off, int n)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < n && off + i < b.Length; i++) sb.Append(b[off + i].ToString("X2")).Append(i % 16 == 15 ? "\n      " : " ");
        return sb.ToString().TrimEnd();
    }

    static void Drain() { var b = new byte[64]; for (int i = 0; i < 300; i++) if (Read(b, 64) != 0) break; }

    static byte[] Header(byte cmd, int chunk, int total, int offset)
    {
        var h = new byte[16]; h[0] = cmd; h[8] = (byte)chunk;
        h[0x0A] = (byte)total; h[0x0B] = (byte)(total >> 8);
        h[0x0C] = (byte)offset; h[0x0D] = (byte)(offset >> 8);
        return h;
    }

    // Packet = 81 <len+1> 04 <payload(len)>
    static byte[] Packet(byte[] payload)
    {
        var q = new byte[64]; q[0] = 0x81; q[1] = (byte)(payload.Length + 1); q[2] = 0x04;
        Array.Copy(payload, 0, q, 3, payload.Length);
        return q;
    }

    // Wait for a reply 02 04 04 .. .. .. <cmd> 00 00 00 ...; returns the 64-byte report or null.
    static byte[] WaitReply(byte cmd, int tries)
    {
        for (int i = 0; i < tries; i++)
        {
            var b = new byte[64];
            if (Read(b, 64) != 0) continue;
            if (b[0] == 0x02 && b[1] == 0x04 && b[2] == 0x04 && b[6] == cmd && b[7] == 0 && b[8] == 0 && b[9] == 0) return b;
        }
        return null;
    }

    static void Reportstate(uint s)
    {
        var h = new byte[16]; h[0] = 0x07; BitConverter.GetBytes(s).CopyTo(h, 4);
        Write(Packet(h), 19);
        var r = WaitReply(0x07, 10);
        L("Reportstate(" + s + ") ack=" + (r != null));
        Thread.Sleep(50); Drain();
    }

    static int Main()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        log = new StreamWriter(Path.Combine(dir, "SN30Probe5.log"), true);
        L("==================== SN30Probe5 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====================");
        if (!FindHid(0x2DC8, 0x6002)) { L("SN30 Pro+ (2DC8:6002) not found."); return 2; }
        L("Open_Hid = " + OpenHid());
        Drain();
        Reportstate(0);

        // DLL-style request (wrong length, 0xCC filler like the debug-built DLL's uninitialised stack)
        var dllStyle = new byte[16 + CHUNK];
        Array.Copy(Header(0x02, CHUNK, TOTAL, 0), dllStyle, 16);
        for (int i = 16; i < dllStyle.Length; i++) dllStyle[i] = 0xCC;
        var p = Packet(dllStyle);
        L(""); L("---- DLL-style read (81 3E 04 ...): write rc=" + Write(p, (uint)(dllStyle.Length + 3)));
        var r1 = WaitReply(0x02, 20);
        L("  reply: " + (r1 == null ? "NONE" : Hex(r1, 0, 64)));
        Drain();

        // Correct request
        p = Packet(Header(0x02, CHUNK, TOTAL, 0));
        L(""); L("---- correct read (81 11 04 ...): write rc=" + Write(p, 19));
        var r2 = WaitReply(0x02, 20);
        L("  reply: " + (r2 == null ? "NONE" : Hex(r2, 0, 64)));
        Drain();

        if (r2 != null)
        {
            L(""); L("---- full read with correct requests");
            var rec = new byte[TOTAL];
            int off = 0, fails = 0;
            while (off < TOTAL && fails < 10)
            {
                int want = Math.Min(CHUNK, TOTAL - off);
                Write(Packet(Header(0x02, want, TOTAL, off)), 19);
                var r = WaitReply(0x02, 20);
                int got = r == null ? 0 : r[10];
                int echoedOff = r == null ? -1 : (r[14] | (r[15] << 8));
                if (r == null || got == 0 || echoedOff != off) { fails++; L("  offset " + off + ": retry (reply " + (r == null ? "none" : "len " + got + " off " + echoedOff) + ")"); Drain(); continue; }
                Array.Copy(r, 18, rec, off, Math.Min(got, TOTAL - off));
                off += got; fails = 0;
            }
            if (off >= TOTAL)
            {
                string sha = BitConverter.ToString(SHA256.Create().ComputeHash(rec)).Replace("-", "").ToLowerInvariant();
                string f = Path.Combine(dir, "SN30Profile_backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bin");
                File.WriteAllBytes(f, rec);
                L("  OK: read " + TOTAL + " bytes. flag=0x" + BitConverter.ToUInt32(rec, 0).ToString("X8") +
                  " data_len=" + BitConverter.ToUInt16(rec, 4) + " gamepad_mode@? see file");
                L("  sha256=" + sha);
                L("  saved -> " + f);
                L("  first 96 bytes:\n      " + Hex(rec, 0, 96));
            }
            else L("  FAILED at offset " + off);
        }

        L("");
        Reportstate(1);
        L("done.");
        log.Close();
        return 0;
    }
}
