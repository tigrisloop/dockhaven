using System.IO;
using System.ComponentModel;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>When an update cannot run, the user is told the real reason and what to do, not one generic line.</summary>
public class UpdateFailureMessageTests
{
    [Fact]
    public void NoStandardTokenMeansUacIsOffOrTheBuiltInAdministrator()
    {
        var ex = new UpdateHandoffException(HandoffProblem.NoStandardToken, "no linked token");
        Assert.Equal("UpdateNoStandardSession", DeElevatedLauncher.FailureTextKey(ex, InstallScope.CurrentUser, elevated: true));
    }

    [Fact]
    public void DifferentAdministratorIsNamedAsSuch()
    {
        var ex = new UpdateHandoffException(HandoffProblem.DifferentUser, "other user");
        Assert.Equal("UpdateDifferentUser", DeElevatedLauncher.FailureTextKey(ex, InstallScope.AllUsers, elevated: true));
    }

    [Fact]
    public void AllUsersInstallThatCouldNotBePreparedPointsAtTheAdministratorPrompt()
    {
        Assert.Equal("UpdateNeedsAdminApproval",
            DeElevatedLauncher.FailureTextKey(new InvalidOperationException("helper could not prepare setup"), InstallScope.AllUsers, elevated: false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OtherFailuresKeepTheGenericMessages(bool elevated)
    {
        Assert.Null(DeElevatedLauncher.FailureTextKey(new IOException("network"), InstallScope.CurrentUser, elevated));
        Assert.Null(DeElevatedLauncher.FailureTextKey(new IOException("network"), InstallScope.AllUsers, elevated));
    }

    [Fact]
    public void AnUpdateHandoffExceptionStillCountsAsAnInvalidOperation()
    {
        // The update flow catches InvalidOperationException; the new type must not slip past it.
        Assert.IsAssignableFrom<InvalidOperationException>(new UpdateHandoffException(HandoffProblem.DifferentUser, "x"));
    }

    [Fact]
    public void ErrorNoSuchLogonSessionIsTheNoLinkedTokenCode() =>
        Assert.Equal(HandoffProblem.NoStandardToken, DeElevatedLauncher.ProblemForTokenError(1312));

    [Fact]
    public void OtherTokenErrorsAreNotMistakenForUacOff() =>
        Assert.Null(DeElevatedLauncher.ProblemForTokenError(5));
}
