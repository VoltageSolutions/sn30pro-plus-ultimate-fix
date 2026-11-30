using System.Runtime.InteropServices;
using SN30Fix.ProfileManager;

namespace SN30Fix.ProfileManagerApp;

/// <summary><see cref="IControllerLink"/> backed by 8BitDo's 8BitDoAdvance.dll (32-bit), which must sit next to the exe.</summary>
internal sealed class NativeControllerLink : IControllerLink
{
    public bool Connect() =>
        NativeMethods.FindHid(ControllerProtocol.VendorId, ControllerProtocol.ProductId) && NativeMethods.OpenHid();

    // WriteHidAdvance returns 1 when the write succeeded.
    public bool WriteReport(byte[] report, int length) => NativeMethods.WriteHidAdvance(report, (uint)length) == 1;

    // ReadHidAdvance returns 0 when a report arrived within its 30 ms wait.
    public bool TryReadReport(byte[] buffer) => NativeMethods.ReadHidAdvance(buffer, (uint)buffer.Length) == 0;

    public bool ReadRecord(byte[] record) => NativeMethods.ReadNewSN30Plus(record);

    public bool WriteRecord(byte[] record) => NativeMethods.WriteNewSN30Plus(new NativeMethods.ProfileBlock { Bytes = record });

    private static class NativeMethods
    {
        private const string Library = "8BitDoAdvance.dll";

        /// <summary>The 1952-byte record, passed by value to writeNewSN30Plus.</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct ProfileBlock
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = ProfileRecord.Size)]
            public byte[] Bytes;
        }

        [DllImport(Library, EntryPoint = "FindHid")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool FindHid(ushort vendorId, ushort productId);

        [DllImport(Library, EntryPoint = "Open_Hid")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool OpenHid();

        [DllImport(Library, EntryPoint = "WriteHidAdvance")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        internal static extern uint WriteHidAdvance(byte[] data, uint length);

        [DllImport(Library, EntryPoint = "ReadHidAdvance")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        internal static extern uint ReadHidAdvance([Out] byte[] data, uint length);

        [DllImport(Library, EntryPoint = "readNewSN30Plus")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ReadNewSN30Plus([Out] byte[] record);

        [DllImport(Library, EntryPoint = "writeNewSN30Plus")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool WriteNewSN30Plus(ProfileBlock record);
    }
}
