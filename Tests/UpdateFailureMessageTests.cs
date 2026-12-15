using System.IO;
using System.ComponentModel;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>When an update cannot run, the user is told the real reason and what to do, not one generic line.</summary>
public class UpdateFailureMessageTests
{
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

    [Theory]
    [InlineData(false, false, "SameStandardToken")]
    [InlineData(false, true, "SameStandardToken")]
    [InlineData(true, true, "StandardToken")]
    [InlineData(true, false, "SameElevatedToken")]   // UAC off or built-in Administrator: update with the same token
    public void HandoffModeFollowsWhetherAStandardTokenExists(bool elevated, bool hasLinkedToken, string expected) =>
        Assert.Equal(expected, DeElevatedLauncher.PlanHandoff(elevated, hasLinkedToken).ToString());

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]   // a standard token exists, so the helper must use it and never run elevated
    public void TheHelperRunsElevatedOnlyWhenNothingLowerExists(bool elevated, bool hasLinkedToken, bool allowed) =>
        Assert.Equal(allowed, DeElevatedLauncher.HelperMayRunElevated(elevated, hasLinkedToken));

    [Theory]
    [InlineData("S-1", 2, 3L, "S-1", 2, 3L, true)]
    [InlineData("S-1", 2, 3L, "S-2", 2, 3L, false)]   // another user
    [InlineData("S-1", 2, 3L, "S-1", 1, 3L, false)]   // another Windows session
    [InlineData("S-1", 2, 3L, "S-1", 2, 4L, false)]   // another logon
    [InlineData(null, 2, 3L, null, 2, 3L, false)]
    public void SameLogonNeedsTheSameUserSessionAndLogon(string? sid, int session, long logon, string? otherSid, int otherSession, long otherLogon, bool same) =>
        Assert.Equal(same, DeElevatedLauncher.IsSameLogon(sid, session, logon, otherSid, otherSession, otherLogon));
}
