using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace SN30Fix.Patcher.Tests;

[TestClass]
public sealed class PatcherOptionsTests
{
    [TestMethod]
    public void NoArguments_LooksForTheExeAndPauses()
    {
        var options = PatcherOptions.Parse(Array.Empty<string>());

        Assert.IsNull(options.InputPath);
        Assert.IsNull(options.OutputPath);
        Assert.IsTrue(options.PauseAtEnd);
        Assert.AreEqual(PatcherOptions.PatchedName, options.DefaultOutputName);
    }

    [TestMethod]
    public void OnePath_IsTheInput_AndPauses()
    {
        var options = PatcherOptions.Parse(new[] { @"C:\8BitDo\8BitDo Ultimate Software.exe" });

        Assert.AreEqual(@"C:\8BitDo\8BitDo Ultimate Software.exe", options.InputPath);
        Assert.IsTrue(options.PauseAtEnd);
    }

    [TestMethod]
    public void InputOutputAndFlags_AreParsed()
    {
        var options = PatcherOptions.Parse(new[] { "in.exe", "out.exe", "--diag", "--FORCE", "--no-pause" });

        Assert.AreEqual("in.exe", options.InputPath);
        Assert.AreEqual("out.exe", options.OutputPath);
        Assert.IsTrue(options.IncludeDiagnostics);
        Assert.IsTrue(options.Force);
        Assert.IsFalse(options.PauseAtEnd);
        Assert.AreEqual(PatcherOptions.PatchedDiagnosticsName, options.DefaultOutputName);
    }

    [TestMethod]
    public void FixVerb_FromEarlierVersions_IsAccepted()
    {
        var options = PatcherOptions.Parse(new[] { "fix", "in.exe" });

        Assert.AreEqual("in.exe", options.InputPath);
    }

    [TestMethod]
    [DataRow("--help")]
    [DataRow("-h")]
    [DataRow("/?")]
    public void HelpFlags_ShowHelp(string flag)
    {
        Assert.IsTrue(PatcherOptions.Parse(new[] { flag }).ShowHelp);
    }

    [TestMethod]
    public void UnknownOption_IsAnError()
    {
        var error = Assert.ThrowsException<PatchException>(() => PatcherOptions.Parse(new[] { "--frobnicate" }));

        StringAssert.Contains(error.Message, "--frobnicate");
    }

    [TestMethod]
    public void TooManyPaths_IsAnError()
    {
        Assert.ThrowsException<PatchException>(() => PatcherOptions.Parse(new[] { "a.exe", "b.exe", "c.exe" }));
    }
}
