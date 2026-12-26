using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Personalities.Api.Auth;
using Personalities.Api.Repositories;

namespace Personalities.Api.Tests.Unit;

public class PasswordAndEmailTests
{
    [Fact]
    public void Hash_IsSalted_AndVerifies()
    {
        var service = new PasswordService();
        var password = Guid.NewGuid().ToString();
        var hash = service.Hash(password);

        Assert.DoesNotContain(password, hash);
        Assert.NotEqual(hash, service.Hash(password));
        Assert.Equal(PasswordVerificationResult.Success, service.Verify(hash, password));
        Assert.Equal(PasswordVerificationResult.Failed, service.Verify(hash, password.ToUpperInvariant() + "x"));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("               ", false)]
    [InlineData("123456789", false)]
    [InlineData("1234567890", true)]
    public void ValidateNew_RequiresTenCharacters(string? password, bool valid) =>
        Assert.Equal(valid, PasswordService.ValidateNew(password) == null);

    [Fact]
    public void ValidateNew_CapsTheLength()
    {
        Assert.Null(PasswordService.ValidateNew(new string('a', 128)));
        Assert.NotNull(PasswordService.ValidateNew(new string('a', 129)));
    }

    [Fact]
    public void NormalizeEmail_DoesNotDependOnTheTurkishCulture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            Assert.Equal("info@example.test", AuthRepository.NormalizeEmail("  INFO@Example.TEST "));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("a@example.test", true)]
    [InlineData("  a@example.test ", true)]
    [InlineData("not-an-email", false)]
    [InlineData("Name <a@example.test>", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidEmail_AcceptsPlainAddressesOnly(string? email, bool valid) =>
        Assert.Equal(valid, AuthRepository.IsValidEmail(email));

    [Theory]
    [InlineData("")]
    [InlineData("PersonalitiesDb")]
    [InlineData("PersonalitiesTest_")]
    [InlineData("personalitiestest_abc")]
    [InlineData("PersonalitiesTest_012345678901234567890")] // 39 characters
    public void TestDatabaseGuard_RefusesOtherDatabases(string name) =>
        Assert.Throws<InvalidOperationException>(() => TestDatabaseSettings.RequireTestDatabase(name));
}
