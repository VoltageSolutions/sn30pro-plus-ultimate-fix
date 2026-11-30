using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace SN30Fix.ProfileManager;

/// <summary>The SN30 Pro+ profile record: 1952 bytes holding every custom setting (key maps, sticks, triggers, vibration, macros).</summary>
public sealed class ProfileRecord : IEquatable<ProfileRecord>
{
    /// <summary>Size of the record in bytes (0x7A0).</summary>
    public const int Size = 0x7A0;

    private readonly byte[] bytes;

    public ProfileRecord(byte[] bytes)
    {
        if (bytes is null)
        {
            throw new ArgumentNullException(nameof(bytes));
        }

        if (bytes.Length != Size)
        {
            throw new ArgumentException($"a profile record is {Size} bytes; this is {bytes.Length}.", nameof(bytes));
        }

        this.bytes = (byte[])bytes.Clone();
    }

    /// <summary>The record's first field (0xA2FFFFFF on a controller with custom profiles).</summary>
    public uint Flag => BitConverter.ToUInt32(bytes, 0);

    /// <summary>The record's length field.</summary>
    public ushort DataLength => BitConverter.ToUInt16(bytes, 4);

    /// <summary>Lower-case hex SHA-256 of the record.</summary>
    public string Sha256
    {
        get
        {
            using var sha = SHA256.Create();
#if NET
            return Convert.ToHexString(sha.ComputeHash(bytes)).ToLowerInvariant();
#else
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
#endif
        }
    }

    /// <summary>Reads a backup file.</summary>
    /// <exception cref="InvalidDataException">The file isn't a 1952-byte record.</exception>
    public static ProfileRecord Load(string path)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length != Size)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} is {data.Length} bytes; a profile backup is {Size} bytes.");
        }

        return new ProfileRecord(data);
    }

    /// <summary>Writes this record to a backup file.</summary>
    public void Save(string path) => File.WriteAllBytes(path, bytes);

    /// <summary>A copy of the raw bytes.</summary>
    public byte[] ToArray() => (byte[])bytes.Clone();

    /// <summary>One-line summary for console output.</summary>
    public string Describe() => $"flag=0x{Flag:X8} data_len={DataLength} sha256={Sha256}";

    public bool Equals(ProfileRecord? other) => other is not null && bytes.SequenceEqual(other.bytes);

    public override bool Equals(object? obj) => obj is ProfileRecord other && Equals(other);

    public override int GetHashCode() => BitConverter.ToInt32(bytes, 0) ^ BitConverter.ToInt32(bytes, Size - 4);
}
