// SN30Probe3: does firmware 6.02 obey Reportstate (cmd 07 = pause/resume gamepad reports), and does the
// profile read answer once the gamepad stream is paused? Commands used are ones the official app sends on connect.
// Same rules as SN30Probe: only the version request and the read-block (cmd 2) request are sent.
// Start the controller in D-Input mode (hold B, press Start, keep holding B while plugging in USB),
// put this exe next to 8BitDoAdvance.dll, run it. Output: SN30Probe3.log.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

static class SN30Probe3
{
    [DllImport("8BitDoAdvance.dll", EntryPoint = "FindHid")] static extern bool FindHid(ushort vid, ushort pid);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "Open_Hid")] static extern bool OpenHid();
    [DllImport("8BitDoAdvance.dll", EntryPoint = "WriteHidAdvance")] static extern uint Write(byte[] d, uint n);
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

    static StreamWriter log;
    static void L(string s) { Console.WriteLine(s); log.WriteLine(s); log.Flush(); }
    static string Hex(byte[] b, int n)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < n && i < b.Length; i++) sb.Append(b[i].ToString("X2")).Append(i % 16 == 15 ? "  " : " ");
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

    static IntPtr fh;   // our own handle, for feature / get-input-report requests

    // Poll feature reports and on-demand input reports for several report IDs.
    static void PollSideChannels(string when)
    {
        foreach (byte id in new byte[] { 0x02, 0x04, 0x81, 0x01, 0x00 })
        {
            var f = new byte[64]; f[0] = id;
            bool ok = HidD_GetFeature(fh, f, 64);
            int err = Marshal.GetLastWin32Error();
            L("  [" + when + "] GetFeature(id=" + id.ToString("X2") + ") " + (ok ? "OK : " + Hex(f, 64) : "failed err=" + err));
        }
        foreach (byte id in new byte[] { 0x02, 0x04 })
        {
            var f = new byte[64]; f[0] = id;
            bool ok = HidD_GetInputReport(fh, f, 64);
            int err = Marshal.GetLastWin32Error();
            L("  [" + when + "] GetInputReport(id=" + id.ToString("X2") + ") " + (ok ? "OK : " + Hex(f, 64) : "failed err=" + err));
        }
    }

    // Send a request; log every interrupt-IN report that is NOT a plain gamepad state report (id 03),
    // and a count of the gamepad reports. Then poll side channels.
    static void Exchange(string name, byte[] req, int sendLen, int waitMs)
    {
        L(""); L("---- " + name);
        L("  send (" + sendLen + "): " + Hex(req, sendLen));
        L("  write rc=" + Write(req, (uint)sendLen));
        int pad = 0; var seen = new HashSet<string>();
        var until = DateTime.Now.AddMilliseconds(waitMs);
        while (DateTime.Now < until)
        {
            var buf = new byte[64];
            if (Read(buf, 64) != 0) continue;
            if (buf[0] == 0x03) { pad++; continue; }
            string h = Hex(buf, 64);
            if (seen.Add(h)) L("  recv: " + h);
        }
        L("  (" + pad + " gamepad-state reports [id 03] not shown)");
    }


    // Simple command: 81 11 04 | [0]=cmd, u32 arg at [4]  (same as 8BitDoAdvance sendSimple)
    static byte[] Cmd(byte cmd, uint arg)
    {
        var q = new byte[64]; q[0] = 0x81; q[1] = 0x11; q[2] = 0x04; q[3] = cmd;
        BitConverter.GetBytes(arg).CopyTo(q, 3 + 4);
        return q;
    }

    static void Count(string name, int ms)
    {
        int pad = 0, other = 0, empty = 0;
        var until = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < until)
        {
            var buf = new byte[64];
            if (Read(buf, 64) != 0) { empty++; continue; }
            if (buf[0] == 0x03) pad++; else { other++; L("  other: " + Hex(buf, 64)); }
        }
        L(""); L("---- " + name + ": " + pad + " gamepad reports, " + other + " other, " + empty + " empty polls in " + ms + " ms");
    }

    static byte[] ClassicRead(int total, int offset, int chunk)
    {
        var q = new byte[64]; q[0] = 0x81; q[1] = 0x11; q[2] = 0x04;
        q[3] = 0x02; q[3 + 8] = (byte)chunk;
        q[3 + 0x0A] = (byte)total; q[3 + 0x0B] = (byte)(total >> 8);
        q[3 + 0x0C] = (byte)offset; q[3 + 0x0D] = (byte)(offset >> 8);
        return q;
    }

    static int Main()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        log = new StreamWriter(Path.Combine(dir, "SN30Probe3.log"), true);
        L("==================== SN30Probe3 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====================");
        if (!FindHid(0x2DC8, 0x6002)) { L("SN30 Pro+ (2DC8:6002) not found. Hold B, press Start, keep holding B while plugging in USB."); return 2; }
        L("Open_Hid = " + OpenHid());
        string path = FindPath();
        L("path = " + path);
        fh = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        L("own handle = " + (fh == new IntPtr(-1) ? "FAILED err=" + Marshal.GetLastWin32Error() : "ok"));
        if (fh == new IntPtr(-1)) fh = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);

        var ver = new byte[64]; ver[0] = 0x81; ver[1] = 0x05; ver[3] = 0x21; ver[4] = 0x01;
        Count("baseline stream", 500);
        Exchange("version (control)", ver, 64, 300);
        Exchange("Reportstate(0): cmd 07 arg 0 (pause gamepad reports?)", Cmd(0x07, 0), 19, 600);
        Count("stream after Reportstate(0)", 500);
        Exchange("classic read: flag (total 4)", ClassicRead(4, 0, 4), 19, 1000);
        Exchange("classic read: record chunk 0", ClassicRead(0x7A0, 0, 45), 19, 1000);
        Exchange("version (control, stream paused?)", ver, 64, 300);
        Exchange("Reportstate(1): cmd 07 arg 1 (resume)", Cmd(0x07, 1), 19, 300);
        Count("stream after Reportstate(1)", 500);
        L(""); L("done. Please send SN30Probe3.log.");
        CloseHandle(fh); log.Close();
        return 0;
    }
}
