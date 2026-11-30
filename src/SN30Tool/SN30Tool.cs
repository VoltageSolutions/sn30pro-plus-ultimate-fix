// SN30Tool: back up, verify and restore the SN30 Pro+ profile record (firmware 6.02 compatible).
// Uses 8BitDo's own readNewSN30Plus / writeNewSN30Plus from 8BitDoAdvance.dll, with the 6.02 handshake
// (Reportstate(0) -> version request) before each operation. Put next to 8BitDoAdvance.dll.
//
//   SN30Tool backup                 read the profile record and save SN30Profile_<time>.bin
//   SN30Tool verify  <file.bin>     read the profile record and compare it with a file (no write)
//   SN30Tool restore <file.bin>     write a saved record to the controller, then read back and compare
//
// The controller must be connected over USB in D-Input mode (2DC8:6002): run the Ultimate Software once
// so it switches the controller, close it, then run this tool; or hold B + Start while plugging in.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;

unsafe static class SN30Tool
{
    const int SIZE = 1952;

    [StructLayout(LayoutKind.Sequential, Size = SIZE)]
    struct Record { public fixed byte b[SIZE]; }

    [DllImport("8BitDoAdvance.dll", EntryPoint = "FindHid")] static extern bool FindHid(ushort vid, ushort pid);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "Open_Hid")] static extern bool OpenHid();
    [DllImport("8BitDoAdvance.dll", EntryPoint = "WriteHidAdvance")] static extern uint Write(byte[] d, uint n);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "ReadHidAdvance")] static extern uint Read(byte[] d, uint n);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "readNewSN30Plus")] static extern bool ReadRecord(ref Record r);
    [DllImport("8BitDoAdvance.dll", EntryPoint = "writeNewSN30Plus")] static extern bool WriteRecord(Record r);

    static string Sha(byte[] b) { return BitConverter.ToString(SHA256.Create().ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }

    static bool Connect()
    {
        if (!FindHid(0x2DC8, 0x6002))
        {
            Console.WriteLine("SN30 Pro+ not found in D-Input mode (2DC8:6002).");
            Console.WriteLine("Run the Ultimate Software once so it switches the controller, close it, then try again;");
            Console.WriteLine("or hold B, press Start, and keep holding B while plugging in USB.");
            return false;
        }
        if (!OpenHid()) { Console.WriteLine("Could not open the controller."); return false; }
        return true;
    }

    static bool WaitVersion(int ms)
    {
        var until = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < until)
        {
            var b = new byte[64];
            if (Read(b, 64) == 0 && b[0] == 0x02 && b[1] == 0x22) return true;
        }
        return false;
    }

    // The 6.02 handshake: pause the gamepad stream, then request the version.
    static void Handshake()
    {
        var rs = new byte[64]; rs[0] = 0x81; rs[1] = 0x11; rs[2] = 0x04; rs[3] = 0x07;   // Reportstate(0)
        Write(rs, 19);
        Thread.Sleep(150);
        var drain = new byte[64]; for (int i = 0; i < 300 && Read(drain, 64) == 0; i++) { }
        var ver = new byte[64]; ver[0] = 0x81; ver[1] = 0x05; ver[3] = 0x21; ver[4] = 0x01;
        Write(ver, 64);
        if (!WaitVersion(800)) Console.WriteLine("  (no version reply during handshake)");
    }

    static void ResumeStream()
    {
        Handshake();
        var rs = new byte[64]; rs[0] = 0x81; rs[1] = 0x11; rs[2] = 0x04; rs[3] = 0x07; rs[7] = 1; // Reportstate(1)
        Write(rs, 19);
    }

    static byte[] ReadController()
    {
        Handshake();
        var r = new Record();
        if (!ReadRecord(ref r)) return null;
        var b = new byte[SIZE];
        Marshal.Copy(new IntPtr(r.b), b, 0, SIZE);
        return b;
    }

    static void Describe(string label, byte[] b)
    {
        Console.WriteLine(label + ": flag=0x" + BitConverter.ToUInt32(b, 0).ToString("X8") +
                          " data_len=" + BitConverter.ToUInt16(b, 4) + " sha256=" + Sha(b));
    }

    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess) { Console.WriteLine("Must run as 32-bit."); return 1; }
        string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        if (cmd != "backup" && !((cmd == "verify" || cmd == "restore") && args.Length > 1))
        {
            Console.WriteLine("usage: SN30Tool backup | verify <file.bin> | restore <file.bin>");
            return 2;
        }
        if (!Connect()) return 3;

        try
        {
            if (cmd == "backup")
            {
                var b = ReadController();
                if (b == null) { Console.WriteLine("Read FAILED."); return 4; }
                string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SN30Profile_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bin");
                File.WriteAllBytes(f, b);
                Describe("controller", b);
                Console.WriteLine("saved " + f);
                return 0;
            }

            var file = File.ReadAllBytes(args[1]);
            if (file.Length != SIZE) { Console.WriteLine("File is " + file.Length + " bytes; expected " + SIZE + "."); return 5; }
            Describe("file      ", file);

            if (cmd == "verify")
            {
                var b = ReadController();
                if (b == null) { Console.WriteLine("Read FAILED."); return 4; }
                Describe("controller", b);
                Console.WriteLine(Sha(b) == Sha(file) ? "MATCH" : "DIFFERENT");
                return Sha(b) == Sha(file) ? 0 : 6;
            }

            // restore
            var before = ReadController();
            if (before == null) { Console.WriteLine("Could not read the controller first; not writing."); return 4; }
            Describe("controller (before)", before);
            string safety = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SN30Profile_before_restore_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bin");
            File.WriteAllBytes(safety, before);
            Console.WriteLine("saved current controller record to " + safety);

            var rec = new Record();
            Marshal.Copy(file, 0, new IntPtr(rec.b), SIZE);
            Handshake();
            bool ok = WriteRecord(rec);
            Console.WriteLine("writeNewSN30Plus = " + ok);
            Thread.Sleep(1200);   // the Ultimate Software waits 1200 ms before re-reading after a write

            var after = ReadController();
            if (after == null) { Console.WriteLine("Read-back FAILED (unplug/replug, then run 'verify')."); return 7; }
            Describe("controller (after) ", after);
            bool match = Sha(after) == Sha(file);
            Console.WriteLine(match ? "RESTORE VERIFIED: controller matches the file." : "MISMATCH after write.");
            return match ? 0 : 8;
        }
        finally
        {
            ResumeStream();
        }
    }
}
