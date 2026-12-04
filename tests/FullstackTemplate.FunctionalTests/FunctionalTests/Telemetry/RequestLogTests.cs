namespace FullstackTemplate.FunctionalTests.FunctionalTests.Telemetry;

using Serilog.Events;
using Shouldly;
using TestUtilities;

public class RequestLogTests : TestBase
{
    [Test]
    public async Task request_log_has_no_property_that_the_resource_attributes_give()
    {
        // Arrange
        var userAgent = $"probe-{Guid.NewGuid():N}";
        using var request = new HttpRequestMessage(HttpMethod.Get, ApiRoutes.Alive);
        request.Headers.UserAgent.ParseAdd(userAgent);

        // Act
        await FactoryClient.SendAsync(request);

        // Assert
        var log = await RequestLogAsync(TestingWebApplicationFactory.Instance.CapturedLogs, userAgent);
        log.Properties.Keys.Where(key => key is "ThreadId" or "MachineName" or "Application" or "Environment").ShouldBeEmpty();
    }

    // The request log is the last log of a request, and it is written after the response
    private static async Task<LogEvent> RequestLogAsync(CapturedLogs logs, string userAgent)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var log = logs.WithUserAgent(userAgent).FirstOrDefault(e => e.Properties.ContainsKey("StatusCode"));
            if (log is not null)
                return log;
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"No request log for {userAgent}.");
            await Task.Delay(20);
        }
    }
}
