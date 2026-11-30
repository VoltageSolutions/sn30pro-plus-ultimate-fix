using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace SN30Fix.Patcher.Tests;

[TestClass]
public sealed class UltimateSoftwarePatcherTests
{
    private const ushort SN30PlusPid = 0x6002;
    private const ushort OtherPid = 0x6003;

    [TestMethod]
    public void Patch_AddsHandshakeAndHooksEveryTarget()
    {
        using var patched = PatchedAssembly.Create();

        CollectionAssert.Contains(patched.Changes.ToList(), "added SN30PlusAdvance.Handshake602()");
        Assert.AreEqual(1 + 2 + TargetNames.PlatformScreens.Length, patched.Changes.Count);
        Assert.IsNotNull(patched.GetType(TargetNames.SN30PlusAdvance).GetMethod(TargetNames.HandshakeMethod));
    }

    [TestMethod]
    public void Handshake_PausesStreamThenRequestsVersion_ForSN30Plus()
    {
        using var patched = PatchedAssembly.Create();
        patched.SetCurrentPid(SN30PlusPid);

        patched.Invoke(TargetNames.SN30PlusAdvance, TargetNames.HandshakeMethod);

        CollectionAssert.AreEqual(new[] { "s_swichReport:0", "loadVersion:64" }, patched.Calls);
    }

    [TestMethod]
    public void Handshake_DoesNothing_ForOtherControllers()
    {
        using var patched = PatchedAssembly.Create();
        patched.SetCurrentPid(OtherPid);

        patched.Invoke(TargetNames.SN30PlusAdvance, TargetNames.HandshakeMethod);

        Assert.AreEqual(0, patched.Calls.Count);
    }

    [TestMethod]
    public void ReadAdvance_RunsHandshakeFirst()
    {
        using var patched = PatchedAssembly.Create();
        patched.SetCurrentPid(SN30PlusPid);

        var result = patched.Invoke(TargetNames.SN30PlusAdvance, TargetNames.ReadAdvanceMethod, new object?[] { null });

        Assert.AreEqual(true, result);
        CollectionAssert.AreEqual(new[] { "s_swichReport:0", "loadVersion:64", "readAdvance" }, patched.Calls);
    }

    [TestMethod]
    public void WriteAdvance_RunsHandshakeFirst()
    {
        using var patched = PatchedAssembly.Create();
        patched.SetCurrentPid(SN30PlusPid);

        patched.Invoke(TargetNames.SN30PlusAdvance, TargetNames.WriteAdvanceMethod, new object?[] { null });

        CollectionAssert.AreEqual(new[] { "s_swichReport:0", "loadVersion:64", "writeAdvance" }, patched.Calls);
    }

    [TestMethod]
    [DataRow("Advance.View.SelectPlatformForSN30Plus")]
    [DataRow("Advance.View.SelectPlatformForArcadeStick")]
    [DataRow("Advance.View.SelectPlatformForUltimate2_4")]
    [DataRow("Advance.View.SelectPlatformForPro2")]
    [DataRow("Advance.View.SelectPlatformForUltimateBT")]
    public void SetChangePlatform_RunsHandshakeFirst_ForSN30Plus(string screen)
    {
        using var patched = PatchedAssembly.Create();
        patched.SetCurrentPid(SN30PlusPid);

        patched.Invoke(screen, TargetNames.SetChangePlatformMethod, 1);

        CollectionAssert.AreEqual(new[] { "s_swichReport:0", "loadVersion:64", "setChangePlat:1" }, patched.Calls);
    }

    [TestMethod]
    public void SetChangePlatform_IsUnchanged_ForOtherControllers()
    {
        using var patched = PatchedAssembly.Create();
        patched.SetCurrentPid(OtherPid);

        patched.Invoke("Advance.View.SelectPlatformForPro2", TargetNames.SetChangePlatformMethod, 2);

        CollectionAssert.AreEqual(new[] { "setChangePlat:2" }, patched.Calls);
    }

    [TestMethod]
    public void Patch_LeavesTheInputUnchanged()
    {
        var before = File.ReadAllBytes(PatchedAssembly.FakeUltimateSoftwarePath);

        using (PatchedAssembly.Create())
        {
        }

        CollectionAssert.AreEqual(before, File.ReadAllBytes(PatchedAssembly.FakeUltimateSoftwarePath));
    }

    [TestMethod]
    public void Patch_RefusesToOverwriteTheInput()
    {
        var input = PatchedAssembly.FakeUltimateSoftwarePath;

        var error = Assert.ThrowsException<PatchException>(() => UltimateSoftwarePatcher.Patch(input, input));

        StringAssert.Contains(error.Message, "different file");
    }

    [TestMethod]
    public void Patch_RefusesAnAlreadyPatchedFile()
    {
        using var patched = PatchedAssembly.Create();
        var again = Path.Combine(Path.GetDirectoryName(patched.Path)!, "PatchedTwice.dll");

        var error = Assert.ThrowsException<PatchException>(() => UltimateSoftwarePatcher.Patch(patched.Path, again));

        StringAssert.Contains(error.Message, "already patched");
        Assert.IsFalse(File.Exists(again));
    }

    [TestMethod]
    public void Patch_RefusesAssembliesWithoutTheSN30Code()
    {
        var notUltimateSoftware = typeof(UltimateSoftwarePatcher).Assembly.Location;
        var output = Path.Combine(Path.GetTempPath(), "sn30patcher-tests-" + Guid.NewGuid().ToString("N") + ".dll");

        var error = Assert.ThrowsException<PatchException>(() => UltimateSoftwarePatcher.Patch(notUltimateSoftware, output));

        StringAssert.Contains(error.Message, "SN30PlusAdvance");
        Assert.IsFalse(File.Exists(output));
    }

    [TestMethod]
    public void Inspect_ReportsPatchState()
    {
        var original = UltimateSoftwarePatcher.Inspect(PatchedAssembly.FakeUltimateSoftwarePath);
        using var patched = PatchedAssembly.Create();
        var afterPatch = UltimateSoftwarePatcher.Inspect(patched.Path);

        Assert.IsTrue(original.IsUltimateSoftware);
        Assert.IsFalse(original.IsAlreadyPatched);
        Assert.IsNull(original.KnownBuild);
        Assert.IsTrue(afterPatch.IsAlreadyPatched);
        Assert.AreEqual(64, original.Sha256.Length);
    }

    [TestMethod]
    public void Inspect_HandlesFilesThatAreNotAssemblies()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "not an exe");

            var info = UltimateSoftwarePatcher.Inspect(path);

            Assert.IsFalse(info.IsUltimateSoftware);
            Assert.IsFalse(info.IsAlreadyPatched);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void PatchWithDiagnostics_AddsLoggingHooksAroundTheConnectPath()
    {
        using var patched = PatchedAssembly.Create(withDiagnostics: true);

        CollectionAssert.AreEqual(
            new[] { "Point", "AutoDinput", "Point", "readGamePadVersion", "Tick", "fineDevice", "Tick" },
            patched.CalledMethods(TargetNames.HomeController, "readCof").ToList());
        CollectionAssert.AreEqual(
            new[] { "Point", "readReadconfigure", "ReadResult", "get_Calls", "Add" },
            patched.CalledMethods(TargetNames.HomeController, "findSN30PlusDevice").ToList());
        CollectionAssert.AreEqual(
            new[] { "Point", TargetNames.HandshakeMethod, "get_Calls", "Add" },
            patched.CalledMethods(TargetNames.SN30PlusAdvance, TargetNames.WriteAdvanceMethod).ToList());
    }

    [TestMethod]
    public void PatchWithoutDiagnostics_AddsNoLogging()
    {
        using var patched = PatchedAssembly.Create();

        CollectionAssert.DoesNotContain(patched.CalledMethods(TargetNames.HomeController, "readCof").ToList(), "Point");
    }
}
