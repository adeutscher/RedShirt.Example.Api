using Microsoft.Extensions.Logging.Abstractions;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Models;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Services.Resilience;
using RedShirt.Example.Api.Common.SecretManagers.Core.Exceptions;
using RedShirt.Example.Api.Common.Services.Utility;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.UnitTests.Tests.Services.Resilience;

public class InfisicalRetryWrapperServiceTests
{
    private static InfisicalExceptionArbiterReport TransientReport()
    {
        return new InfisicalExceptionArbiterReport
        {
            AlreadyHandled = false,
            IsExpected = true,
            CouldBeTransient = true,
            CouldBeExternallySolvable = true
        };
    }

    private static InfisicalExceptionArbiterReport PermanentReport()
    {
        return new InfisicalExceptionArbiterReport
        {
            AlreadyHandled = false,
            IsExpected = true,
            CouldBeTransient = false,
            CouldBeExternallySolvable = false
        };
    }

    private static InfisicalExceptionArbiterReport CriticalReport()
    {
        return new InfisicalExceptionArbiterReport
        {
            AlreadyHandled = false,
            IsExpected = false,
            CouldBeTransient = false,
            CouldBeExternallySolvable = false
        };
    }

    private static InfisicalExceptionArbiterReport AlreadyHandledReport()
    {
        return new InfisicalExceptionArbiterReport
        {
            AlreadyHandled = true,
            IsExpected = true,
            CouldBeTransient = false,
            CouldBeExternallySolvable = true
        };
    }

    private static Mock<ISleepService> CreateSleepService(IList<TimeSpan>? capturedDelays = null)
    {
        var sleep = new Mock<ISleepService>(MockBehavior.Strict);
        sleep.Setup(s => s.DelayAsync(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Returns<TimeSpan, CancellationToken>((delay, _) =>
            {
                capturedDelays?.Add(delay);
                return Task.CompletedTask;
            });
        return sleep;
    }

    [Fact]
    public async Task RunAsync_WhenAlreadyHandled_RethrowsWithoutWrapping()
    {
        var inner = new ApiSecretManagerException("already wrapped")
            {CouldBeTransient = false, IsHandled = true, CouldBeExternallySolvable = true};

        var arbiter = new Mock<IInfisicalExceptionArbiterService>(MockBehavior.Strict);
        arbiter.Setup(a => a.GetReport(inner)).Returns(AlreadyHandledReport());

        var sleep = CreateSleepService();
        var wrapper =
            new InfisicalRetryWrapperService(arbiter.Object, NullLogger<InfisicalRetryWrapperService>.Instance,
                sleep.Object);

        var thrown = await Assert.ThrowsAsync<ApiSecretManagerException>(() =>
            wrapper.RunAsync<string>(_ => throw inner, TestContext.Current.CancellationToken));

        Assert.Same(inner, thrown);
        Assert.Equal(inner.CouldBeExternallySolvable, thrown.CouldBeExternallySolvable);
    }

    [Fact]
    public async Task RunAsync_WhenCriticalFailure_ThrowsRaw()
    {
        var inner = new InvalidOperationException("critical");

        var arbiter = new Mock<IInfisicalExceptionArbiterService>(MockBehavior.Strict);
        arbiter.Setup(a => a.GetReport(inner)).Returns(CriticalReport());

        var sleep = CreateSleepService();
        var wrapper =
            new InfisicalRetryWrapperService(arbiter.Object, NullLogger<InfisicalRetryWrapperService>.Instance,
                sleep.Object);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            wrapper.RunAsync<string>(_ => throw inner, TestContext.Current.CancellationToken));

        Assert.Same(inner, thrown);
    }

    [Fact]
    public async Task RunAsync_WhenFuncSucceeds_ReturnsResultWithoutSleeping()
    {
        var arbiter = new Mock<IInfisicalExceptionArbiterService>(MockBehavior.Strict);
        var sleep = CreateSleepService();
        var wrapper =
            new InfisicalRetryWrapperService(arbiter.Object, NullLogger<InfisicalRetryWrapperService>.Instance,
                sleep.Object);

        var result = await wrapper.RunAsync(_ => Task.FromResult("secret"), TestContext.Current.CancellationToken);

        Assert.Equal("secret", result);
        arbiter.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RunAsync_WhenPermanentFailure_WrapsWithoutRetry()
    {
        var attempts = 0;
        var inner = new InvalidOperationException("permanent");

        var arbiter = new Mock<IInfisicalExceptionArbiterService>(MockBehavior.Strict);
        arbiter.Setup(a => a.GetReport(inner)).Returns(PermanentReport());

        var sleep = CreateSleepService();
        var wrapper =
            new InfisicalRetryWrapperService(arbiter.Object, NullLogger<InfisicalRetryWrapperService>.Instance,
                sleep.Object);

        var thrown = await Assert.ThrowsAsync<ApiSecretManagerException>(() => wrapper.RunAsync<string>(
            _ =>
            {
                attempts++;
                throw inner;
            },
            TestContext.Current.CancellationToken));

        Assert.Equal(1, attempts);
        Assert.Same(inner, thrown.InnerException);
        Assert.True(thrown.IsHandled);
        Assert.False(thrown.CouldBeTransient);
        Assert.False(thrown.CouldBeExternallySolvable);
        Assert.Empty(sleep.Invocations);
    }

    [Fact]
    public async Task RunAsync_WhenTransientFailuresExhaustRetries_WrapsAsApiSecretManagerException()
    {
        var attempts = 0;
        var delays = new List<TimeSpan>();
        var inner = new TimeoutException("still failing");

        var arbiter = new Mock<IInfisicalExceptionArbiterService>(MockBehavior.Strict);
        arbiter.Setup(a => a.GetReport(It.IsAny<Exception>())).Returns(TransientReport());

        var sleep = CreateSleepService(delays);
        var wrapper =
            new InfisicalRetryWrapperService(arbiter.Object, NullLogger<InfisicalRetryWrapperService>.Instance,
                sleep.Object);

        var thrown = await Assert.ThrowsAsync<ApiSecretManagerException>(() => wrapper.RunAsync<string>(
            _ =>
            {
                attempts++;
                throw inner;
            },
            TestContext.Current.CancellationToken));

        Assert.Same(inner, thrown.InnerException);
        Assert.True(thrown.CouldBeTransient);
        Assert.True(thrown.IsHandled);
        Assert.True(thrown.CouldBeExternallySolvable);
        Assert.Equal(4, attempts);
        Assert.Equal(
            [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)],
            delays);
    }

    [Fact]
    public async Task RunAsync_WhenTransientThenSucceeds_RetriesWithBackoff()
    {
        var attempts = 0;
        var delays = new List<TimeSpan>();

        var arbiter = new Mock<IInfisicalExceptionArbiterService>(MockBehavior.Strict);
        arbiter.Setup(a => a.GetReport(It.IsAny<Exception>())).Returns(TransientReport());

        var sleep = CreateSleepService(delays);
        var wrapper =
            new InfisicalRetryWrapperService(arbiter.Object, NullLogger<InfisicalRetryWrapperService>.Instance,
                sleep.Object);

        var result = await wrapper.RunAsync(
            _ =>
            {
                attempts++;
                if (attempts == 1)
                {
                    throw new TimeoutException("retry once");
                }

                return Task.FromResult("ok");
            },
            TestContext.Current.CancellationToken);

        Assert.Equal("ok", result);
        Assert.Equal(2, attempts);
        Assert.Equal([TimeSpan.FromSeconds(1)], delays);
    }
}