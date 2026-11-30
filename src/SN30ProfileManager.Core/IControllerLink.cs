namespace SN30Fix.ProfileManager;

/// <summary>
/// The USB calls the profile manager needs. The real implementation uses 8BitDo's 8BitDoAdvance.dll; tests use a fake.
/// </summary>
public interface IControllerLink
{
    /// <summary>Finds the SN30 Pro+ in D-Input mode and opens it. False if it isn't connected.</summary>
    bool Connect();

    /// <summary>Writes the first <paramref name="length"/> bytes of an output report. False if the write failed.</summary>
    bool WriteReport(byte[] report, int length);

    /// <summary>Reads one 64-byte input report, waiting briefly (about 30 ms). False if nothing arrived.</summary>
    bool TryReadReport(byte[] buffer);

    /// <summary>Reads the whole profile record into <paramref name="record"/> (8BitDo's readNewSN30Plus).</summary>
    bool ReadRecord(byte[] record);

    /// <summary>Writes the whole profile record (8BitDo's writeNewSN30Plus).</summary>
    bool WriteRecord(byte[] record);
}
