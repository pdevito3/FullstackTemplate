namespace FullstackTemplate.Bff.Tests.Integration;

using System.Net;
using System.Net.Http.Json;
using FullstackTemplate.Bff.Proxy;
using FullstackTemplate.Bff.Tests.Fakes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

public class ApiProxyTests
{
    // A cookie that could replace the BFF session cookie, and one more
    private static readonly string ApiPathThatSetsCookies =
        $"/api/v1/items?{EchoApi.SetCookieParameter}={Uri.EscapeDataString("__Host-bff=from-the-api; path=/; secure; httponly")}"
        + $"&{EchoApi.SetCookieParameter}={Uri.EscapeDataString("other=from-the-api; path=/")}";

    [Test]
    public async Task an_anonymous_request_goes_to_the_api_path_with_no_token_and_no_cookie()
    {
        // Arrange
        using var browser = BffApp.Instance.CreateBrowser();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/items?city=x");
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add("Cookie", "other=1");

        // Act
        var echo = await (await browser.SendAsync(request)).ReadEchoAsync();

        // Assert
        echo.Method.ShouldBe("POST");
        echo.Path.ShouldBe("/api/v1/items");
        echo.Headers.ShouldNotContainKey("Authorization");
        echo.Headers.ShouldNotContainKey("Cookie");
        echo.Headers["X-CSRF"].ShouldBe("1");
        echo.Headers["X-Forwarded-Proto"].ShouldBe("https");
        echo.Headers["X-Forwarded-Host"].ShouldBe("localhost");
    }

    [Test]
    public async Task a_signed_in_request_gets_the_access_token_and_no_cookie()
    {
        // Arrange
        using var browser = BffApp.Instance.CreateBrowser();
        await BffApp.SignInAsync(browser, providerQuery: "test_sub=user-proxy");

        // Act
        var response = await browser.GetApiAsync("/api/v1/items");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var echo = await response.ReadEchoAsync();
        echo.Headers["Authorization"].ShouldStartWith("Bearer at-");
        echo.Headers.ShouldNotContainKey("Cookie");
    }

    [Test]
    public async Task a_token_that_expires_soon_is_refreshed_and_the_renewed_cookie_reaches_the_browser()
    {
        // Arrange
        var provider = BffApp.Instance.IdentityProvider;
        using var browser = BffApp.Instance.CreateBrowser();
        // 60 seconds is less than the 120 seconds of RefreshBeforeExpiration, so each call refreshes
        await BffApp.SignInAsync(browser, providerQuery: "test_sub=user-refresh&test_expires_in=60");

        // Act
        var response = await browser.GetApiAsync("/api/v1/items");

        // Assert
        provider.RefreshCount("user-refresh").ShouldBe(1);
        (await response.ReadEchoAsync()).Headers["Authorization"].ShouldStartWith("Bearer at-");
        response.Headers.GetValues("Set-Cookie").ShouldContain(c => c.StartsWith("__Host-bff=", StringComparison.Ordinal));
    }

    [Test]
    public async Task a_token_with_no_expires_in_is_not_refreshed_by_default()
    {
        // Arrange
        var provider = BffApp.Instance.IdentityProvider;
        using var browser = BffApp.Instance.CreateBrowser();
        await BffApp.SignInAsync(browser, providerQuery: "test_sub=user-no-expires-in&test_expires_in=omit");

        // Act & Assert
        (await browser.GetApiAsync("/api/v1/items")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await browser.GetApiAsync("/api/v1/items")).StatusCode.ShouldBe(HttpStatusCode.OK);

        provider.RefreshCount("user-no-expires-in").ShouldBe(0);
    }

    [Test]
    public async Task the_default_access_token_lifetime_applies_to_the_login_and_to_each_refresh_with_no_expires_in()
    {
        // Arrange
        // 60 seconds is less than the 120 seconds of RefreshBeforeExpiration, so each call refreshes
        await using var app = BffApp.StartAnotherInstance(new Dictionary<string, string?>
        {
            ["Auth:DefaultAccessTokenLifetime"] = "00:01:00",
        });
        using var browser = app.CreateBrowser();
        await BffApp.SignInAsync(browser, providerQuery: "test_sub=user-default-lifetime&test_expires_in=omit");

        // Act
        var first = await browser.GetApiAsync("/api/v1/items");

        // Assert
        app.IdentityProvider.RefreshCount("user-default-lifetime").ShouldBe(1);
        var second = await browser.GetApiAsync("/api/v1/items");

        // The second refresh proves that the refreshed token got the lifetime too, not "never expires"
        app.IdentityProvider.RefreshCount("user-default-lifetime").ShouldBe(2);
        (await second.ReadEchoAsync()).Headers["Authorization"].ShouldNotBe((await first.ReadEchoAsync()).Headers["Authorization"]);
    }

    [Test]
    public async Task a_browser_authorization_or_dpop_header_never_reaches_the_api_for_an_anonymous_request()
    {
        // Arrange
        using var browser = BffApp.Instance.CreateBrowser();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/items");
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add("Authorization", "Bearer from-the-browser");
        request.Headers.Add("DPoP", "proof-from-the-browser");

        // Act
        var echo = await (await browser.SendAsync(request)).ReadEchoAsync();

        // Assert
        echo.Headers.ShouldNotContainKey("Authorization");
        echo.Headers.ShouldNotContainKey("DPoP");
    }

    [Test]
    public async Task a_signed_in_request_reaches_the_api_with_only_the_bff_token()
    {
        // Arrange
        using var browser = BffApp.Instance.CreateBrowser();
        await BffApp.SignInAsync(browser, providerQuery: "test_sub=user-only-bff-token");
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/items");
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add("Authorization", "Bearer from-the-browser");
        request.Headers.Add("DPoP", "proof-from-the-browser");

        // Act
        var echo = await (await browser.SendAsync(request)).ReadEchoAsync();

        // Assert
        echo.Headers["Authorization"].ShouldStartWith("Bearer at-");
        echo.Headers["Authorization"].ShouldNotContain("from-the-browser");
        echo.Headers["Authorization"].ShouldNotContain(",");
        echo.Headers.ShouldNotContainKey("DPoP");
    }

    [Test]
    public async Task a_set_cookie_from_the_api_never_reaches_the_browser()
    {
        // Arrange
        using var browser = BffApp.Instance.CreateBrowser();
        await BffApp.SignInAsync(browser, providerQuery: "test_sub=user-api-cookie");

        // Act
        var response = await browser.GetApiAsync(ApiPathThatSetsCookies);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains("Set-Cookie").ShouldBeFalse();
        // The session cookie of the browser still works
        (await browser.GetApiAsync("/bff/user")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task a_set_cookie_from_the_api_is_removed_and_the_renewed_bff_cookie_still_reaches_the_browser()
    {
        // Arrange
        using var browser = BffApp.Instance.CreateBrowser();
        // 60 seconds is less than the 120 seconds of RefreshBeforeExpiration, so the call refreshes and renews the cookie
        await BffApp.SignInAsync(browser, providerQuery: "test_sub=user-api-cookie-refresh&test_expires_in=60");

        // Act
        var response = await browser.GetApiAsync(ApiPathThatSetsCookies);

        // Assert
        BffApp.Instance.IdentityProvider.RefreshCount("user-api-cookie-refresh").ShouldBe(1);
        var cookies = response.Headers.GetValues("Set-Cookie").ToList();
        cookies.ShouldNotContain(c => c.Contains("from-the-api", StringComparison.Ordinal));
        cookies.ShouldNotBeEmpty();
        cookies.ShouldAllBe(c => c.StartsWith("__Host-bff=", StringComparison.Ordinal));
        BffApp.Instance.SessionKeyIn(response).ShouldNotBeNull();
        (await browser.GetApiAsync("/bff/user")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task the_local_api_answers_with_the_header()
    {
        // Arrange
        using var browser = BffApp.Instance.CreateBrowser();

        // Act
        var response = await browser.GetApiAsync("/local-api/hello");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.ReadJsonAsync()).GetProperty("message").GetString().ShouldBe("Hello from BFF!");
    }

    [Test]
    public async Task the_api_root_goes_to_the_api_root_of_the_server()
    {
        // Arrange
        using var browser = BffApp.Instance.CreateBrowser();

        // Act
        var response = await browser.GetApiAsync("/api");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.ReadEchoAsync()).Path.ShouldBe("/api");
    }

    [Test]
    public async Task an_unreachable_server_gives_502()
    {
        // Arrange
        await using var app = BffApp.StartAnotherInstance(new Dictionary<string, string?>
        {
            ["services:server:http:0"] = UnreachableServer.Url,
        });
        using var browser = app.CreateBrowser();

        // Act
        var response = await browser.GetApiAsync("/api/v1/items");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
    }

    [Test]
    public async Task a_connection_to_the_server_that_times_out_gives_502()
    {
        // Arrange
        using var server = new SilentServer();
        await using var app = BffApp.StartAnotherInstance(new Dictionary<string, string?>
        {
            ["services:server:https:0"] = server.Url,
        });
        using var browser = app.CreateBrowser();

        // Act
        var response = await browser.GetApiAsync("/api/v1/items").WaitAsync(TimeSpan.FromSeconds(30));

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
    }

    [Test]
    public async Task a_server_that_does_not_answer_gives_504_at_the_limit()
    {
        // Arrange
        await using var app = BffApp.StartAnotherInstance(new Dictionary<string, string?> { ["Bff:Proxy:ActivityTimeout"] = "00:00:01" });
        using var browser = app.CreateBrowser();

        // Act
        var response = await browser.GetApiAsync("/api/test/hang").WaitAsync(TimeSpan.FromSeconds(15));

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.GatewayTimeout);
    }

    [Test]
    public void the_limits_are_30_seconds_and_5_minutes_for_an_upload_by_default()
    {
        // Act
        var options = BffApp.Instance.Services.GetRequiredService<IOptions<ProxyOptions>>().Value;

        // Assert
        options.ActivityTimeout.ShouldBe(TimeSpan.FromSeconds(30));
        options.UploadActivityTimeout.ShouldBe(TimeSpan.FromMinutes(5));
    }

    [Test]
    public async Task an_upload_waits_for_a_slow_server_that_another_request_does_not_wait_for()
    {
        // Arrange
        await using var app = BffApp.StartAnotherInstance(new Dictionary<string, string?>
        {
            ["Bff:Proxy:ActivityTimeout"] = "00:00:01",
            ["Bff:Proxy:UploadActivityTimeout"] = "00:01:00",
        });
        using var browser = app.CreateBrowser();
        var json = new HttpRequestMessage(HttpMethod.Post, EchoApi.SlowPath) { Content = JsonContent.Create(new { name = "x" }) };
        json.Headers.Add("X-CSRF", "1");
        var upload = new HttpRequestMessage(HttpMethod.Post, EchoApi.SlowPath)
        {
            Content = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "file", "notes.pdf" } },
        };
        upload.Headers.Add("X-CSRF", "1");

        // Act
        var responses = await Task.WhenAll(browser.SendAsync(json), browser.SendAsync(upload));

        // Assert
        responses[0].StatusCode.ShouldBe(HttpStatusCode.GatewayTimeout);
        responses[1].StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task a_post_that_fails_at_the_server_is_not_sent_again(bool bodyWithExpectContinue)
    {
        // Arrange
        await using var app = BffApp.StartAnotherInstance();
        using var browser = app.CreateBrowser();
        // A pooled connection to the server first, so that the POST goes on a reused connection, the case in which
        // an HTTP client can send a request again after the server closed the connection
        (await browser.GetApiAsync("/api/v1/items")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var id = Guid.NewGuid().ToString("N");
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/test/drop/{id}");
        request.Headers.Add("X-CSRF", "1");
        if (bodyWithExpectContinue)
        {
            request.Content = JsonContent.Create(new { name = "a" });
            request.Headers.ExpectContinue = true;
        }

        // Act
        var response = await browser.SendAsync(request);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        app.Api.DropCount(id).ShouldBe(1);
    }

    [Test]
    public async Task a_body_over_the_limit_of_kestrel_gives_413_with_a_problem_detail()
    {
        // Arrange
        await using var app = BffApp.StartAnotherInstance(services: services =>
            services.AddSingleton<IStartupFilter>(new BodyLimitStartupFilter(limit: 1_000)));
        using var browser = app.CreateBrowser();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/items") { Content = new ByteArrayContent(new byte[5_000]) };
        request.Headers.Add("X-CSRF", "1");

        // Act
        var response = await browser.SendAsync(request);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        (await response.ReadJsonAsync()).GetProperty("detail").GetString().ShouldBe(RequestTooLargeProblem.Detail);
    }

    [Test]
    public async Task a_413_of_the_api_keeps_its_own_body()
    {
        // Arrange
        using var browser = BffApp.Instance.CreateBrowser();

        // Act
        var response = await browser.SendApiAsync(HttpMethod.Post, "/api/test/too-large");

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        (await response.Content.ReadAsStringAsync()).ShouldBe(EchoApi.TooLargeText);
    }

    /// <summary>
    /// TestServer has no request body limit, so this filter makes the body of each request throw as Kestrel does
    /// when a body is larger than <c>MaxRequestBodySize</c>.
    /// </summary>
    private sealed class BodyLimitStartupFilter(long limit) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Request.Body = new LimitedBody(context.Request.Body, limit);
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private sealed class LimitedBody(Stream inner, long limit) : Stream
    {
        private long _read;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = await inner.ReadAsync(buffer, cancellationToken);
            _read += count;
            return _read > limit
                ? throw new BadHttpRequestException($"Request body too large. The max request body size is {limit} bytes.", StatusCodes.Status413PayloadTooLarge)
                : count;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
