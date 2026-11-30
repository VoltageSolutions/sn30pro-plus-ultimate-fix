using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace SN30Fix.Patcher.Tests;

[TestClass]
public sealed class KnownBuildsTests
{
    private const string TestedBuild = "56c50445ea8733e119bcc3e0bdfa02566972a47c63f4e4905ad93e5b9cd0a25e";

    [TestMethod]
    public void TestedBuild_IsRecognised_InAnyCase()
    {
        Assert.IsNotNull(KnownBuilds.Describe(TestedBuild));
        Assert.IsNotNull(KnownBuilds.Describe(TestedBuild.ToUpperInvariant()));
    }

    [TestMethod]
    public void OtherHash_IsUnknown()
    {
        Assert.IsNull(KnownBuilds.Describe(new string('0', 64)));
    }

    [TestMethod]
    public void ComputeSha256_MatchesAKnownValue()
    {
        // SHA-256 of the ASCII string "abc" (FIPS 180-2 test vector).
        var hash = UltimateSoftwarePatcher.ComputeSha256(System.Text.Encoding.ASCII.GetBytes("abc"));

        Assert.AreEqual("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", hash);
    }
}
