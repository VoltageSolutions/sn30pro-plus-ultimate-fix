using System;
using System.Collections.Generic;

namespace SN30Fix.ProfileManager;

/// <summary>What SN30ProfileManager was asked to do.</summary>
public enum ProfileAction
{
    Backup,
    Verify,
    Restore,
}

/// <summary>Parsed command line for SN30ProfileManager.</summary>
public sealed class ProfileCommand
{
    public const string Usage =
        "usage: SN30ProfileManager backup\n" +
        "       SN30ProfileManager verify  <backup.bin>\n" +
        "       SN30ProfileManager restore <backup.bin>";

    private ProfileCommand(ProfileAction action, string? file)
    {
        Action = action;
        File = file;
    }

    public ProfileAction Action { get; }

    /// <summary>The backup file for verify and restore; <c>null</c> for backup.</summary>
    public string? File { get; }

    /// <summary>Parses the arguments, or returns <c>null</c> if they're not valid.</summary>
    public static ProfileCommand? Parse(IReadOnlyList<string> args)
    {
        if (args is null)
        {
            throw new ArgumentNullException(nameof(args));
        }

        if (args.Count == 0)
        {
            return null;
        }

        var verb = args[0].ToLowerInvariant();
        return verb switch
        {
            "backup" when args.Count == 1 => new ProfileCommand(ProfileAction.Backup, null),
            "verify" when args.Count == 2 => new ProfileCommand(ProfileAction.Verify, args[1]),
            "restore" when args.Count == 2 => new ProfileCommand(ProfileAction.Restore, args[1]),
            _ => null,
        };
    }
}
