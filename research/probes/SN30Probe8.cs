// SN30Probe8: like Probe5, but waits for replies by TIME (scanning past queued gamepad reports), sends the
// version request first (as Probe3 did), and logs how many gamepad reports arrive in each window.
//   1. Reportstate(0)
//   2. DLL-style read request  : 81 3E 04 | hdr | 45 x 0xCC   (what 8BitDoAdvance.dll sends)
//   3. Correct read request    : 81 11 04 | hdr               (header only)
//   4. If 3 is answered: read all 0x7A0 bytes in 45-byte chunks and save SN30Profile_backup_<time>.bin
//   5. Reportstate(1)
// Read-only. Do not press buttons while it runs. Output: SN30Probe8.log

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

static class SN30Probe8
{
    [DllImport("8BitDoAdvance.dll", EntryPoint = "FindHid")] static extern bool FindHid(ushort vid, ushort pid);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "Open_Hid")] static extern bool OpenHid();
    [DllImport("8BitDoAdvance.dll", EntryPoint = "WriteHidAdvance")] static extern uint Write(byte[] d, uint n);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "readNewSN30Plus")] static extern bool NativeRead(byte[] rec);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "ReadHidAdvance")] static extern uint Read(byte[] d, uint n);

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetFeature(IntPtr h, byte[] buf, int len);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetInputReport(IntPtr h, byte[] buf, int len);
    [DllImport("hid.dll")] static extern bool HidD_GetAttributes(IntPtr h, ref HIDD_ATTRIBUTES a);
    [StructLayout(LayoutKind.Sequential)] struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID, ProductID, VersionNumber; }
    [StructLayout(LayoutKind.Sequential)] struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int Flags; public IntPtr Reserved; }
    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA o);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA d, IntPtr o, int n, out int req, IntPtr di);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)] static extern IntPtr CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);


    const int TOTAL = 0x7A0, CHUNK = 45;
    static StreamWriter log;
    static void L(string s) { Console.WriteLine(s); log.WriteLine(s); log.Flush(); }
    static string Hex(byte[] b, int off, int n)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < n && off + i < b.Length; i++) sb.Append(b[off + i].ToString("X2")).Append(i % 16 == 15 ? "\n      " : " ");
        return sb.ToString().TrimEnd();
    }

    static string FindPath()
    {
        Guid g; HidD_GetHidGuid(out g);
        IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
        var did = new SP_DEVICE_INTERFACE_DATA(); did.cbSize = Marshal.SizeOf(did);
        for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref did); i++)
        {
            int need; SetupDiGetDeviceInterfaceDetail(set, ref did, IntPtr.Zero, 0, out need, IntPtr.Zero);
            IntPtr det = Marshal.AllocHGlobal(need);
            Marshal.WriteInt32(det, IntPtr.Size == 8 ? 8 : 4 + Marshal.SystemDefaultCharSize);
            string path = null;
            if (SetupDiGetDeviceInterfaceDetail(set, ref did, det, need, out need, IntPtr.Zero))
                path = Marshal.PtrToStringAuto(new IntPtr(det.ToInt64() + 4));
            Marshal.FreeHGlobal(det);
            if (path != null && path.IndexOf("vid_2dc8&pid_6002", StringComparison.OrdinalIgnoreCase) >= 0) return path;
        }
        return null;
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

    static int lastPad;
    // Wait up to ms for a reply 02 04 04 .. .. .. <cmd> 00 00 00 (or 02 22 for version when cmd==0x21).
    static byte[] WaitReply(byte cmd, int ms)
    {
        lastPad = 0;
        var until = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < until)
        {
            var b = new byte[64];
            if (Read(b, 64) != 0) continue;
            if (b[0] == 0x03) { lastPad++; continue; }
            if (cmd == 0x21 && b[0] == 0x02 && b[1] == 0x22) return b;
            if (b[0] == 0x02 && b[1] == 0x04 && b[2] == 0x04 && b[6] == cmd && b[7] == 0 && b[8] == 0 && b[9] == 0) return b;
            L("  (unmatched report: " + Hex(b, 0, 20) + ")");
        }
        return null;
    }

    static void Count(string what, int ms)
    {
        int pad = 0; var until = DateTime.Now.AddMilliseconds(ms); var b = new byte[64];
        while (DateTime.Now < until) if (Read(b, 64) == 0 && b[0] == 0x03) pad++;
        L("[" + what + "] " + pad + " gamepad reports in " + ms + " ms");
    }

    static void Reportstate(uint s)
    {
        var h = new byte[16]; h[0] = 0x07; BitConverter.GetBytes(s).CopyTo(h, 4);
        Write(Packet(h), 19);
        var r = WaitReply(0x07, 800);
        L("Reportstate(" + s + ") ack=" + (r != null) + "  (" + lastPad + " gamepad reports seen while waiting)");
    }

    static bool backedUp;
    static byte[] Ver() { var v = new byte[64]; v[0] = 0x81; v[1] = 0x05; v[3] = 0x21; v[4] = 0x01; return v; }
    static bool OneRead(string label)
    {
        Write(Packet(Header(0x02, CHUNK, TOTAL, 0)), 19);
        var r = WaitReply(0x02, 800);
        L(label + ": " + (r == null ? "NONE" : Hex(r, 0, 24)));
        return r != null;
    }

    static bool FullRead()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        L("---- full read");
        var rec = new byte[TOTAL];
        int off = 0, fails = 0;
        while (off < TOTAL && fails < 10)
        {
            int want = Math.Min(CHUNK, TOTAL - off);
            Write(Packet(Header(0x02, want, TOTAL, off)), 19);
            var r = WaitReply(0x02, 800);
            int got = r == null ? 0 : r[10];
            int echoedOff = r == null ? -1 : (r[14] | (r[15] << 8));
            if (r == null || got == 0 || echoedOff != off) { fails++; L("  offset " + off + ": retry"); continue; }
            Array.Copy(r, 18, rec, off, Math.Min(got, TOTAL - off));
            off += got; fails = 0;
        }
        if (off < TOTAL) { L("  FAILED at offset " + off); return false; }
        string sha = BitConverter.ToString(SHA256.Create().ComputeHash(rec)).Replace("-", "").ToLowerInvariant();
        string f = Path.Combine(dir, "SN30Profile_backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bin");
        File.WriteAllBytes(f, rec); backedUp = true;
        L("  OK " + TOTAL + " bytes  flag=0x" + BitConverter.ToUInt32(rec, 0).ToString("X8") + " data_len=" + BitConverter.ToUInt16(rec, 4));
        L("  sha256=" + sha); L("  saved -> " + f);
        return true;
    }

    static int Main()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        log = new StreamWriter(Path.Combine(dir, "SN30Probe8.log"), true);
        L("==================== SN30Probe8 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====================");
        if (!FindHid(0x2DC8, 0x6002)) { L("SN30 Pro+ (2DC8:6002) not found."); return 2; }
        L("Open_Hid = " + OpenHid());

        L(""); L("================ 1) fresh session, stream never turned on");
        Count("stream at start (expect 0 after a fresh plug-in)", 300);
        Write(Ver(), 64); var vr = WaitReply(0x21, 800);
        L("version reply: " + (vr == null ? "NONE" : Hex(vr, 0, 12)));
        Reportstate(0);
        bool a = OneRead("1a correct read chunk 0");
        if (a) FullRead();

        L(""); L("================ 2) wrong-length theory (still stream off)");
        var dllStyle = new byte[16 + CHUNK];
        Array.Copy(Header(0x02, CHUNK, TOTAL, 0), dllStyle, 16);
        for (int i = 16; i < dllStyle.Length; i++) dllStyle[i] = 0xCC;
        Write(Packet(dllStyle), (uint)(dllStyle.Length + 3));
        var r1 = WaitReply(0x02, 800);
        L("2a DLL-style read (81 3E 04): " + (r1 == null ? "NONE" : Hex(r1, 0, 24)));
        OneRead("2b correct read again");
        var rec = new byte[TOTAL];
        var t0 = DateTime.Now; bool nat = NativeRead(rec);
        L("2c 8BitDo readNewSN30Plus = " + nat + " (" + (int)(DateTime.Now - t0).TotalMilliseconds + " ms)" +
          (nat ? " flag=0x" + BitConverter.ToUInt32(rec, 0).ToString("X8") : ""));
        OneRead("2d correct read again");

        L(""); L("================ 3) stream-on theory");
        Reportstate(1);
        Count("stream after Reportstate(1)", 300);
        Reportstate(0);
        Count("stream after Reportstate(0)", 300);
        OneRead("3a correct read after stream was turned on and off");
        Write(Ver(), 64); vr = WaitReply(0x21, 800);
        L("3b version reply: " + (vr == null ? "NONE" : Hex(vr, 0, 12)));

        L(""); L("leaving the stream ON as the app would expect:");
        Reportstate(1);
        L("done.");
        log.Close();
        return 0;
    }
}
