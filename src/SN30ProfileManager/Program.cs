using System;
using System.Globalization;
using System.IO;
using SN30Fix.ProfileManager;

namespace SN30Fix.ProfileManagerApp;

/// <summary>
/// SN30ProfileManager: back up, verify and restore the SN30 Pro+ profile on firmware 6.02.
/// Uses 8BitDo's own read and write functions in 8BitDoAdvance.dll, with the 6.02 handshake before each.
/// </summary>
internal static class Program
{
    private enum ExitCode
    {
        Success = 0,
        Failed = 1,
        Usage = 2,
        NotConnected = 3,
        ReadFailed = 4,
        BadFile = 5,
        Different = 6,
        ReadBackFailed = 7,
        Mismatch = 8,
    }

    private static int Main(string[] args)
    {
        if (Environment.Is64BitProcess)
        {
            Console.WriteLine("SN30ProfileManager must run as a 32-bit process (8BitDoAdvance.dll is 32-bit).");
            return (int)ExitCode.Failed;
        }

        var command = ProfileCommand.Parse(args);
        if (command is null)
        {
            Console.WriteLine(ProfileCommand.Usage);
            return (int)ExitCode.Usage;
        }

        try
        {
            return (int)Run(command);
        }
        catch (IOException e)
        {
            Console.WriteLine("ERROR: " + e.Message);
            return (int)ExitCode.BadFile;
        }
        catch (UnauthorizedAccessException e)
        {
            Console.WriteLine("ERROR: " + e.Message);
            return (int)ExitCode.BadFile;
        }
        catch (DllNotFoundException)
        {
            Console.WriteLine("ERROR: 8BitDoAdvance.dll wasn't found. Put SN30ProfileManager.exe in the Ultimate Software folder.");
            return (int)ExitCode.Failed;
        }
    }

    private static ExitCode Run(ProfileCommand command)
    {
        // Load the backup before touching the controller, so a bad file never leaves it half-configured.
        var backup = command.File is null ? null : ProfileRecord.Load(command.File);

        var link = new NativeControllerLink();
        if (!link.Connect())
        {
            Console.WriteLine("SN30 Pro+ not found in D-Input mode (2DC8:6002).");
            Console.WriteLine("Run the patched Ultimate Software once so it switches the controller, close it, then try again,");
            Console.WriteLine("or hold B, press Start, and keep holding B while you plug in the USB cable.");
            return ExitCode.NotConnected;
        }

        var service = new ProfileService(link);
        try
        {
            return command.Action switch
            {
                ProfileAction.Backup => Backup(service),
                ProfileAction.Verify => Verify(service, backup!),
                _ => Restore(service, backup!),
            };
        }
        finally
        {
            service.ResumeStream();
        }
    }

    private static ExitCode Backup(ProfileService service)
    {
        var record = service.Read();
        if (record is null)
        {
            Console.WriteLine("Read FAILED.");
            return ExitCode.ReadFailed;
        }

        var file = SavePath("SN30Profile");
        record.Save(file);
        Console.WriteLine("controller: " + record.Describe());
        Console.WriteLine("saved " + file);
        return ExitCode.Success;
    }

    private static ExitCode Verify(ProfileService service, ProfileRecord backup)
    {
        Console.WriteLine("file      : " + backup.Describe());
        var record = service.Read();
        if (record is null)
        {
            Console.WriteLine("Read FAILED.");
            return ExitCode.ReadFailed;
        }

        Console.WriteLine("controller: " + record.Describe());
        var matches = record.Equals(backup);
        Console.WriteLine(matches ? "MATCH" : "DIFFERENT");
        return matches ? ExitCode.Success : ExitCode.Different;
    }

    private static ExitCode Restore(ProfileService service, ProfileRecord backup)
    {
        Console.WriteLine("file               : " + backup.Describe());
        var result = service.Restore(backup, before =>
        {
            Console.WriteLine("controller (before): " + before.Describe());
            var safetyCopy = SavePath("SN30Profile_before_restore");
            before.Save(safetyCopy);
            Console.WriteLine("saved the controller's current profile to " + safetyCopy);
        });

        switch (result.Outcome)
        {
            case RestoreOutcome.NotWrittenCouldNotRead:
                Console.WriteLine("Couldn't read the controller first, so nothing was written.");
                return ExitCode.ReadFailed;
            case RestoreOutcome.ReadBackFailed:
                Console.WriteLine("writeNewSN30Plus = " + result.WriteAccepted);
                Console.WriteLine("Read-back FAILED. Unplug and replug the controller, then run verify.");
                return ExitCode.ReadBackFailed;
            case RestoreOutcome.Mismatch:
                Console.WriteLine("writeNewSN30Plus = " + result.WriteAccepted);
                Console.WriteLine("controller (after) : " + result.After!.Describe());
                Console.WriteLine("MISMATCH after write.");
                return ExitCode.Mismatch;
            default:
                Console.WriteLine("writeNewSN30Plus = " + result.WriteAccepted);
                Console.WriteLine("controller (after) : " + result.After!.Describe());
                Console.WriteLine("RESTORE VERIFIED: the controller matches the file.");
                return ExitCode.Success;
        }
    }

    private static string SavePath(string prefix) =>
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, prefix + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".bin");
}
