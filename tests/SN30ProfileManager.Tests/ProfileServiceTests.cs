using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace SN30Fix.ProfileManager.Tests;

[TestClass]
public sealed class ProfileServiceTests
{
    private static ProfileService CreateService(FakeSN30Plus controller, List<TimeSpan>? waits = null) =>
        new(controller, wait => waits?.Add(wait));

    [TestMethod]
    public void Handshake_PausesStreamBeforeAskingForVersion()
    {
        var controller = new FakeSN30Plus();

        var answered = CreateService(controller).Handshake();

        Assert.IsTrue(answered);
        CollectionAssert.AreEqual(new[] { "stream off", "version" }, controller.Log);
        Assert.IsFalse(controller.StreamOn);
    }

    [TestMethod]
    public void Read_ReturnsTheControllersRecord()
    {
        var stored = TestRecords.Sample(0x42);
        var controller = new FakeSN30Plus(stored);

        var record = CreateService(controller).Read();

        Assert.IsNotNull(record);
        Assert.AreEqual(new ProfileRecord(stored), record);
        Assert.AreEqual(0xA2FFFFFFu, record!.Flag);
        Assert.AreEqual((ushort)1946, record.DataLength);
    }

    [TestMethod]
    public void Read_WithoutTheHandshake_IsWhatBreaksOn602()
    {
        // The same call order the unpatched Ultimate Software uses: version while streaming, then pause, then read.
        var controller = new FakeSN30Plus();
        var record = new byte[ProfileRecord.Size];

        controller.WriteReport(ControllerProtocol.VersionRequest(), ControllerProtocol.ReportLength);
        controller.WriteReport(ControllerProtocol.ReportState(streamOn: false), ControllerProtocol.CommandLength);

        Assert.IsFalse(controller.ReadRecord(record));
    }

    [TestMethod]
    public void Read_ReturnsNull_WhenTheControllerDoesNotAnswer()
    {
        var controller = new FakeSN30Plus { ReadsBeforeFailure = 0 };

        Assert.IsNull(CreateService(controller).Read());
    }

    [TestMethod]
    public void ResumeStream_TurnsButtonReportsBackOn()
    {
        var controller = new FakeSN30Plus();
        var service = CreateService(controller);
        service.Read();

        service.ResumeStream();

        Assert.IsTrue(controller.StreamOn);
        Assert.AreEqual("stream on", controller.Log.Last());
    }

    [TestMethod]
    public void Restore_WritesTheBackup_AndVerifiesIt()
    {
        var current = TestRecords.Sample(0x01);
        var backup = new ProfileRecord(TestRecords.Sample(0x02));
        var controller = new FakeSN30Plus(current);
        var waits = new List<TimeSpan>();
        ProfileRecord? savedBeforeWrite = null;

        var result = CreateService(controller, waits).Restore(backup, before => savedBeforeWrite = before);

        Assert.AreEqual(RestoreOutcome.Verified, result.Outcome);
        Assert.IsTrue(result.WriteAccepted);
        Assert.AreEqual(new ProfileRecord(current), result.Before);
        Assert.AreEqual(backup, result.After);
        Assert.AreEqual(new ProfileRecord(current), savedBeforeWrite);
        CollectionAssert.AreEqual(backup.ToArray(), controller.StoredRecord);
        CollectionAssert.Contains(waits, TimeSpan.FromMilliseconds(1200));
    }

    [TestMethod]
    public void Restore_SavesTheSafetyCopy_BeforeWriting()
    {
        var controller = new FakeSN30Plus();
        var logAtSafetyCopy = new List<string>();

        CreateService(controller).Restore(new ProfileRecord(TestRecords.Sample(0x02)), _ => logAtSafetyCopy.AddRange(controller.Log));

        CollectionAssert.DoesNotContain(logAtSafetyCopy, "write record");
        CollectionAssert.Contains(controller.Log, "write record");
    }

    [TestMethod]
    public void Restore_WritesNothing_WhenTheSafetyCopyFails()
    {
        var controller = new FakeSN30Plus();
        var original = controller.StoredRecord;

        Assert.ThrowsException<InvalidOperationException>(() =>
            CreateService(controller).Restore(new ProfileRecord(TestRecords.Sample(0x02)), _ => throw new InvalidOperationException("disk full")));

        CollectionAssert.DoesNotContain(controller.Log, "write record");
        CollectionAssert.AreEqual(original, controller.StoredRecord);
    }

    [TestMethod]
    public void Restore_WritesNothing_WhenTheControllerCannotBeReadFirst()
    {
        var controller = new FakeSN30Plus { ReadsBeforeFailure = 0 };

        var result = CreateService(controller).Restore(new ProfileRecord(TestRecords.Sample(0x02)), _ => Assert.Fail("no safety copy without a read"));

        Assert.AreEqual(RestoreOutcome.NotWrittenCouldNotRead, result.Outcome);
        CollectionAssert.DoesNotContain(controller.Log, "write record");
    }

    [TestMethod]
    public void Restore_ReportsAMismatch_WhenTheControllerStoresSomethingElse()
    {
        var controller = new FakeSN30Plus { CorruptNextWrite = true };

        var result = CreateService(controller).Restore(new ProfileRecord(TestRecords.Sample(0x02)), _ => { });

        Assert.AreEqual(RestoreOutcome.Mismatch, result.Outcome);
        Assert.IsNotNull(result.After);
    }

    [TestMethod]
    public void Restore_ReportsAFailedReadBack()
    {
        var controller = new FakeSN30Plus { ReadsBeforeFailure = 1 };

        var result = CreateService(controller).Restore(new ProfileRecord(TestRecords.Sample(0x02)), _ => { });

        Assert.AreEqual(RestoreOutcome.ReadBackFailed, result.Outcome);
        Assert.IsTrue(result.WriteAccepted);
        Assert.IsNull(result.After);
    }
}
