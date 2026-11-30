// SN30Probe: standalone, read-only protocol probe for the SN30 Pro+ (VID 2DC8, PID 6002).
// Put SN30Probe.exe next to 8BitDoAdvance.dll and run it with the controller connected in D-Input mode
// (or let the Ultimate Software switch it once, then close the Ultimate Software).
//
// It only sends requests the official software already sends to read data:
//   - "get version"        81 05 00 21 01
//   - "read block" (cmd 2) in the classic SN30 Pro+ framing and in the newer Pro 2 framing
// It never sends write, platform-change, reboot or firmware commands.
// Output: SN30Probe.log next to the exe (and the console).

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class SN30Probe
{
    [DllImport("8BitDoAdvance.dll", EntryPoint = "FindHid")] static extern bool FindHid(ushort vid, ushort pid);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "Open_Hid")] static extern bool OpenHid();
    [DllImport("8BitDoAdvance.dll", EntryPoint = "WriteHidAdvance")] static extern uint Write(byte[] d, uint n);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "ReadHidAdvance")] static extern uint Read(byte[] d, uint n);

    static StreamWriter log;
    static void L(string s) { Console.WriteLine(s); log.WriteLine(s); log.Flush(); }
    static string Hex(byte[] b, int n)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < n && i < b.Length; i++) sb.Append(b[i].ToString("X2")).Append(i % 16 == 15 ? "  " : " ");
        return sb.ToString().TrimEnd();
    }
    static bool AllZero(byte[] b) { foreach (var x in b) if (x != 0) return false; return true; }

    // Send one 64-byte output report, then collect replies for ~waitMs.
    static int Exchange(string name, byte[] req, int sendLen, int waitMs)
    {
        L("");
        L("---- " + name);
        L("  send (" + sendLen + "): " + Hex(req, sendLen));
        var r = Write(req, (uint)sendLen);
        L("  write rc=" + r + (r == 1 ? " (ok)" : " (FAILED)"));
        int got = 0, timeouts = 0;
        var until = DateTime.Now.AddMilliseconds(waitMs);
        while (DateTime.Now < until)
        {
            var buf = new byte[64];
            uint rc = Read(buf, 64);
            if (rc == 0 && !AllZero(buf)) { got++; L("  recv: " + Hex(buf, 64)); }
            else timeouts++;
        }
        L("  -> " + got + " report(s), " + timeouts + " empty/timeout polls");
        return got;
    }

    static void Drain()
    {
        var buf = new byte[64];
        for (int i = 0; i < 10; i++) { if (Read(buf, 64) != 0) break; }
    }

    // Classic SN30 Pro+ framing (8BitDoAdvance readNewSN30Plus):
    //   81 <hdr+payload+1> 04 | [0]=cmd [8]=chunk [A..B]=total [C..D]=offset
    static byte[] ClassicRead(int total, int offset, int chunk)
    {
        var q = new byte[64]; q[0] = 0x81; q[1] = 0x11; q[2] = 0x04;
        var h = 3; q[h] = 0x02; q[h + 8] = (byte)chunk;
        q[h + 0x0A] = (byte)total; q[h + 0x0B] = (byte)(total >> 8);
        q[h + 0x0C] = (byte)offset; q[h + 0x0D] = (byte)(offset >> 8);
        return q;
    }

    // Newer framing (8BitDoAdvance readPro2 / readUltimate*):
    //   81 <len+1> 04 | u16 cmd, u16 0, u32 chunk, u32 total, u32 offset
    static byte[] NewRead(int total, int offset, int chunk)
    {
        var q = new byte[64]; q[0] = 0x81; q[1] = 0x11; q[2] = 0x04;
        var h = 3; q[h] = 0x02;
        BitConverter.GetBytes((uint)chunk).CopyTo(q, h + 4);
        BitConverter.GetBytes((uint)total).CopyTo(q, h + 8);
        BitConverter.GetBytes((uint)offset).CopyTo(q, h + 12);
        return q;
    }

    static int Main()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        log = new StreamWriter(Path.Combine(dir, "SN30Probe.log"), true);
        L("==================== SN30Probe " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====================");
        L("64-bit process: " + Environment.Is64BitProcess + " (must be False)");
        if (!File.Exists(Path.Combine(dir, "8BitDoAdvance.dll"))) { L("8BitDoAdvance.dll not found next to SN30Probe.exe"); return 1; }

        bool found = FindHid(0x2DC8, 0x6002);
        L("FindHid(2DC8,6002) = " + found);
        if (!found)
        {
            L("SN30 Pro+ not found in D-Input mode (PID 6002). Start it in D-Input mode, or run the Ultimate");
            L("Software once so it switches the controller, close it, then run this probe again.");
            return 2;
        }
        L("Open_Hid = " + OpenHid());
        Drain();

        // 1. Control: version request. Expected reply byte[1] = 0x22 and version at [2..3].
        var ver = new byte[64]; ver[0] = 0x81; ver[1] = 0x05; ver[2] = 0x00; ver[3] = 0x21; ver[4] = 0x01;
        Exchange("version (control; should answer)", ver, 64, 300);

        // 2. Classic profile read, first chunk, as the old DLL sends it (19 bytes), with a long wait.
        Exchange("classic read: total 0x7A0, offset 0, chunk 45 (19-byte write)", ClassicRead(0x7A0, 0, 45), 19, 1500);
        // 3. Same, padded to a full 64-byte report.
        Exchange("classic read: total 0x7A0, offset 0, chunk 45 (64-byte write)", ClassicRead(0x7A0, 0, 45), 64, 1500);
        // 4. Classic small read (the 4-byte flag read used by readXcloudFlag/getflag).
        Exchange("classic read: total 4 (flag)", ClassicRead(4, 0, 4), 19, 1000);
        // 5. Newer framing with the SN30 Pro+ record size.
        Exchange("new-framing read: total 0x7A0", NewRead(0x7A0, 0, 45), 64, 1500);
        // 6. Newer framing with the Pro 2 record size (0x674), in case 6.02 adopted the Pro 2 layout.
        Exchange("new-framing read: total 0x674", NewRead(0x674, 0, 45), 64, 1500);
        // 7. Control again, to confirm the controller is still responsive after the probes.
        Exchange("version again (control)", ver, 64, 300);

        L("");
        L("done. Please send SN30Probe.log.");
        log.Close();
        return 0;
    }
}
