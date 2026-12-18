using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Services.Resilience;
using RedShirt.Example.Api.Common.SecretManagers.Core.Exceptions;
using System.Net;
using VaultSharp.Core;

namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.UnitTests.Tests.Services.Resilience;

public class VaultExceptionArbiterServiceTests
{
    private readonly VaultExceptionArbiterService _arbiter = new();

    [Theory]
    [InlineData(400, true, false, false)]
    [InlineData(401, true, false, true)]
    [InlineData(403, true, false, true)]
    [InlineData(404, true, false, true)]
    [InlineData(405, true, false, false)]
    [InlineData(412, true, true, true)]
    [InlineData(429, true, true, true)]
    [InlineData(473, true, true, true)]
    [InlineData(500, true, true, true)]
    [InlineData(502, true, true, true)]
    [InlineData(503, true, true, true)]
    [InlineData(504, true, true, true)]
    public void VaultApiException_ClassifiedByStatus(int status, bool expected, bool transient, bool solvable)
    {
        var report = _arbiter.GetReport(new VaultApiException((HttpStatusCode) status, "error"));

        Assert.False(report.AlreadyHandled);
        Assert.Equal(expected, report.IsExpected);
        Assert.Equal(transient, report.CouldBeTransient);
        Assert.Equal(solvable, report.CouldBeExternallySolvable);
    }

    [Fact]
    public void VaultApiException_WithoutStatus_IsUnexpected()
    {
        var report = _arbiter.GetReport(new VaultApiException("no status"));

        Assert.False(report.IsExpected);
    }

    [Fact]
    public void HttpRequestException_IsTransient()
    {
        var report = _arbiter.GetReport(new HttpRequestException("connection refused"));

        Assert.True(report.IsExpected);
        Assert.True(report.CouldBeTransient);
    }

    [Fact]
    public void TaskCanceledException_IsTransient()
    {
        var report = _arbiter.GetReport(new TaskCanceledException("timeout"));

        Assert.True(report.IsExpected);
        Assert.True(report.CouldBeTransient);
    }

    [Fact]
    public void UnknownException_IsUnexpected()
    {
        var report = _arbiter.GetReport(new InvalidOperationException());

        Assert.False(report.IsExpected);
        Assert.False(report.CouldBeTransient);
    }

    [Fact]
    public void SingleInnerAggregate_IsUnwrapped()
    {
        var report = _arbiter.GetReport(
            new AggregateException(new VaultApiException(HttpStatusCode.ServiceUnavailable, "sealed")));

        Assert.True(report.IsExpected);
        Assert.True(report.CouldBeTransient);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void ApiSecretManagerException_IsAlreadyHandled(bool isHandled, bool transient, bool expectRetry)
    {
        var report = _arbiter.GetReport(new ApiSecretManagerException("x")
            {IsHandled = isHandled, CouldBeTransient = transient, CouldBeExternallySolvable = true});

        Assert.True(report.AlreadyHandled);
        Assert.True(report.IsExpected);
        Assert.Equal(expectRetry, report.CouldBeTransient);
        Assert.True(report.CouldBeExternallySolvable);
    }

    [Fact]
    public void Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => _arbiter.GetReport(null!));
    }
}
