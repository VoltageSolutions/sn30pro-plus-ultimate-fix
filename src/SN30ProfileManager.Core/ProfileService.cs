using System;
using System.Threading;

namespace SN30Fix.ProfileManager;

/// <summary>How a restore ended.</summary>
public enum RestoreOutcome
{
    /// <summary>The controller was written and now matches the backup.</summary>
    Verified,

    /// <summary>The controller was written, but reading it back gave different data.</summary>
    Mismatch,

    /// <summary>The controller couldn't be read first, so nothing was written.</summary>
    NotWrittenCouldNotRead,

    /// <summary>The controller was written, but reading it back failed.</summary>
    ReadBackFailed,
}

/// <summary>The result of <see cref="ProfileService.Restore"/>.</summary>
public sealed class RestoreResult
{
    public RestoreResult(RestoreOutcome outcome, ProfileRecord? before, bool writeAccepted, ProfileRecord? after)
    {
        Outcome = outcome;
        Before = before;
        WriteAccepted = writeAccepted;
        After = after;
    }

    public RestoreOutcome Outcome { get; }

    /// <summary>What was on the controller before writing, or <c>null</c> if it couldn't be read.</summary>
    public ProfileRecord? Before { get; }

    /// <summary>What 8BitDo's write function returned.</summary>
    public bool WriteAccepted { get; }

    /// <summary>What was on the controller after writing, or <c>null</c> if it couldn't be read.</summary>
    public ProfileRecord? After { get; }
}

/// <summary>Reads and writes the SN30 Pro+ profile, doing the firmware 6.02 handshake first.</summary>
public sealed class ProfileService
{
    /// <summary>How many reports to read while waiting for the version reply (each read waits about 30 ms).</summary>
    public const int VersionReplyReads = 100;

    /// <summary>Upper bound on queued reports to discard after pausing the stream.</summary>
    public const int MaxDrainReads = 300;

    private static readonly TimeSpan PauseSettleTime = TimeSpan.FromMilliseconds(150);

    /// <summary>The Ultimate Software waits this long before re-reading after a write.</summary>
    private static readonly TimeSpan WriteSettleTime = TimeSpan.FromMilliseconds(1200);

    private readonly IControllerLink link;
    private readonly Action<TimeSpan> wait;

    public ProfileService(IControllerLink link, Action<TimeSpan>? wait = null)
    {
        this.link = link ?? throw new ArgumentNullException(nameof(link));
        this.wait = wait ?? Thread.Sleep;
    }

    /// <summary>
    /// The firmware 6.02 handshake: pause the button-report stream, discard queued reports, then request the version.
    /// After this the controller answers configuration commands.
    /// </summary>
    /// <returns>True if the controller answered the version request.</returns>
    public bool Handshake()
    {
        link.WriteReport(ControllerProtocol.ReportState(streamOn: false), ControllerProtocol.CommandLength);
        wait(PauseSettleTime);
        var buffer = new byte[ControllerProtocol.ReportLength];
        for (var i = 0; i < MaxDrainReads && link.TryReadReport(buffer); i++)
        {
        }

        link.WriteReport(ControllerProtocol.VersionRequest(), ControllerProtocol.ReportLength);
        for (var i = 0; i < VersionReplyReads; i++)
        {
            if (link.TryReadReport(buffer) && ControllerProtocol.IsVersionReply(buffer))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Turns the button-report stream back on, the way the Ultimate Software leaves it.</summary>
    public void ResumeStream()
    {
        Handshake();
        link.WriteReport(ControllerProtocol.ReportState(streamOn: true), ControllerProtocol.CommandLength);
    }

    /// <summary>Reads the profile record, or returns <c>null</c> if the controller didn't answer.</summary>
    public ProfileRecord? Read()
    {
        Handshake();
        var record = new byte[ProfileRecord.Size];
        return link.ReadRecord(record) ? new ProfileRecord(record) : null;
    }

    /// <summary>
    /// Writes <paramref name="backup"/> to the controller and reads it back to confirm.
    /// </summary>
    /// <param name="backup">The record to write.</param>
    /// <param name="beforeWrite">
    /// Called with the controller's current record before anything is written (use it to save a safety copy).
    /// If it throws, nothing is written.
    /// </param>
    public RestoreResult Restore(ProfileRecord backup, Action<ProfileRecord> beforeWrite)
    {
        if (backup is null)
        {
            throw new ArgumentNullException(nameof(backup));
        }

        if (beforeWrite is null)
        {
            throw new ArgumentNullException(nameof(beforeWrite));
        }

        var before = Read();
        if (before is null)
        {
            return new RestoreResult(RestoreOutcome.NotWrittenCouldNotRead, null, false, null);
        }

        beforeWrite(before);

        Handshake();
        var accepted = link.WriteRecord(backup.ToArray());
        wait(WriteSettleTime);

        var after = Read();
        if (after is null)
        {
            return new RestoreResult(RestoreOutcome.ReadBackFailed, before, accepted, null);
        }

        return new RestoreResult(after.Equals(backup) ? RestoreOutcome.Verified : RestoreOutcome.Mismatch, before, accepted, after);
    }
}
