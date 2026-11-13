using NetOps.Workspace.Models;
using NetOps.Workspace.Services;
using Xunit;

namespace NetOps.Workspace.Tests;

public sealed class XiqProfileValidationTests
{
    [Fact]
    public void SeparateCredentialsDisabled_DoesNotRequireValues()
        => Assert.Null(XiqProfileValidation.SeparateSessionCredentialsError(new XiqProfile()));

    [Theory]
    [InlineData("", "")]
    [InlineData("admin", "")]
    [InlineData("", "secret")]
    public void SeparateCredentialsEnabled_RequiresUsernameAndPassword(string user, string password)
    {
        var profile = new XiqProfile { SessionCreds = true, SessionUser = user, SessionPassword = password };

        Assert.NotNull(XiqProfileValidation.SeparateSessionCredentialsError(profile));
    }

    [Fact]
    public void SeparateCredentialsEnabled_AcceptsCompleteCredentials()
    {
        var profile = new XiqProfile { SessionCreds = true, SessionUser = "admin", SessionPassword = "secret" };

        Assert.Null(XiqProfileValidation.SeparateSessionCredentialsError(profile));
    }
}
