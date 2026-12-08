using System.Net;
using SimpleLauncher.Core.Services;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the classifier that keeps expected external HTTP conditions (rate limits and
///     hosting/WAF blocks) out of the bug-report feed.
/// </summary>
public class ExpectedHttpStatusTests
{
    [Fact]
    public void TooManyRequests_IsExpected()
    {
        Assert.True(ExpectedHttpStatus.IsExpectedExternalCondition(HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public void HostingBlockedTeapot_IsExpected()
    {
        Assert.True(ExpectedHttpStatus.IsExpectedExternalCondition(ExpectedHttpStatus.BlockedByHosting));
        Assert.Equal(418, (int)ExpectedHttpStatus.BlockedByHosting);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Created)]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public void OtherStatusCodes_AreNotExpected(HttpStatusCode statusCode)
    {
        Assert.False(ExpectedHttpStatus.IsExpectedExternalCondition(statusCode));
    }
}
