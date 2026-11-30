// SN30Probe4: call 8BitDo's own readNewSN30Plus (read-only) under three conditions to find what 6.02 needs,
// and save the full 1952-byte profile record as a backup.
//   A) straight after connecting (no Reportstate)
//   B) after Reportstate(1)  (gamepad stream ON, like the app's live button view)
//   C) after Reportstate(0)  (gamepad stream OFF, what the app sends before reading)
// Do not press any buttons while it runs. Output: SN30Probe4.log and SN30Profile_backup_<time>.bin

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

static class SN30Probe4
{
    [DllImport("8BitDoAdvance.dll", EntryPoint = "FindHid")] static extern bool FindHid(ushort vid, ushort pid);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "Open_Hid")] static extern bool OpenHid();
    [DllImport("8BitDoAdvance.dll", EntryPoint = "WriteHidAdvance")] static extern uint Write(byte[] d, uint n);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "ReadHidAdvance")] static extern uint Read(byte[] d, uint n);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "readNewSN30Plus")] static extern bool ReadNewSN30Plus(byte[] record);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "readXcloudFlag")] static extern uint ReadXcloudFlag();

    static StreamWriter log;
    static void L(string s) { Console.WriteLine(s); log.WriteLine(s); log.Flush(); }
    static string Hex(byte[] b, int off, int n)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < n && off + i < b.Length; i++) sb.Append(b[off + i].ToString("X2")).Append(i % 16 == 15 ? "\n      " : " ");
        return sb.ToString().TrimEnd();
    }

    static void Reportstate(uint state)
    {
        var q = new byte[64]; q[0] = 0x81; q[1] = 0x11; q[2] = 0x04; q[3] = 0x07;
        BitConverter.GetBytes(state).CopyTo(q, 7);
        L("  Reportstate(" + state + ") write rc=" + Write(q, 19));
        Thread.Sleep(100);
        Drain();
    }

    static void Drain()
    {
        var b = new byte[64]; int n = 0;
        for (int i = 0; i < 200; i++) { if (Read(b, 64) != 0) break; n++; }
        L("  drained " + n + " queued report(s)");
    }

    static bool saved;
    static void TryRead(string label)
    {
        L(""); L("---- " + label);
        var rec = new byte[1952];
        var sw = Stopwatch.StartNew();
        bool ok = ReadNewSN30Plus(rec);
        sw.Stop();
        L("  readNewSN30Plus = " + ok + "  (" + sw.ElapsedMilliseconds + " ms)");
        if (!ok) return;
        uint flag = BitConverter.ToUInt32(rec, 0); ushort dataLen = BitConverter.ToUInt16(rec, 4);
        L("  flag=0x" + flag.ToString("X8") + "  data_len=" + dataLen + "  sha256=" +
          BitConverter.ToString(SHA256.Create().ComputeHash(rec)).Replace("-", "").ToLowerInvariant());
        L("  first 128 bytes:\n      " + Hex(rec, 0, 128));
        if (!saved)
        {
            string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SN30Profile_backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bin");
            File.WriteAllBytes(f, rec); saved = true;
            L("  saved full record -> " + f);
        }
    }

    static int Main()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        log = new StreamWriter(Path.Combine(dir, "SN30Probe4.log"), true);
        L("==================== SN30Probe4 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====================");
        if (!FindHid(0x2DC8, 0x6002)) { L("SN30 Pro+ (2DC8:6002) not found. Hold B, press Start, keep holding B while plugging in USB, then release B."); return 2; }
        L("Open_Hid = " + OpenHid());
        Drain();

        TryRead("A) no Reportstate sent");
        Reportstate(1);
        TryRead("B) after Reportstate(1) (stream on)");
        Reportstate(0);
        TryRead("C) after Reportstate(0) (stream off)");
        L(""); L("readXcloudFlag = 0x" + ReadXcloudFlag().ToString("X8"));
        Reportstate(1);

        L(""); L("done. Please send SN30Probe4.log.");
        log.Close();
        return 0;
    }
}
