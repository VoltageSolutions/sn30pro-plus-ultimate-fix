using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using dnlib.DotNet.Writer;

namespace SN30Fix.Patcher;

/// <summary>What the patcher found out about an input exe before patching it.</summary>
public sealed class InputInfo
{
    public InputInfo(string sha256, string? knownBuild, bool isUltimateSoftware, bool isAlreadyPatched)
    {
        Sha256 = sha256;
        KnownBuild = knownBuild;
        IsUltimateSoftware = isUltimateSoftware;
        IsAlreadyPatched = isAlreadyPatched;
    }

    /// <summary>Lower-case hex SHA-256 of the file.</summary>
    public string Sha256 { get; }

    /// <summary>Description of the tested build, or <c>null</c> if this build hasn't been tested.</summary>
    public string? KnownBuild { get; }

    /// <summary>The file is a .NET assembly that contains the SN30 Pro+ code from the classic Ultimate Software.</summary>
    public bool IsUltimateSoftware { get; }

    /// <summary>The file already contains the handshake fix.</summary>
    public bool IsAlreadyPatched { get; }
}

/// <summary>
/// Adds the firmware 6.02 handshake to 8BitDo Ultimate Software.
/// </summary>
/// <remarks>
/// On firmware 6.02 the SN30 Pro+ only answers configuration commands after a version request that is sent while its
/// button-report stream is paused. The patch adds <c>SN30PlusAdvance.Handshake602()</c>, which does exactly that when an
/// SN30 Pro+ is connected, and calls it before every SN30 Pro+ profile read, profile write and platform change.
/// See docs/PROTOCOL.md.
/// </remarks>
public static class UltimateSoftwarePatcher
{
    /// <summary>Checks an exe without changing it.</summary>
    public static InputInfo Inspect(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var sha256 = ComputeSha256(bytes);
        bool isUltimateSoftware = false, isAlreadyPatched = false;
        try
        {
            using var module = ModuleDefMD.Load(bytes);
            var sn30 = module.Find(TargetNames.SN30PlusAdvance, false);
            isUltimateSoftware = sn30 != null;
            isAlreadyPatched = sn30?.FindMethod(TargetNames.HandshakeMethod) != null;
        }
        catch (BadImageFormatException)
        {
            // Not a .NET assembly: leave both flags false.
        }

        return new InputInfo(sha256, KnownBuilds.Describe(sha256), isUltimateSoftware, isAlreadyPatched);
    }

    /// <summary>
    /// Writes a patched copy of <paramref name="inputPath"/> to <paramref name="outputPath"/>. The input is never changed.
    /// </summary>
    /// <param name="inputPath">The original 8BitDo Ultimate Software exe.</param>
    /// <param name="outputPath">Where to write the patched exe. Must differ from the input.</param>
    /// <param name="diagnosticsAssembly">
    /// Optional bytes of SN30Diag.dll. When given, logging hooks are added too; the patched exe then needs SN30Diag.dll
    /// next to it.
    /// </param>
    /// <returns>A human-readable list of the changes made.</returns>
    /// <exception cref="PatchException">The input isn't a patchable Ultimate Software exe.</exception>
    public static IReadOnlyList<string> Patch(string inputPath, string outputPath, byte[]? diagnosticsAssembly = null)
    {
        if (string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
        {
            throw new PatchException("the output must be a different file from the input (the original is never modified).");
        }

        using var module = ModuleDefMD.Load(File.ReadAllBytes(inputPath));
        var context = new PatchContext(module);
        if (context.FindType(TargetNames.SN30PlusAdvance) is not { } sn30)
        {
            throw new PatchException("this doesn't look like the classic 8BitDo Ultimate Software (it has no SN30PlusAdvance class).");
        }

        if (sn30.FindMethod(TargetNames.HandshakeMethod) != null)
        {
            throw new PatchException("this exe is already patched. Patch the original 8BitDo exe instead.");
        }

        var touched = new List<MethodDef>(context.ApplyHandshakeFix());
        if (diagnosticsAssembly != null)
        {
            using var diagnostics = ModuleDefMD.Load(diagnosticsAssembly);
            touched.AddRange(context.ApplyDiagnostics(diagnostics));
        }

        foreach (var method in touched.Distinct())
        {
            method.Body!.SimplifyBranches();   // every method in 'touched' was checked for a body when it was patched
            method.Body.OptimizeBranches();
        }

        var options = new ModuleWriterOptions(module);
        options.MetadataOptions.Flags |= MetadataFlags.PreserveAll;
        module.Write(outputPath, options);
        return context.Changes;
    }

    /// <summary>Lower-case hex SHA-256.</summary>
    public static string ComputeSha256(byte[] data)
    {
        using var sha = SHA256.Create();
#if NET
        return Convert.ToHexString(sha.ComputeHash(data)).ToLowerInvariant();
#else
        return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", string.Empty).ToLowerInvariant();
#endif
    }

    private sealed class PatchContext
    {
        private readonly ModuleDef module;
        private readonly List<string> changes = new();

        public PatchContext(ModuleDef module) => this.module = module;

        public IReadOnlyList<string> Changes => changes;

        public TypeDef? FindType(string fullName) => module.Find(fullName, false);

        private TypeDef GetType(string fullName) =>
            FindType(fullName) ?? throw new PatchException("type not found: " + fullName);

        private MethodDef GetMethod(string typeName, string methodName) =>
            GetType(typeName).FindMethod(methodName) ?? throw new PatchException($"method not found: {typeName}.{methodName}");

        private FieldDef GetField(string typeName, string fieldName) =>
            GetType(typeName).FindField(fieldName) ?? throw new PatchException($"field not found: {typeName}.{fieldName}");

        private static CilBody GetBody(MethodDef method) =>
            method.Body ?? throw new PatchException($"{method.FullName} has no IL body");

        private static Instruction FindCall(MethodDef method, string calleeName) =>
            GetBody(method).Instructions.FirstOrDefault(i =>
                (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt) && i.Operand is IMethod callee && callee.Name == calleeName)
            ?? throw new PatchException($"call to {calleeName} not found in {method.FullName}");

        private static void InsertAtEntry(MethodDef method, params Instruction[] code)
        {
            for (var i = 0; i < code.Length; i++)
            {
                GetBody(method).Instructions.Insert(i, code[i]);
            }
        }

        /// <summary>Adds <c>Handshake602()</c> and calls it before every SN30 Pro+ read, write and platform change.</summary>
        public List<MethodDef> ApplyHandshakeFix()
        {
            var sn30 = GetType(TargetNames.SN30PlusAdvance);
            var handshake = CreateHandshakeMethod();
            sn30.Methods.Add(handshake);
            changes.Add($"added {sn30.Name}.{handshake.Name}()");

            var targets = new List<MethodDef>
            {
                GetMethod(TargetNames.SN30PlusAdvance, TargetNames.ReadAdvanceMethod),
                GetMethod(TargetNames.SN30PlusAdvance, TargetNames.WriteAdvanceMethod),
            };
            foreach (var screen in TargetNames.PlatformScreens)
            {
                var setChangePlatform = GetMethod(screen, TargetNames.SetChangePlatformMethod);
                FindCall(setChangePlatform, TargetNames.NativeSetChangePlatMethod);   // it really calls the native mode change
                targets.Add(setChangePlatform);
            }

            foreach (var target in targets)
            {
                InsertAtEntry(target, OpCodes.Call.ToInstruction(handshake));
                changes.Add($"{handshake.Name}() at entry of {target.DeclaringType?.Name}.{target.Name}");
            }

            return targets;
        }

        // public static void Handshake602()
        // {
        //     if (VIDPID.PID_Current == VIDPID.PID_SN30Plus)
        //     {
        //         S_ReadKey.s_swichReport(0);                 // pause the button-report stream
        //         byte[] read = new byte[64];
        //         DinputHid.loadVersion(ref read);            // version request while paused = handshake
        //     }
        // }
        private MethodDefUser CreateHandshakeMethod()
        {
            var currentPid = GetField(TargetNames.VidPid, TargetNames.CurrentPidField);
            var sn30Pid = GetField(TargetNames.VidPid, TargetNames.SN30PlusPidField);
            var pauseReports = GetMethod(TargetNames.ReadKey, TargetNames.PauseReportsMethod);
            var loadVersion = GetMethod(TargetNames.DinputHid, TargetNames.LoadVersionMethod);

            var method = new MethodDefUser(
                TargetNames.HandshakeMethod,
                MethodSig.CreateStatic(module.CorLibTypes.Void),
                MethodImplAttributes.IL | MethodImplAttributes.Managed,
                MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig);
            var body = new CilBody { InitLocals = true };
            var buffer = new Local(new SZArraySig(module.CorLibTypes.Byte));
            body.Variables.Add(buffer);

            var isSN30 = OpCodes.Ldc_I4_0.ToInstruction();
            var il = body.Instructions;
            il.Add(OpCodes.Ldsfld.ToInstruction(currentPid));
            il.Add(OpCodes.Ldsfld.ToInstruction(sn30Pid));
            il.Add(OpCodes.Beq_S.ToInstruction(isSN30));
            il.Add(OpCodes.Ret.ToInstruction());
            il.Add(isSN30);
            il.Add(OpCodes.Call.ToInstruction(pauseReports));
            il.Add(OpCodes.Ldc_I4_S.ToInstruction((sbyte)64));
            il.Add(OpCodes.Newarr.ToInstruction(module.CorLibTypes.Byte.TypeDefOrRef));
            il.Add(OpCodes.Stloc_0.ToInstruction());
            il.Add(OpCodes.Ldloca_S.ToInstruction(buffer));
            il.Add(OpCodes.Call.ToInstruction(loadVersion));
            il.Add(OpCodes.Pop.ToInstruction());
            il.Add(OpCodes.Ret.ToInstruction());
            method.Body = body;
            return method;
        }

        /// <summary>Adds calls into SN30Diag.Diag along the connect path. Behaviour is unchanged.</summary>
        public List<MethodDef> ApplyDiagnostics(ModuleDef diagnostics)
        {
            var diagType = diagnostics.Find("SN30Diag.Diag", false) ?? throw new PatchException("SN30Diag.Diag not found in the diagnostics assembly");
            IMethod Import(string name) =>
                module.Import(diagType.FindMethod(name) ?? throw new PatchException("SN30Diag.Diag." + name + " not found"));
            var point = Import("Point");
            var tick = Import("Tick");
            var readResult = Import("ReadResult");

            var readCof = GetMethod(TargetNames.HomeController, "readCof");
            var il = GetBody(readCof).Instructions;
            var autoDinput = FindCall(readCof, "AutoDinput");
            var index = il.IndexOf(autoDinput);
            il.Insert(index - 1, OpCodes.Ldstr.ToInstruction("before AutoDinput"));   // before the ldarg.0 that loads 'this'
            il.Insert(index, OpCodes.Call.ToInstruction(point));
            index = il.IndexOf(autoDinput);
            il.Insert(index + 1, OpCodes.Ldstr.ToInstruction("after AutoDinput"));
            il.Insert(index + 2, OpCodes.Call.ToInstruction(point));
            il.Insert(il.IndexOf(FindCall(readCof, "readGamePadVersion")) + 1, OpCodes.Call.ToInstruction(tick));
            il.Insert(il.IndexOf(FindCall(readCof, "fineDevice")) + 1, OpCodes.Call.ToInstruction(tick));
            changes.Add("logging around AutoDinput and the device loop in HomeController.readCof");

            var methods = new List<MethodDef> { readCof };
            var entryPoints = new (string Type, string Method, string Label)[]
            {
                (TargetNames.HomeController, "HIDManageDelegate", "HIDManageDelegate"),
                (TargetNames.HomeController, "findDevice", "findDevice"),
                (TargetNames.HomeController, "findSN30PlusDevice", "findSN30PlusDevice"),
                (TargetNames.SN30PlusAdvance, TargetNames.WriteAdvanceMethod, "SN30PlusAdvance.writeAdvance"),
                (TargetNames.PlatformScreens[0], TargetNames.SetChangePlatformMethod, "SelectPlatformForSN30Plus.setChangePlatform"),
            };
            foreach (var (type, name, label) in entryPoints)
            {
                var method = GetMethod(type, name);
                InsertAtEntry(method, OpCodes.Ldstr.ToInstruction(label), OpCodes.Call.ToInstruction(point));
                changes.Add($"logging at entry of {label}");
                methods.Add(method);
            }

            var findSN30 = GetMethod(TargetNames.HomeController, "findSN30PlusDevice");
            var readConfigure = FindCall(findSN30, "readReadconfigure");
            var findSN30Code = GetBody(findSN30).Instructions;
            findSN30Code.Insert(findSN30Code.IndexOf(readConfigure) + 1, OpCodes.Call.ToInstruction(readResult));
            changes.Add("logging of the readReadconfigure result");
            return methods;
        }
    }
}
