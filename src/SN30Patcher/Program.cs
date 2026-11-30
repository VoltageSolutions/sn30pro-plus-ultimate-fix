using System;
using System.IO;
using System.Reflection;
using SN30Fix.Patcher;

namespace SN30Fix.PatcherApp;

/// <summary>
/// SN30Patcher: makes the classic 8BitDo Ultimate Software work with SN30 Pro+ firmware 6.02.
/// Writes a patched copy next to the original exe. The original is never changed.
/// </summary>
internal static class Program
{
    private const string DiagnosticsResource = "SN30Diag.dll";
    private const string DiagnosticsFileName = "SN30Diag.dll";

    private static int Main(string[] args)
    {
        PatcherOptions? options = null;
        int exitCode;
        try
        {
            options = PatcherOptions.Parse(args);
            exitCode = Run(options);
        }
        catch (PatchException e)
        {
            Console.WriteLine();
            Console.WriteLine("ERROR: " + e.Message);
            exitCode = 1;
        }
        catch (IOException e)
        {
            Console.WriteLine();
            Console.WriteLine("ERROR: " + e.Message);
            exitCode = 1;
        }
        catch (UnauthorizedAccessException e)
        {
            Console.WriteLine();
            Console.WriteLine("ERROR: " + e.Message);
            exitCode = 1;
        }

        if (options?.PauseAtEnd ?? args.Length == 0)
        {
            Console.WriteLine();
            Console.WriteLine("Press Enter to close.");
            Console.ReadLine();
        }

        return exitCode;
    }

    private static int Run(PatcherOptions options)
    {
        Console.WriteLine("SN30Patcher " + Version + " - 8BitDo Ultimate Software fix for SN30 Pro+ firmware 6.02");
        Console.WriteLine();
        if (options.ShowHelp)
        {
            Console.WriteLine(PatcherOptions.Usage);
            return 0;
        }

        var input = Path.GetFullPath(options.InputPath ?? FindDefaultInput());
        if (!File.Exists(input))
        {
            throw new PatchException("Not found: " + input);
        }

        var output = Path.GetFullPath(options.OutputPath ?? Path.Combine(Path.GetDirectoryName(input)!, options.DefaultOutputName));

        var info = UltimateSoftwarePatcher.Inspect(input);
        Console.WriteLine("Input   " + input);
        Console.WriteLine("SHA256  " + info.Sha256);
        if (!info.IsUltimateSoftware)
        {
            throw new PatchException("This doesn't look like the classic 8BitDo Ultimate Software (it has no SN30PlusAdvance class).");
        }

        if (info.IsAlreadyPatched)
        {
            throw new PatchException("This exe is already patched. Patch the original 8BitDo exe instead.");
        }

        if (info.KnownBuild != null)
        {
            Console.WriteLine("Build   " + info.KnownBuild + " (tested)");
        }
        else if (options.Force)
        {
            Console.WriteLine("Build   UNKNOWN. --force given, so continuing; every patch target is still checked by name.");
        }
        else
        {
            Console.WriteLine("Build   UNKNOWN. This exe isn't a build the patcher was tested with.");
            throw new PatchException("Refusing to patch an unknown build. Run again with --force to try anyway.");
        }

        Console.WriteLine();
        var diagnostics = options.IncludeDiagnostics ? ReadDiagnosticsAssembly() : null;
        foreach (var change in UltimateSoftwarePatcher.Patch(input, output, diagnostics))
        {
            Console.WriteLine("  + " + change);
        }

        if (diagnostics != null)
        {
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(output)!, DiagnosticsFileName), diagnostics);
        }

        Console.WriteLine();
        Console.WriteLine("Wrote   " + output);
        Console.WriteLine("Done. Run the new exe from the same folder as 8BitDoAdvance.dll. The original exe is unchanged.");
        return 0;
    }

    private static string Version =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev";

    private static string FindDefaultInput()
    {
        foreach (var directory in new[] { Environment.CurrentDirectory, AppDomain.CurrentDomain.BaseDirectory })
        {
            var candidate = Path.Combine(directory, PatcherOptions.DefaultInputName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new PatchException(
            $"Couldn't find \"{PatcherOptions.DefaultInputName}\". Put SN30Patcher.exe in the Ultimate Software folder, " +
            "or pass the path to the exe (you can drag the exe onto SN30Patcher.exe).");
    }

    private static byte[] ReadDiagnosticsAssembly()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream(DiagnosticsResource)
            ?? throw new PatchException("This build of SN30Patcher doesn't include the diagnostics helper.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
