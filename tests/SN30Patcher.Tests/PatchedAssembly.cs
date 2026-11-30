using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using dnlib.DotNet;

namespace SN30Fix.Patcher.Tests;

/// <summary>
/// Patches the fake Ultimate Software into a temp folder and loads the result in its own load context,
/// so a test can both inspect the IL and call the patched methods.
/// </summary>
internal sealed class PatchedAssembly : IDisposable
{
    private readonly string directory;
    private readonly AssemblyLoadContext loadContext;

    private PatchedAssembly(string directory, string path, IReadOnlyList<string> changes)
    {
        this.directory = directory;
        Path = path;
        Changes = changes;
        loadContext = new AssemblyLoadContext("patched-" + System.IO.Path.GetFileName(directory), isCollectible: true);
        using var image = new MemoryStream(File.ReadAllBytes(path));
        Assembly = loadContext.LoadFromStream(image);
    }

    public static string FakeUltimateSoftwarePath => typeof(FakeUltimateSoftware.CallLog).Assembly.Location;

    public static string DiagnosticsPath => typeof(SN30Diag.Diag).Assembly.Location;

    public string Path { get; }

    public IReadOnlyList<string> Changes { get; }

    public Assembly Assembly { get; }

    public List<string> Calls => (List<string>)GetType("FakeUltimateSoftware.CallLog").GetProperty("Calls")!.GetValue(null)!;

    public static PatchedAssembly Create(bool withDiagnostics = false)
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sn30patcher-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var output = System.IO.Path.Combine(directory, "Patched.dll");
        var diagnostics = withDiagnostics ? File.ReadAllBytes(DiagnosticsPath) : null;
        var changes = UltimateSoftwarePatcher.Patch(FakeUltimateSoftwarePath, output, diagnostics);
        return new PatchedAssembly(directory, output, changes);
    }

    public Type GetType(string fullName) =>
        Assembly.GetType(fullName, throwOnError: true)!;

    public void SetCurrentPid(ushort pid) =>
        GetType("Advance.Hid.VIDPID").GetField("PID_Current")!.SetValue(null, pid);

    public object? Invoke(string typeName, string methodName, params object?[] arguments)
    {
        var type = GetType(typeName);
        var method = type.GetMethod(methodName, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
        var target = method.IsStatic ? null : Activator.CreateInstance(type, nonPublic: true);
        if (type.FullName == "Advance.Advances.SN30PlusAdvance" && !method.IsStatic)
        {
            target = type.GetProperty("Instance")!.GetValue(null);
        }

        return method.Invoke(target, arguments);
    }

    /// <summary>Method names called by <paramref name="methodName"/>, in IL order (read back with dnlib).</summary>
    public IReadOnlyList<string> CalledMethods(string typeName, string methodName)
    {
        using var module = ModuleDefMD.Load(File.ReadAllBytes(Path));
        var method = module.Find(typeName, false)!.FindMethod(methodName)!;
        return method.Body!.Instructions
            .Select(i => i.Operand)
            .OfType<IMethod>()
            .Select(callee => callee.Name.String)
            .ToList();
    }

    public void Dispose()
    {
        loadContext.Unload();
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // The unloaded context may still hold the file briefly; the temp folder is cleaned up by the OS later.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above.
        }
    }
}
