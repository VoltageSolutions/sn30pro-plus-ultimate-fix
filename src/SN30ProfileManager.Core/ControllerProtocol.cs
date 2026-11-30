namespace SN30Fix.ProfileManager;

/// <summary>Reports the SN30 Pro+ understands over USB in D-Input mode. See docs/PROTOCOL.md.</summary>
public static class ControllerProtocol
{
    /// <summary>8BitDo's USB vendor ID.</summary>
    public const ushort VendorId = 0x2DC8;

    /// <summary>The SN30 Pro+ in D-Input mode.</summary>
    public const ushort ProductId = 0x6002;

    /// <summary>Every report is 64 bytes.</summary>
    public const int ReportLength = 64;

    /// <summary>A configuration command is written as 3 framing bytes plus a 16-byte header.</summary>
    public const int CommandLength = 19;

    private const byte OutputReportId = 0x81;
    private const byte ReplyReportId = 0x02;
    private const byte VersionReplyCode = 0x22;
    private const byte ReportStateCommand = 0x07;

    /// <summary><c>81 05 00 21 01</c>: asks for the firmware version. Answered with <c>02 22 &lt;lo&gt; &lt;hi&gt;</c>.</summary>
    public static byte[] VersionRequest()
    {
        var report = new byte[ReportLength];
        report[0] = OutputReportId;
        report[1] = 0x05;
        report[3] = 0x21;
        report[4] = 0x01;
        return report;
    }

    /// <summary><c>81 11 04 07 00 00 00 &lt;state&gt;</c>: pauses (false) or resumes (true) the button-report stream.</summary>
    public static byte[] ReportState(bool streamOn) => SimpleCommand(ReportStateCommand, streamOn ? 1u : 0u);

    /// <summary>A header-only configuration command: <c>81 11 04 | cmd 00 00 00 | u32 argument | 8 x 00</c>.</summary>
    public static byte[] SimpleCommand(byte command, uint argument)
    {
        var report = new byte[ReportLength];
        report[0] = OutputReportId;
        report[1] = 0x11;   // header length (16) + 1
        report[2] = 0x04;
        report[3] = command;
        report[7] = (byte)argument;
        report[8] = (byte)(argument >> 8);
        report[9] = (byte)(argument >> 16);
        report[10] = (byte)(argument >> 24);
        return report;
    }

    /// <summary>True for a version reply (<c>02 22 ...</c>).</summary>
    public static bool IsVersionReply(byte[] report) =>
        report is { Length: >= 4 } && report[0] == ReplyReportId && report[1] == VersionReplyCode;

    /// <summary>The firmware version in a version reply, e.g. 602 for v6.02.</summary>
    public static int ParseVersion(byte[] report) => report[2] | (report[3] << 8);
}
