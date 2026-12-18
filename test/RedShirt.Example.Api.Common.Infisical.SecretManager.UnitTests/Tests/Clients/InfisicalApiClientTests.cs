using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Clients;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Models;
using System.Net;
using System.Text.Json;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.UnitTests.Tests.Clients;

public class InfisicalApiClientTests
{
    private static InfisicalApiClient CreateClient(StubHttpMessageHandler handler,
        InfisicalConfigurationModel? configuration = null)
    {
        configuration ??= new InfisicalConfigurationModel
        {
            SiteUrl = "https://infisical.example.com/base",
            ProjectId = "proj",
            Environment = "dev",
            ClientId = "id",
            ClientSecret = "super-secret"
        };

        var factory = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        factory.Setup(f => f.CreateClient(InfisicalApiClient.HttpClientName))
            .Returns(() => new HttpClient(handler, false) {BaseAddress = configuration.EffectiveSiteUri});

        return new InfisicalApiClient(factory.Object, Options.Create(configuration),
            NullLogger<InfisicalApiClient>.Instance);
    }

    public class LoginAsync
    {
        [Fact]
        public async Task PostsCredentialsAndReturnsToken()
        {
            var handler = new StubHttpMessageHandler()
                .Respond(HttpStatusCode.OK, """{"accessToken":"tok","expiresIn":7200,"tokenType":"Bearer"}""");

            var result = await CreateClient(handler).LoginAsync(TestContext.Current.CancellationToken);

            Assert.Equal("tok", result.AccessToken);
            Assert.Equal(7200, result.ExpiresIn);
            var (request, body) = Assert.Single(handler.Requests);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://infisical.example.com/base/api/v1/auth/universal-auth/login",
                request.RequestUri!.ToString());
            using var json = JsonDocument.Parse(body!);
            Assert.Equal("id", json.RootElement.GetProperty("clientId").GetString());
            Assert.Equal("super-secret", json.RootElement.GetProperty("clientSecret").GetString());
        }

        [Fact]
        public async Task Failure_ThrowsWithStatusAndWithoutClientSecret()
        {
            var handler = new StubHttpMessageHandler()
                .Respond(HttpStatusCode.Unauthorized, """{"message":"Invalid credentials"}""");

            var thrown = await Assert.ThrowsAsync<HttpRequestException>(() =>
                CreateClient(handler).LoginAsync(TestContext.Current.CancellationToken));

            Assert.Equal(HttpStatusCode.Unauthorized, thrown.StatusCode);
            Assert.Contains("Invalid credentials", thrown.Message);
            Assert.DoesNotContain("super-secret", thrown.Message);
        }

        [Fact]
        public async Task MissingAccessToken_ThrowsJsonException()
        {
            var handler = new StubHttpMessageHandler().Respond(HttpStatusCode.OK, """{"expiresIn":10}""");

            await Assert.ThrowsAsync<JsonException>(() =>
                CreateClient(handler).LoginAsync(TestContext.Current.CancellationToken));
        }
    }

    public class GetSecretValueAsync
    {
        [Fact]
        public async Task SendsBearerTokenAndQuery()
        {
            var handler = new StubHttpMessageHandler()
                .Respond(HttpStatusCode.OK, """{"secret":{"secretKey":"DB PASS","secretValue":"v"}}""");

            var result = await CreateClient(handler).GetSecretValueAsync("tok",
                new InfisicalSecretReference("/api/db", "DB.PASS"), TestContext.Current.CancellationToken);

            Assert.Equal("v", result);
            var (request, _) = Assert.Single(handler.Requests);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("tok", request.Headers.Authorization.Parameter);
            Assert.Equal("/base/api/v3/secrets/raw/DB.PASS", request.RequestUri!.AbsolutePath);
            Assert.Equal(
                "?workspaceId=proj&environment=dev&secretPath=%2Fapi%2Fdb&expandSecretReferences=true&include_imports=true",
                request.RequestUri.Query);
        }

        [Fact]
        public async Task HonoursExpandAndImportSettings()
        {
            var handler = new StubHttpMessageHandler()
                .Respond(HttpStatusCode.OK, """{"secret":{"secretValue":"v"}}""");
            var client = CreateClient(handler, new InfisicalConfigurationModel
            {
                ProjectId = "p",
                Environment = "e",
                ClientId = "i",
                ClientSecret = "s",
                ExpandSecretReferences = false,
                IncludeImports = false
            });

            await client.GetSecretValueAsync("tok", new InfisicalSecretReference("/", "A"),
                TestContext.Current.CancellationToken);

            var uri = handler.Requests[0].Request.RequestUri!;
            Assert.Equal("https://app.infisical.com/api/v3/secrets/raw/A", uri.GetLeftPart(UriPartial.Path));
            Assert.Contains("expandSecretReferences=false", uri.Query);
            Assert.Contains("include_imports=false", uri.Query);
        }

        [Theory]
        [InlineData(HttpStatusCode.NotFound)]
        [InlineData(HttpStatusCode.Forbidden)]
        [InlineData(HttpStatusCode.ServiceUnavailable)]
        public async Task Failure_ThrowsWithStatus(HttpStatusCode status)
        {
            var handler = new StubHttpMessageHandler().Respond(status, "<html>gateway</html>", "text/html");

            var thrown = await Assert.ThrowsAsync<HttpRequestException>(() =>
                CreateClient(handler).GetSecretValueAsync("tok", new InfisicalSecretReference("/", "A"),
                    TestContext.Current.CancellationToken));

            Assert.Equal(status, thrown.StatusCode);
            Assert.Contains(((int) status).ToString(), thrown.Message);
            Assert.DoesNotContain("tok", thrown.Message);
        }

        [Fact]
        public async Task LongErrorMessage_IsTruncated()
        {
            var longMessage = new string('x', 1000);
            var handler = new StubHttpMessageHandler()
                .Respond(HttpStatusCode.BadRequest, $$"""{"message":"{{longMessage}}"}""");

            var thrown = await Assert.ThrowsAsync<HttpRequestException>(() =>
                CreateClient(handler).GetSecretValueAsync("tok", new InfisicalSecretReference("/", "A"),
                    TestContext.Current.CancellationToken));

            Assert.DoesNotContain(longMessage, thrown.Message);
            Assert.Contains(new string('x', 256), thrown.Message);
        }

        [Fact]
        public async Task MissingValue_ThrowsJsonException()
        {
            var handler = new StubHttpMessageHandler().Respond(HttpStatusCode.OK, """{"secret":{}}""");

            await Assert.ThrowsAsync<JsonException>(() =>
                CreateClient(handler).GetSecretValueAsync("tok", new InfisicalSecretReference("/", "A"),
                    TestContext.Current.CancellationToken));
        }
    }
}
