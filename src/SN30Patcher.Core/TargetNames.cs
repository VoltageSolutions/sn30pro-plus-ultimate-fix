namespace SN30Fix.Patcher;

/// <summary>
/// Names of the types, methods and fields in 8BitDo Ultimate Software that the patch reads or changes.
/// Every name is looked up by name when patching, so a different build fails loudly instead of being patched wrongly.
/// </summary>
public static class TargetNames
{
    public const string SN30PlusAdvance = "Advance.Advances.SN30PlusAdvance";
    public const string VidPid = "Advance.Hid.VIDPID";
    public const string DinputHid = "Advance.Hid.DinputHid";
    public const string ReadKey = "Advance.ConfidentialData.S_ReadKey";
    public const string HomeController = "Advance.HomeController";

    public const string CurrentPidField = "PID_Current";
    public const string SN30PlusPidField = "PID_SN30Plus";
    public const string PauseReportsMethod = "s_swichReport";
    public const string LoadVersionMethod = "loadVersion";
    public const string ReadAdvanceMethod = "readAdvance";
    public const string WriteAdvanceMethod = "writeAdvance";
    public const string SetChangePlatformMethod = "setChangePlatform";
    public const string NativeSetChangePlatMethod = "setChangePlat";

    /// <summary>The method the patch adds to <see cref="SN30PlusAdvance"/>.</summary>
    public const string HandshakeMethod = "Handshake602";

    /// <summary>Platform-selection screens whose <c>setChangePlatform</c> calls the native mode-change command.</summary>
    public static readonly string[] PlatformScreens =
    {
        "Advance.View.SelectPlatformForSN30Plus",
        "Advance.View.SelectPlatformForArcadeStick",
        "Advance.View.SelectPlatformForUltimate2_4",
        "Advance.View.SelectPlatformForPro2",
        "Advance.View.SelectPlatformForUltimateBT",
    };
}
