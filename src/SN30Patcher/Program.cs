// SN30Patcher - makes the classic 8BitDo Ultimate Software work with SN30 Pro+ firmware 6.02.
// It edits YOUR copy of "8BitDo Ultimate Software.exe" and writes a new, patched exe next to it.
// It never ships or downloads 8BitDo's files, and it never modifies the original exe.
//
// Usage:
//   SN30Patcher                                  patch "8BitDo Ultimate Software.exe" in this folder
//   SN30Patcher <path\to\8BitDo Ultimate Software.exe> [output.exe]
//   options:  --diag   also add diagnostic logging (writes SN30Diag.log; copies SN30Diag.dll next to output)
//             --force  patch even if the exe is not a known, tested build
//             --no-pause  don't wait for Enter at the end
//
// Root cause (docs/FINDINGS.md): on firmware 6.02 the SN30 Pro+ only answers configuration commands after a
// version request sent while its gamepad input stream is paused (Reportstate(0)). The app requests the
// version earlier, while the stream is running, so every read, write and platform change goes unanswered.
// The fix injects SN30PlusAdvance.Handshake602():
//     if (VIDPID.PID_Current == VIDPID.PID_SN30Plus) { S_ReadKey.s_swichReport(0); DinputHid.loadVersion(ref new byte[64]); }
// and calls it before every SN30 Pro+ profile read/write and platform change.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using dnlib.DotNet.Writer;

static class Program
{
    const string AppExeName = "8BitDo Ultimate Software.exe";
    const string PatchedName = "8BitDo Ultimate Software (SN30 Pro+ 6.02 fix).exe";

    // Builds this patcher has been tested against (SHA-256 of the untouched exe).
    static readonly (string sha256, string label)[] KnownBuilds =
    {
        ("56c50445ea8733e119bcc3e0bdfa02566972a47c63f4e4905ad93e5b9cd0a25e", "Ultimate Software (classic, SN30 Pro+), assembly 1.0.0.0, MVID 57c149d0"),
    };

    static ModuleDefMD mod = null!;

    static TypeDef Type(string full) => mod.Find(full, false) ?? throw new PatchException("type not found: " + full);
    static MethodDef Method(string type, string name) => Type(type).FindMethod(name) ?? throw new PatchException($"method not found: {type}.{name}");
    static FieldDef Field(string type, string name) => Type(type).FindField(name) ?? throw new PatchException($"field not found: {type}.{name}");

    static Instruction FindCall(MethodDef m, string calleeName) =>
        m.Body.Instructions.FirstOrDefault(i => (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt)
            && i.Operand is IMethod im && im.Name == calleeName)
        ?? throw new PatchException($"call to {calleeName} not found in {m.FullName}");

    static void InsertAtEntry(MethodDef m, params Instruction[] code)
    {
        for (int i = 0; i < code.Length; i++) m.Body.Instructions.Insert(i, code[i]);
    }

    static string DiagDllPath() => Path.Combine(AppContext.BaseDirectory, "SN30Diag.dll");

    sealed class PatchException : Exception { public PatchException(string m) : base(m) { } }

    static int Main(string[] args)
    {
        // Double-clicked, or an exe dragged onto it: keep the window open at the end.
        bool interactive = !args.Contains("--no-pause") && (args.Length == 0 || (args.Length == 1 && File.Exists(args[0])));
        int rc;
        try { rc = Run(args); }
        catch (PatchException e) { Console.WriteLine("\nERROR: " + e.Message); rc = 1; }
        catch (Exception e) { Console.WriteLine("\nERROR: " + e); rc = 1; }
        if (interactive) { Console.WriteLine("\nPress Enter to close."); Console.ReadLine(); }
        return rc;
    }

    static int Run(string[] args)
    {
        Console.WriteLine("SN30Patcher - 8BitDo Ultimate Software fix for SN30 Pro+ firmware 6.02\n");
        var pos = args.Where(a => !a.StartsWith("--")).ToList();
        bool withDiag = args.Contains("--diag"), force = args.Contains("--force");
        if (args.Contains("--help") || args.Contains("-h") || args.Contains("/?"))
        {
            Console.WriteLine("usage: SN30Patcher [path\\to\\8BitDo Ultimate Software.exe] [output.exe] [--diag] [--force]");
            return 0;
        }
        if (pos.Count > 0 && pos[0] == "fix") pos.RemoveAt(0);   // accept the old "fix" verb

        string input = pos.Count > 0 ? pos[0] : FindDefaultInput();
        if (!File.Exists(input)) throw new PatchException("not found: " + input);
        input = Path.GetFullPath(input);
        string output = pos.Count > 1 ? Path.GetFullPath(pos[1])
            : Path.Combine(Path.GetDirectoryName(input)!, withDiag ? PatchedName.Replace(").exe", ", diag).exe") : PatchedName);
        if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase))
            throw new PatchException("output must be a different file from the input (the original is never modified).");

        mod = ModuleDefMD.Load(input);
        var sn30Type = mod.Find("Advance.Advances.SN30PlusAdvance", false)
            ?? throw new PatchException("this does not look like the classic 8BitDo Ultimate Software (no SN30PlusAdvance).");
        if (sn30Type.FindMethod("Handshake602") != null)
            throw new PatchException("this exe is already patched. Patch the original 8BitDo exe instead.");

        string hash;
        using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(input))).Replace("-", "").ToLowerInvariant();
        var known = KnownBuilds.FirstOrDefault(k => k.sha256 == hash);
        Console.WriteLine($"input   {input}\nsha256  {hash}");
        if (known.label != null) Console.WriteLine($"build   {known.label} (tested)");
        else
        {
            Console.WriteLine("build   UNKNOWN - this exe is not a build the patcher was tested with.");
            if (!force) throw new PatchException("refusing to patch an unknown build. Re-run with --force to try anyway.");
            Console.WriteLine("        --force given; continuing (every patch target is checked by name).");
        }


        Console.WriteLine();
        var touched = ApplyFix().ToList();
        if (withDiag)
        {
            if (!File.Exists(DiagDllPath())) throw new PatchException("--diag needs SN30Diag.dll next to SN30Patcher.exe");
            touched.AddRange(ApplyDiag());
        }
        foreach (var m in touched.Distinct()) { m.Body.SimplifyBranches(); m.Body.OptimizeBranches(); }

        var opts = new ModuleWriterOptions(mod);
        opts.MetadataOptions.Flags |= MetadataFlags.PreserveAll;
        mod.Write(output, opts);
        if (withDiag) File.Copy(DiagDllPath(), Path.Combine(Path.GetDirectoryName(output)!, "SN30Diag.dll"), true);

        Console.WriteLine($"\nwrote   {output}");
        Console.WriteLine("Done. Run the new exe from the same folder as 8BitDoAdvance.dll. The original exe is unchanged.");
        return 0;
    }

    static string FindDefaultInput()
    {
        foreach (var dir in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var p = Path.Combine(dir, AppExeName);
            if (File.Exists(p)) return p;
        }
        throw new PatchException($"could not find \"{AppExeName}\". Put SN30Patcher.exe in the Ultimate Software folder, " +
                                 "or pass the path to the exe (you can drag the exe onto SN30Patcher.exe).");
    }

    // ------------------------------------------------------------------ the fix
    static MethodDef[] ApplyFix()
    {
        var sn30 = Type("Advance.Advances.SN30PlusAdvance");
        var pidCurrent = Field("Advance.Hid.VIDPID", "PID_Current");
        var pidSn30 = Field("Advance.Hid.VIDPID", "PID_SN30Plus");
        var swichReport = Method("Advance.ConfidentialData.S_ReadKey", "s_swichReport");
        var loadVersion = Method("Advance.Hid.DinputHid", "loadVersion");

        // public static void Handshake602()
        var hs = new MethodDefUser("Handshake602", MethodSig.CreateStatic(mod.CorLibTypes.Void),
            MethodImplAttributes.IL | MethodImplAttributes.Managed,
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig);
        var body = new CilBody { InitLocals = true };
        var buf = new Local(new SZArraySig(mod.CorLibTypes.Byte));
        body.Variables.Add(buf);
        var ret = OpCodes.Ret.ToInstruction();
        var cont = OpCodes.Ldc_I4_0.ToInstruction();
        var il = body.Instructions;
        il.Add(OpCodes.Ldsfld.ToInstruction(pidCurrent));
        il.Add(OpCodes.Ldsfld.ToInstruction(pidSn30));
        il.Add(OpCodes.Beq_S.ToInstruction(cont));
        il.Add(OpCodes.Ret.ToInstruction());
        il.Add(cont);                                                   // ldc.i4.0
        il.Add(OpCodes.Call.ToInstruction(swichReport));                // S_ReadKey.s_swichReport(0)  -> pause stream
        il.Add(OpCodes.Ldc_I4_S.ToInstruction((sbyte)64));
        il.Add(OpCodes.Newarr.ToInstruction(mod.CorLibTypes.Byte.TypeDefOrRef));
        il.Add(OpCodes.Stloc_0.ToInstruction());
        il.Add(OpCodes.Ldloca_S.ToInstruction(buf));
        il.Add(OpCodes.Call.ToInstruction(loadVersion));                // DinputHid.loadVersion(ref buf) -> handshake
        il.Add(OpCodes.Pop.ToInstruction());
        il.Add(ret);
        hs.Body = body;
        sn30.Methods.Add(hs);
        Console.WriteLine("  + SN30PlusAdvance.Handshake602()");

        var targets = new[]
        {
            Method("Advance.Advances.SN30PlusAdvance", "readAdvance"),
            Method("Advance.Advances.SN30PlusAdvance", "writeAdvance"),
            Method("Advance.View.SelectPlatformForSN30Plus", "setChangePlatform"),
            Method("Advance.View.SelectPlatformForArcadeStick", "setChangePlatform"),
            Method("Advance.View.SelectPlatformForUltimate2_4", "setChangePlatform"),
            Method("Advance.View.SelectPlatformForPro2", "setChangePlatform"),
            Method("Advance.View.SelectPlatformForUltimateBT", "setChangePlatform"),
        };
        foreach (var m in targets)
        {
            if (m.Name == "setChangePlatform") FindCall(m, "setChangePlat");   // sanity: it really calls the native mode change
            InsertAtEntry(m, OpCodes.Call.ToInstruction(hs));
            Console.WriteLine($"  + Handshake602() at entry of {m.DeclaringType.Name}.{m.Name}");
        }
        return targets;
    }

    // ------------------------------------------------------------------ diagnostic logging (needs SN30Diag.dll)
    static MethodDef[] ApplyDiag()
    {
        var diagModule = ModuleDefMD.Load(DiagDllPath());
        var diagType = diagModule.Find("SN30Diag.Diag", false) ?? throw new Exception("Diag type missing");
        IMethod Diag(string name) => mod.Import(diagType.FindMethod(name) ?? throw new Exception("Diag." + name));
        var point = Diag("Point"); var tick = Diag("Tick"); var readResult = Diag("ReadResult");

        void PointAtEntry(MethodDef m, string label)
        {
            InsertAtEntry(m, OpCodes.Ldstr.ToInstruction(label), OpCodes.Call.ToInstruction(point));
            Console.WriteLine($"  + Point(\"{label}\")");
        }

        var readCof = Method("Advance.HomeController", "readCof");
        {
            var ins = readCof.Body.Instructions;
            var auto = FindCall(readCof, "AutoDinput");
            int ai = ins.IndexOf(auto);
            ins.Insert(ai - 1, OpCodes.Ldstr.ToInstruction("before AutoDinput"));
            ins.Insert(ai, OpCodes.Call.ToInstruction(point));
            ai = ins.IndexOf(auto);
            ins.Insert(ai + 1, OpCodes.Ldstr.ToInstruction("after AutoDinput"));
            ins.Insert(ai + 2, OpCodes.Call.ToInstruction(point));
            ins.Insert(ins.IndexOf(FindCall(readCof, "readGamePadVersion")) + 1, OpCodes.Call.ToInstruction(tick));
            ins.Insert(ins.IndexOf(FindCall(readCof, "fineDevice")) + 1, OpCodes.Call.ToInstruction(tick));
        }
        var list = new System.Collections.Generic.List<MethodDef> { readCof };
        foreach (var (t, n, label) in new[] {
            ("Advance.HomeController", "HIDManageDelegate", "HIDManageDelegate"),
            ("Advance.HomeController", "findDevice", "findDevice"),
            ("Advance.HomeController", "findSN30PlusDevice", "findSN30PlusDevice"),
            ("Advance.Advances.SN30PlusAdvance", "writeAdvance", "SN30PlusAdvance.writeAdvance"),
            ("Advance.View.SelectPlatformForSN30Plus", "setChangePlatform", "SelectPlatformForSN30Plus.setChangePlatform") })
        {
            var m = Method(t, n); PointAtEntry(m, label); list.Add(m);
        }
        var findSN30 = Method("Advance.HomeController", "findSN30PlusDevice");
        var rr = FindCall(findSN30, "readReadconfigure");
        findSN30.Body.Instructions.Insert(findSN30.Body.Instructions.IndexOf(rr) + 1, OpCodes.Call.ToInstruction(readResult));
        Console.WriteLine("  + ReadResult(bool) after readReadconfigure");
        return list.ToArray();
    }
}
