// A stand-in for 8BitDo Ultimate Software, used only by the tests.
// It has the same namespaces, type names, method names and call patterns that SN30Patcher looks for, and records
// every call in CallLog so a test can patch it, load the patched copy and check what runs.
using System.Collections.Generic;

namespace FakeUltimateSoftware
{
    public static class CallLog
    {
        public static List<string> Calls { get; } = new();
    }
}

namespace Advance.Hid
{
    using FakeUltimateSoftware;

    public static class VIDPID
    {
        public static ushort PID_SN30Plus = 24578;
        public static ushort PID_Current;
    }

    public static class HIDManage
    {
        public static float gamePadVersion;
        public static int beta;
        public static int betaversion;
        public static bool isFindDevice;

        public static void readGamePadVersion() => CallLog.Calls.Add("readGamePadVersion");

        public static void fineDevice() => CallLog.Calls.Add("fineDevice");
    }

    public static class DinputHid
    {
        public static bool loadVersion(ref byte[] read)
        {
            CallLog.Calls.Add("loadVersion:" + read.Length);
            return true;
        }
    }
}

namespace Advance.ConfidentialData
{
    using FakeUltimateSoftware;

    public static class S_ReadKey
    {
        public static void s_swichReport(int state) => CallLog.Calls.Add("s_swichReport:" + state);
    }
}

namespace Advance.Advances
{
    using FakeUltimateSoftware;

    public delegate void AdvanceCallbackDelegate(int state);

    public abstract class BasicAdvance
    {
        public virtual bool readAdvance(AdvanceCallbackDelegate? callbackDelegate) => false;

        public virtual bool writeAdvance(AdvanceCallbackDelegate? callbackDelegate) => false;
    }

    public class SN30PlusAdvance : BasicAdvance
    {
        public static SN30PlusAdvance Instance { get; } = new();

        public static bool setChangePlat(uint parme)
        {
            CallLog.Calls.Add("setChangePlat:" + parme);
            return true;
        }

        public override bool readAdvance(AdvanceCallbackDelegate? callbackDelegate)
        {
            CallLog.Calls.Add("readAdvance");
            return true;
        }

        public override bool writeAdvance(AdvanceCallbackDelegate? callbackDelegate)
        {
            CallLog.Calls.Add("writeAdvance");
            return true;
        }
    }
}

namespace Advance.View
{
    using Advance.Advances;

    public class SelectPlatformForSN30Plus
    {
        private bool setChangePlatform(int platform) => SN30PlusAdvance.setChangePlat((uint)platform);
    }

    public class SelectPlatformForArcadeStick
    {
        private bool setChangePlatform(int platform) => SN30PlusAdvance.setChangePlat((uint)platform);
    }

    public class SelectPlatformForUltimate2_4
    {
        private bool setChangePlatform(int platform) => SN30PlusAdvance.setChangePlat((uint)platform);
    }

    public class SelectPlatformForPro2
    {
        private bool setChangePlatform(int platform) => SN30PlusAdvance.setChangePlat((uint)platform);
    }

    public class SelectPlatformForUltimateBT
    {
        private bool setChangePlatform(int platform) => SN30PlusAdvance.setChangePlat((uint)platform);
    }
}

namespace Advance
{
    using Advance.Hid;
    using FakeUltimateSoftware;

    public class HomeController
    {
        public void HIDManageDelegate(int callback) => CallLog.Calls.Add("HIDManageDelegate");

        public void findDevice() => CallLog.Calls.Add("findDevice");

        public void findSN30PlusDevice()
        {
            if (readReadconfigure())
            {
                CallLog.Calls.Add("showPlatformScreen");
            }
        }

        // Same call pattern as the real device loop, without the endless for(;;).
        public void readCof()
        {
            this.AutoDinput();
            HIDManage.readGamePadVersion();
            HIDManage.fineDevice();
        }

        private void AutoDinput() => CallLog.Calls.Add("AutoDinput");

        private bool readReadconfigure()
        {
            CallLog.Calls.Add("readReadconfigure");
            return true;
        }
    }
}
