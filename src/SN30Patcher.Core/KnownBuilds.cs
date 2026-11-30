using System;
using System.Collections.Generic;

namespace SN30Fix.Patcher;

/// <summary>Builds of 8BitDo Ultimate Software that the patch has been tested against on real hardware.</summary>
public static class KnownBuilds
{
    private static readonly Dictionary<string, string> Tested = new(StringComparer.OrdinalIgnoreCase)
    {
        ["56c50445ea8733e119bcc3e0bdfa02566972a47c63f4e4905ad93e5b9cd0a25e"] =
            "Ultimate Software (classic, SN30 Pro+), assembly 1.0.0.0, MVID 57c149d0",
    };

    /// <summary>Returns a description of the build with this SHA-256, or <c>null</c> if it hasn't been tested.</summary>
    public static string? Describe(string sha256) =>
        Tested.TryGetValue(sha256, out var label) ? label : null;
}
