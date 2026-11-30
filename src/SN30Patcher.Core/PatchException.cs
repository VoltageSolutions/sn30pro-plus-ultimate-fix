using System;

namespace SN30Fix.Patcher;

/// <summary>A problem that stops the patch, reported to the user as a plain message.</summary>
public sealed class PatchException : Exception
{
    public PatchException()
    {
    }

    public PatchException(string message)
        : base(message)
    {
    }

    public PatchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
