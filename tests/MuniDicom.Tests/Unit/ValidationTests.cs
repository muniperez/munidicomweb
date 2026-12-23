using MuniDicom.Core.Dicom;
using MuniDicom.Core.Storage;
using MuniDicom.Server.Hosting;

namespace MuniDicom.Tests.Unit;

public sealed class ValidationTests
{
    [Theory]
    [InlineData("1.2.840.10008.5.1.4.1.1.7", true)]
    [InlineData("1", true)]
    [InlineData("", false)]
    [InlineData("1..2", false)]
    [InlineData(".1.2", false)]
    [InlineData("1.2.", false)]
    [InlineData("1.2.abc", false)]
    [InlineData("../../etc/passwd", false)]
    [InlineData("1.2/3", false)]
    public void StrictUidValidation(string uid, bool valid) => Assert.Equal(valid, DicomIdentifierValidator.IsValidUid(uid));

    [Fact]
    public void UidLongerThan64_IsInvalid() => Assert.False(DicomIdentifierValidator.IsValidUid("1." + new string('2', 63)));

    [Theory]
    [InlineData("Microsoft.Default", true)]
    [InlineData("tenant-42", true)]
    [InlineData("doctor_7.a", true)]
    [InlineData("..", false)]
    [InlineData(".", false)]
    [InlineData("a/b", false)]
    [InlineData("a b", false)]
    [InlineData("", false)]
    public void PartitionNameValidation(string name, bool valid) => Assert.Equal(valid, DicomIdentifierValidator.IsValidPartitionName(name));

    [Fact]
    public void PartitionNameLongerThan64_IsInvalid() => Assert.False(DicomIdentifierValidator.IsValidPartitionName(new string('a', 65)));

    [Theory]
    [InlineData("a/../b")]
    [InlineData("/abs")]
    [InlineData("a\\b")]
    [InlineData("a//b")]
    public void UnsafeBlobKeys_AreRejected(string key) => Assert.Throws<ArgumentException>(() => BlobKeys.EnsureSafe(key));

    [Fact]
    public void BlobKey_IsBuiltFromValidatedSegments()
    {
        Assert.Equal("p/1.2/1.3/1.4/42.dcm", BlobKeys.Instance("p", "1.2", "1.3", "1.4", 42));
        Assert.ThrowsAny<Exception>(() => BlobKeys.Instance("..", "1.2", "1.3", "1.4", 1));
        Assert.ThrowsAny<Exception>(() => BlobKeys.Instance("p", "..", "1.3", "1.4", 1));
    }

    [Fact]
    public void DatabaseUrl_IsConvertedToNpgsqlConnectionString()
    {
        var cs = MuniDicomHostingExtensions.ConvertDatabaseUrl("postgres://user:p%40ss@db.example.com:6543/dicom?sslmode=require");
        Assert.Contains("Host=db.example.com", cs);
        Assert.Contains("Port=6543", cs);
        Assert.Contains("Database=dicom", cs);
        Assert.Contains("Username=user", cs);
        Assert.Contains("Password=p@ss", cs);
        Assert.Contains("SSL Mode=Require", cs);
        Assert.Equal("Host=x;Database=y", MuniDicomHostingExtensions.ConvertDatabaseUrl("Host=x;Database=y"));
    }

    [Theory]
    [InlineData("John^Doe", " JOHN DOE ")]
    [InlineData("Pérez^José", " PEREZ JOSE ")]
    public void PersonNameWords_AreNormalized(string name, string expected) => Assert.Equal(expected, DicomText.PersonNameWords(name));

    [Theory]
    [InlineData("AB*", "AB%")]
    [InlineData("A?C", "A_C")]
    [InlineData("50%_x", "50\\%\\_x")]
    public void WildcardsAreTranslatedAndLiteralsEscaped(string input, string expected) => Assert.Equal(expected, DicomText.WildcardToLike(input));
}
