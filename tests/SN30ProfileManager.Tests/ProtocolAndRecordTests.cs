using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace SN30Fix.ProfileManager.Tests;

[TestClass]
public sealed class ControllerProtocolTests
{
    [TestMethod]
    public void VersionRequest_IsTheBytesTheUltimateSoftwareSends()
    {
        var report = ControllerProtocol.VersionRequest();

        Assert.AreEqual(64, report.Length);
        CollectionAssert.AreEqual(new byte[] { 0x81, 0x05, 0x00, 0x21, 0x01, 0x00 }, report[..6]);
    }

    [TestMethod]
    [DataRow(false, (byte)0)]
    [DataRow(true, (byte)1)]
    public void ReportState_IsCommand07WithTheStateAsArgument(bool streamOn, byte state)
    {
        var report = ControllerProtocol.ReportState(streamOn);

        CollectionAssert.AreEqual(new byte[] { 0x81, 0x11, 0x04, 0x07, 0, 0, 0, state, 0, 0, 0 }, report[..11]);
    }

    [TestMethod]
    public void SimpleCommand_WritesTheArgumentLittleEndian()
    {
        var report = ControllerProtocol.SimpleCommand(0x0A, 0x04030201);

        CollectionAssert.AreEqual(new byte[] { 0x81, 0x11, 0x04, 0x0A, 0, 0, 0, 0x01, 0x02, 0x03, 0x04 }, report[..11]);
    }

    [TestMethod]
    public void VersionReply_IsRecognisedAndParsed()
    {
        var reply = new byte[64];
        reply[0] = 0x02;
        reply[1] = 0x22;
        reply[2] = 0x5A;
        reply[3] = 0x02;

        Assert.IsTrue(ControllerProtocol.IsVersionReply(reply));
        Assert.AreEqual(602, ControllerProtocol.ParseVersion(reply));
    }

    [TestMethod]
    public void GamepadReport_IsNotAVersionReply()
    {
        var report = new byte[64];
        report[0] = 0x03;
        report[1] = 0x0F;

        Assert.IsFalse(ControllerProtocol.IsVersionReply(report));
    }
}

[TestClass]
public sealed class ProfileRecordTests
{
    [TestMethod]
    public void Constructor_RejectsTheWrongSize()
    {
        Assert.ThrowsException<ArgumentException>(() => _ = new ProfileRecord(new byte[100]));
    }

    [TestMethod]
    public void Constructor_CopiesTheBytes()
    {
        var bytes = TestRecords.Sample(0x05);
        var record = new ProfileRecord(bytes);

        bytes[10] ^= 0xFF;

        Assert.AreNotEqual(bytes[10], record.ToArray()[10]);
    }

    [TestMethod]
    public void Header_IsDecoded()
    {
        var record = new ProfileRecord(TestRecords.Sample(0x05));

        Assert.AreEqual(0xA2FFFFFFu, record.Flag);
        Assert.AreEqual((ushort)1946, record.DataLength);
        StringAssert.Contains(record.Describe(), "flag=0xA2FFFFFF data_len=1946");
    }

    [TestMethod]
    public void Equality_ComparesEveryByte()
    {
        var a = TestRecords.Sample(0x05);
        var b = TestRecords.Sample(0x05);
        b[ProfileRecord.Size - 1] ^= 1;

        Assert.AreEqual(new ProfileRecord(a), new ProfileRecord(TestRecords.Sample(0x05)));
        Assert.AreNotEqual(new ProfileRecord(a), new ProfileRecord(b));
        Assert.AreNotEqual(new ProfileRecord(a).Sha256, new ProfileRecord(b).Sha256);
    }

    [TestMethod]
    public void SaveAndLoad_RoundTrip()
    {
        var path = Path.GetTempFileName();
        try
        {
            var record = new ProfileRecord(TestRecords.Sample(0x09));

            record.Save(path);

            Assert.AreEqual(record, ProfileRecord.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void Load_RejectsFilesOfTheWrongSize()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, new byte[ProfileRecord.Size + 1]);

            var error = Assert.ThrowsException<InvalidDataException>(() => ProfileRecord.Load(path));

            StringAssert.Contains(error.Message, "1952");
        }
        finally
        {
            File.Delete(path);
        }
    }
}

[TestClass]
public sealed class ProfileCommandTests
{
    [TestMethod]
    public void Backup_TakesNoFile()
    {
        var command = ProfileCommand.Parse(new[] { "backup" });

        Assert.AreEqual(ProfileAction.Backup, command!.Action);
        Assert.IsNull(command.File);
    }

    [TestMethod]
    [DataRow("verify", ProfileAction.Verify)]
    [DataRow("RESTORE", ProfileAction.Restore)]
    public void VerifyAndRestore_TakeAFile(string verb, ProfileAction action)
    {
        var command = ProfileCommand.Parse(new[] { verb, "profile.bin" });

        Assert.AreEqual(action, command!.Action);
        Assert.AreEqual("profile.bin", command.File);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("restore")]
    [DataRow("backup extra")]
    [DataRow("erase profile.bin")]
    public void InvalidArguments_AreRejected(string commandLine)
    {
        var args = commandLine.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

        Assert.IsNull(ProfileCommand.Parse(args));
    }
}
