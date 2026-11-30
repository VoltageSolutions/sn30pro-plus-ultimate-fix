using System;
using System.Collections.Generic;
using System.Linq;

namespace SN30Fix.Patcher;

/// <summary>Command-line options for SN30Patcher.</summary>
public sealed class PatcherOptions
{
    public const string DefaultInputName = "8BitDo Ultimate Software.exe";
    public const string PatchedName = "8BitDo Ultimate Software (SN30 Pro+ 6.02 fix).exe";
    public const string PatchedDiagnosticsName = "8BitDo Ultimate Software (SN30 Pro+ 6.02 fix, diag).exe";

    public const string Usage =
        "usage: SN30Patcher [path\\to\\8BitDo Ultimate Software.exe] [output.exe] [--diag] [--force] [--no-pause]\n" +
        "  --diag      also add logging (the patched exe writes SN30Diag.log next to itself)\n" +
        "  --force     patch even if the exe isn't a tested build\n" +
        "  --no-pause  don't wait for Enter before closing";

    private PatcherOptions()
    {
    }

    /// <summary>Path to the exe to patch, or <c>null</c> to look for it in the usual places.</summary>
    public string? InputPath { get; private set; }

    /// <summary>Path to write, or <c>null</c> to write next to the input with the default name.</summary>
    public string? OutputPath { get; private set; }

    public bool IncludeDiagnostics { get; private set; }

    public bool Force { get; private set; }

    public bool ShowHelp { get; private set; }

    /// <summary>Keep the console window open at the end (when double-clicked, or when an exe was dragged onto it).</summary>
    public bool PauseAtEnd { get; private set; }

    /// <summary>Default output file name for these options.</summary>
    public string DefaultOutputName => IncludeDiagnostics ? PatchedDiagnosticsName : PatchedName;

    /// <summary>Parses the arguments. Throws <see cref="PatchException"/> for anything it doesn't understand.</summary>
    public static PatcherOptions Parse(IReadOnlyList<string> args)
    {
        if (args is null)
        {
            throw new ArgumentNullException(nameof(args));
        }

        var options = new PatcherOptions();
        var positional = new List<string>();
        var noPause = false;
        foreach (var arg in args)
        {
            switch (arg.ToLowerInvariant())
            {
                case "--diag":
                    options.IncludeDiagnostics = true;
                    break;
                case "--force":
                    options.Force = true;
                    break;
                case "--no-pause":
                    noPause = true;
                    break;
                case "--help":
                case "-h":
                case "/?":
                    options.ShowHelp = true;
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new PatchException("unknown option " + arg + "\n" + Usage);
                    }

                    positional.Add(arg);
                    break;
            }
        }

        if (positional.Count > 0 && string.Equals(positional[0], "fix", StringComparison.OrdinalIgnoreCase))
        {
            positional.RemoveAt(0);   // accept the "fix" verb from earlier versions
        }

        if (positional.Count > 2)
        {
            throw new PatchException("too many arguments.\n" + Usage);
        }

        options.InputPath = positional.ElementAtOrDefault(0);
        options.OutputPath = positional.ElementAtOrDefault(1);
        options.PauseAtEnd = !noPause && (args.Count == 0 || (args.Count == 1 && positional.Count == 1));
        return options;
    }
}
