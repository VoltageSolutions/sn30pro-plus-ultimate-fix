using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace SN30Diag;

/// <summary>
/// Logging hooks that SN30Patcher --diag adds to the Ultimate Software. Only reads and logs. Never talks to the controller.
/// Output: SN30Diag.log next to the patched exe.
/// </summary>
public static class Diag
{
    private const string LogFileName = "SN30Diag.log";
    private static readonly object Gate = new();
    private static string? logPath;
    private static bool started;
    private static string lastState = string.Empty;
    private static string lastDevices = string.Empty;

    /// <summary>Called at named points in the app. Logs the point and the app's connection state.</summary>
    public static void Point(string name)
    {
        EnsureStarted();
        Log("[" + name + "] " + DescribeState());
    }

    /// <summary>Called on every pass of the device loop. Logs only when the state or the HID device list changes.</summary>
    public static void Tick()
    {
        EnsureStarted();
        var state = DescribeState();
        if (state != lastState)
        {
            Log("[state] " + state);
            lastState = state;
        }

        var devices = HidDevices.Describe();
        if (devices != lastDevices)
        {
            Log("[hid devices changed]" + Environment.NewLine + devices);
            lastDevices = devices;
        }
    }

    /// <summary>Called with the result of <c>AdvanceManage.readReadconfigure</c>. Returns it unchanged.</summary>
    public static bool ReadResult(bool succeeded)
    {
        Log("[readReadconfigure] returned " + succeeded + "  " + DescribeState());
        Log("  record: " + DescribeRecord());
        return succeeded;
    }

    private static void EnsureStarted()
    {
        if (started)
        {
            return;
        }

        started = true;
        Log("==================== SN30Diag start ====================");
        Log("exe: " + Assembly.GetEntryAssembly()?.Location + "  64-bit process: " + Environment.Is64BitProcess + "  OS: " + Environment.OSVersion);
        lastDevices = HidDevices.Describe();
        Log("hid devices:" + Environment.NewLine + lastDevices);
    }

    private static void Log(string message)
    {
        lock (Gate)
        {
            try
            {
                logPath ??= Path.Combine(AppDomain.CurrentDomain.BaseDirectory, LogFileName);
                File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + message + Environment.NewLine);
            }
            catch (IOException)
            {
                // Logging must never break the app; drop the line.
            }
            catch (UnauthorizedAccessException)
            {
                // Same: the folder may be read-only.
            }
        }
    }

    private static string DescribeState()
    {
        var pid = ReadStatic("Advance.Hid.VIDPID", "PID_Current");
        var pidText = pid is ushort value ? "0x" + value.ToString("X4", CultureInfo.InvariantCulture) : Convert.ToString(pid, CultureInfo.InvariantCulture);
        return "PID_Current=" + pidText
            + " gamePadVersion=" + ReadStatic("Advance.Hid.HIDManage", "gamePadVersion")
            + " beta=" + ReadStatic("Advance.Hid.HIDManage", "beta")
            + " betaversion=" + ReadStatic("Advance.Hid.HIDManage", "betaversion")
            + " isFindDevice=" + ReadStatic("Advance.Hid.HIDManage", "isFindDevice");
    }

    private static object? ReadStatic(string typeName, string fieldName)
    {
        var field = Assembly.GetEntryAssembly()?.GetType(typeName)?.GetField(fieldName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        return field == null ? "<missing>" : field.GetValue(null);
    }

    private static string DescribeRecord()
    {
        var type = Assembly.GetEntryAssembly()?.GetType("Advance.Advances.SN30PlusAdvance");
        var instance = type?.GetProperty("Instance")?.GetValue(null, null);
        var record = type?.GetField("read_info_record_t")?.GetValue(instance);
        if (record == null)
        {
            return "<missing>";
        }

        var recordType = record.GetType();
        object? Field(string name) => recordType.GetField(name)?.GetValue(record);
        return "flag=0x" + Convert.ToUInt32(Field("flag"), CultureInfo.InvariantCulture).ToString("X8", CultureInfo.InvariantCulture)
            + " data_len=" + Field("data_len")
            + " gamepad_mode=" + Field("gamepad_mode")
            + " sizeof=" + Marshal.SizeOf(recordType);
    }

    /// <summary>Lists 8BitDo HID interfaces (VID 2DC8) with their usage and report sizes, using SetupAPI.</summary>
    private static class HidDevices
    {
        private const int DigcfPresent = 0x02;
        private const int DigcfDeviceInterface = 0x10;
        private const uint FileShareReadWrite = 3;
        private const uint OpenExisting = 3;
        private const int HidpStatusSuccess = 0x00110000;

        public static string Describe()
        {
            var lines = new List<string>();
            NativeMethods.HidD_GetHidGuid(out var hidGuid);
            var deviceSet = NativeMethods.SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
            if (deviceSet == IntPtr.Zero || deviceSet == new IntPtr(-1))
            {
                return "    (couldn't list HID devices)";
            }

            try
            {
#if NET
                var interfaceData = new NativeMethods.SpDeviceInterfaceData { CbSize = Marshal.SizeOf<NativeMethods.SpDeviceInterfaceData>() };
#else
                var interfaceData = new NativeMethods.SpDeviceInterfaceData { CbSize = Marshal.SizeOf(typeof(NativeMethods.SpDeviceInterfaceData)) };
#endif
                for (var index = 0; NativeMethods.SetupDiEnumDeviceInterfaces(deviceSet, IntPtr.Zero, ref hidGuid, index, ref interfaceData); index++)
                {
                    var path = GetDevicePath(deviceSet, ref interfaceData);
                    if (path != null && CultureInfo.InvariantCulture.CompareInfo.IndexOf(path, "vid_2dc8", CompareOptions.OrdinalIgnoreCase) >= 0)
                    {
                        lines.Add("    " + DescribeDevice(path) + "  " + path);
                    }
                }
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(deviceSet);
            }

            lines.Sort(StringComparer.Ordinal);
            return lines.Count == 0 ? "    (no 8BitDo HID devices)" : string.Join(Environment.NewLine, lines);
        }

        private static string? GetDevicePath(IntPtr deviceSet, ref NativeMethods.SpDeviceInterfaceData interfaceData)
        {
            NativeMethods.SetupDiGetDeviceInterfaceDetail(deviceSet, ref interfaceData, IntPtr.Zero, 0, out var required, IntPtr.Zero);
            if (required <= 0)
            {
                return null;
            }

            var detail = Marshal.AllocHGlobal(required);
            try
            {
                // SP_DEVICE_INTERFACE_DETAIL_DATA_W.cbSize: 8 on 64-bit, 6 on 32-bit.
                Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                return NativeMethods.SetupDiGetDeviceInterfaceDetail(deviceSet, ref interfaceData, detail, required, out _, IntPtr.Zero)
                    ? Marshal.PtrToStringUni(new IntPtr(detail.ToInt64() + 4))
                    : null;
            }
            finally
            {
                Marshal.FreeHGlobal(detail);
            }
        }

        private static string DescribeDevice(string path)
        {
            var handle = NativeMethods.CreateFile(path, 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (handle == new IntPtr(-1))
            {
                return "(couldn't open)";
            }

            try
            {
                var text = string.Empty;
#if NET
                var attributes = new NativeMethods.HiddAttributes { Size = Marshal.SizeOf<NativeMethods.HiddAttributes>() };
#else
                var attributes = new NativeMethods.HiddAttributes { Size = Marshal.SizeOf(typeof(NativeMethods.HiddAttributes)) };
#endif
                if (NativeMethods.HidD_GetAttributes(handle, ref attributes))
                {
                    text += $"PID={attributes.ProductId:X4} ver={attributes.VersionNumber:X4} ";
                }

                if (NativeMethods.HidD_GetPreparsedData(handle, out var preparsed))
                {
                    var caps = new NativeMethods.HidpCaps();
                    if (NativeMethods.HidP_GetCaps(preparsed, ref caps) == HidpStatusSuccess)
                    {
                        text += $"usage={caps.UsagePage:X4}:{caps.Usage:X4} in={caps.InputReportByteLength} out={caps.OutputReportByteLength} feat={caps.FeatureReportByteLength}";
                    }

                    NativeMethods.HidD_FreePreparsedData(preparsed);
                }

                return text;
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }
    }

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct SpDeviceInterfaceData
        {
            public int CbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct HiddAttributes
        {
            public int Size;
            public ushort VendorId;
            public ushort ProductId;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct HidpCaps
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern void HidD_GetHidGuid(out Guid hidGuid);

        [DllImport("hid.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static extern bool HidD_GetAttributes(IntPtr device, ref HiddAttributes attributes);

        [DllImport("hid.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static extern bool HidD_GetPreparsedData(IntPtr device, out IntPtr preparsedData);

        [DllImport("hid.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        [DllImport("hid.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern int HidP_GetCaps(IntPtr preparsedData, ref HidpCaps capabilities);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevsW")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr parent, int flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceSet, IntPtr deviceInfo, ref Guid interfaceClassGuid, int memberIndex, ref SpDeviceInterfaceData interfaceData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInterfaceDetailW")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceSet, ref SpDeviceInterfaceData interfaceData, IntPtr detail, int detailSize, out int requiredSize, IntPtr deviceInfo);

        [DllImport("setupapi.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceSet);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern IntPtr CreateFile(string fileName, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr handle);
    }
}
