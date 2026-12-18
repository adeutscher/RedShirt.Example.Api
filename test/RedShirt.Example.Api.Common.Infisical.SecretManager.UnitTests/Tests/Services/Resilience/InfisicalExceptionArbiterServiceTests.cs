using RedShirt.Example.Api.Common.Infisical.SecretManager.Services.Resilience;
using RedShirt.Example.Api.Common.SecretManagers.Core.Exceptions;
using System.Net;
using System.Text.Json;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.UnitTests.Tests.Services.Resilience;

public class InfisicalExceptionArbiterServiceTests
{
    private readonly InfisicalExceptionArbiterService _arbiter = new();

    [Theory]
    [InlineData(400, false, false)]
    [InlineData(401, false, true)]
    [InlineData(403, false, true)]
    [InlineData(404, false, true)]
    [InlineData(408, true, true)]
    [InlineData(409, false, false)]
    [InlineData(422, false, false)]
    [InlineData(429, true, true)]
    [InlineData(500, true, true)]
    [InlineData(502, true, true)]
    [InlineData(503, true, true)]
    public void HttpStatus_IsClassified(int status, bool transient, bool solvable)
    {
        var report = _arbiter.GetReport(new HttpRequestException("x", null, (HttpStatusCode) status));

        Assert.False(report.AlreadyHandled);
        Assert.True(report.IsExpected);
        Assert.Equal(transient, report.CouldBeTransient);
        Assert.Equal(solvable, report.CouldBeExternallySolvable);
    }

    [Fact]
    public void HttpRequestException_WithoutStatus_IsTransient()
    {
        var report = _arbiter.GetReport(new HttpRequestException("connection refused"));

        Assert.True(report.IsExpected);
        Assert.True(report.CouldBeTransient);
    }

    [Fact]
    public void TaskCanceledException_IsTransient()
    {
        var report = _arbiter.GetReport(new TaskCanceledException("timeout"));

        Assert.True(report.CouldBeTransient);
    }

    [Fact]
    public void JsonException_IsUnexpected()
    {
        var report = _arbiter.GetReport(new JsonException("bad body"));

        Assert.False(report.IsExpected);
    }

    [Fact]
    public void SingleInnerAggregate_IsUnwrapped()
    {
        var report = _arbiter.GetReport(new AggregateException(
            new HttpRequestException("x", null, HttpStatusCode.NotFound)));

        Assert.True(report.IsExpected);
        Assert.False(report.CouldBeTransient);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void ApiSecretManagerException_IsAlreadyHandled(bool isHandled, bool transient, bool expectRetry)
    {
        var report = _arbiter.GetReport(new ApiSecretManagerException("x")
            {IsHandled = isHandled, CouldBeTransient = transient, CouldBeExternallySolvable = false});

        Assert.True(report.AlreadyHandled);
        Assert.Equal(expectRetry, report.CouldBeTransient);
        Assert.False(report.CouldBeExternallySolvable);
    }

    [Fact]
    public void Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => _arbiter.GetReport(null!));
    }
}
