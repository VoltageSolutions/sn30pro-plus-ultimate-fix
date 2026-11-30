// SN30Diag: diagnostic helper loaded by a patched copy of "8BitDo Ultimate Software.exe".
// It only reads and logs. It never sends anything that changes the controller's settings.
// The one thing it sends is the same "read profile" request the original app sends.
//
// Output: SN30Diag.log next to the EXE.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SN30Diag
{
    public static class Diag
    {
        const ushort VID = 0x2DC8;
        const ushort PID_SN30PLUS = 0x6002;
        static readonly object Gate = new object();
        static string logPath;
        static bool started;
        static string lastState = "";
        static string lastHidList = "";
        static int probes;

        // ---------------------------------------------------------------- logging
        public static void Log(string s)
        {
            lock (Gate)
            {
                try
                {
                    if (logPath == null)
                        logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SN30Diag.log");
                    File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + s + Environment.NewLine);
                }
                catch { }
            }
        }

        static string Hex(byte[] b, int n)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < n && i < b.Length; i++) sb.Append(b[i].ToString("X2")).Append(i % 16 == 15 ? "  " : " ");
            return sb.ToString().TrimEnd();
        }

        // ---------------------------------------------------------------- app state via reflection
        static Assembly App { get { return Assembly.GetEntryAssembly(); } }

        static object Static(string type, string field)
        {
            try
            {
                var t = App.GetType(type);
                var f = t.GetField(field, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                return f.GetValue(null);
            }
            catch (Exception e) { return "<" + e.GetType().Name + ">"; }
        }

        static string State()
        {
            object pid = Static("Advance.Hid.VIDPID", "PID_Current");
            string pidHex = pid is ushort ? "0x" + ((ushort)pid).ToString("X4") : Convert.ToString(pid);
            return "PID_Current=" + pidHex
                + " gamePadVersion=" + Static("Advance.Hid.HIDManage", "gamePadVersion")
                + " beta=" + Static("Advance.Hid.HIDManage", "beta")
                + " betaversion=" + Static("Advance.Hid.HIDManage", "betaversion")
                + " isFindDevice=" + Static("Advance.Hid.HIDManage", "isFindDevice");
        }

        // ---------------------------------------------------------------- injected hooks
        /// Called at named points in the app. Logs the point plus current state.
        public static void Point(string name)
        {
            if (!started) Start();
            Log("[" + name + "] " + State());
        }

        /// Called on every pass of the device loop; logs only when something changed.
        public static void Tick()
        {
            if (!started) Start();
            string s = State();
            if (s != lastState) { Log("[state] " + s); lastState = s; }
            string h = HidList();
            if (h != lastHidList) { Log("[hid devices changed]" + Environment.NewLine + h); lastHidList = h; }
        }

        /// Called right after AdvanceManage.readReadconfigure() in findSN30PlusDevice. Returns 'ok' unchanged.
        public static bool ReadResult(bool ok)
        {
            Log("[readReadconfigure] returned " + ok + "  " + State());
            DumpRecord();
            if (!ok && probes < 3) { probes++; Probe(); }
            return ok;
        }

        static void DumpRecord()
        {
            try
            {
                var t = App.GetType("Advance.Advances.SN30PlusAdvance");
                object inst = t.GetProperty("Instance").GetValue(null, null);
                object rec = t.GetField("read_info_record_t").GetValue(inst);
                var rt = rec.GetType();
                Log("  record: flag=0x" + Convert.ToUInt32(rt.GetField("flag").GetValue(rec)).ToString("X8")
                    + " data_len=" + rt.GetField("data_len").GetValue(rec)
                    + " gamepad_mode=" + rt.GetField("gamepad_mode").GetValue(rec)
                    + " map_key=" + (rt.GetField("map_key").GetValue(rec) == null ? "null" : "set")
                    + " sizeof=" + Marshal.SizeOf(rt));
            }
            catch (Exception e) { Log("  record: " + e.Message); }
        }

        // ---------------------------------------------------------------- startup
        static void Start()
        {
            started = true;
            Log("==================== SN30Diag start ====================");
            Log("exe: " + App.Location + "  64-bit process: " + Environment.Is64BitProcess + "  OS: " + Environment.OSVersion);
            Log("hid devices:" + Environment.NewLine + (lastHidList = HidList()));
        }

        // ---------------------------------------------------------------- raw protocol probe
        [DllImport("8BitDoAdvance.dll", EntryPoint = "FindHid")] static extern bool N_FindHid(ushort vid, ushort pid);
        [DllImport("8BitDoAdvance.dll", EntryPoint = "Open_Hid")] static extern bool N_Open();
        [DllImport("8BitDoAdvance.dll", EntryPoint = "WriteHidAdvance")] static extern uint N_Write(byte[] d, uint n);
        [DllImport("8BitDoAdvance.dll", EntryPoint = "ReadHidAdvance")] static extern uint N_Read(byte[] d, uint n);

        /// Sends the same first "read profile" request the native readNewSN30Plus sends,
        /// then logs every raw report that comes back.
        public static void Probe()
        {
            try
            {
                Log("[probe] FindHid(2DC8,6002)=" + N_FindHid(VID, PID_SN30PLUS) + " Open_Hid=" + N_Open());
                var buf = new byte[64];
                // Drain anything already queued.
                for (int i = 0; i < 3; i++)
                {
                    Array.Clear(buf, 0, 64);
                    uint r = N_Read(buf, 64);
                    Log("[probe] pre-read rc=" + r + " : " + Hex(buf, 32));
                }
                // 81 <len+1> 04 | 16-byte header: [0]=02 cmd, [8]=chunk(45), [A..B]=total 0x07A0, [C..D]=offset 0
                var req = new byte[64];
                req[0] = 0x81; req[1] = 0x11; req[2] = 0x04;
                req[3 + 0] = 0x02; req[3 + 8] = 0x2D; req[3 + 0x0A] = 0xA0; req[3 + 0x0B] = 0x07;
                uint w = N_Write(req, 19);
                Log("[probe] write rc=" + w + " : " + Hex(req, 19));
                for (int i = 0; i < 8; i++)
                {
                    Array.Clear(buf, 0, 64);
                    uint r = N_Read(buf, 64);
                    bool match = buf[0] == 0x02 && buf[1] == 0x04 && buf[2] == 0x04 && buf[6] == 0x02;
                    Log("[probe] read " + i + " rc=" + r + (match ? " (expected header)" : "") + Environment.NewLine + "        " + Hex(buf, 64));
                }
            }
            catch (Exception e) { Log("[probe] exception: " + e); }
        }

        // ---------------------------------------------------------------- HID enumeration (SetupAPI)
        [StructLayout(LayoutKind.Sequential)] struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID, ProductID, VersionNumber; }
        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort a, b, c, d, e, f, g, h, i, j;
        }
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(IntPtr h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(IntPtr h, out IntPtr p);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, ref HIDP_CAPS c);
        [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA o);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA d, IntPtr o, int n, out int req, IntPtr di);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)] static extern IntPtr CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        static string HidList()
        {
            var lines = new List<string>();
            try
            {
                Guid g; HidD_GetHidGuid(out g);
                IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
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
                    if (path == null || path.IndexOf("vid_2dc8", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string info = "";
                    IntPtr h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    if (h != new IntPtr(-1))
                    {
                        var a = new HIDD_ATTRIBUTES(); a.Size = Marshal.SizeOf(a);
                        if (HidD_GetAttributes(h, ref a)) info += string.Format("PID={0:X4} ver={1:X4} ", a.ProductID, a.VersionNumber);
                        IntPtr pp;
                        if (HidD_GetPreparsedData(h, out pp))
                        {
                            var c = new HIDP_CAPS();
                            HidP_GetCaps(pp, ref c);
                            info += string.Format("usage={0:X4}:{1:X4} in={2} out={3} feat={4}", c.UsagePage, c.Usage,
                                c.InputReportByteLength, c.OutputReportByteLength, c.FeatureReportByteLength);
                            HidD_FreePreparsedData(pp);
                        }
                        CloseHandle(h);
                    }
                    lines.Add("    " + info + "  " + path);
                }
                SetupDiDestroyDeviceInfoList(set);
            }
            catch (Exception e) { lines.Add("    enum error: " + e.Message); }
            lines.Sort();
            return lines.Count == 0 ? "    (no 8BitDo HID devices)" : string.Join(Environment.NewLine, lines.ToArray());
        }
    }
}
