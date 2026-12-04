namespace FullstackTemplate.Bff.Tests.Integration;

using Serilog.Events;
using Shouldly;

public class RequestLogTests
{
    [Test]
    public async Task a_request_log_has_no_property_that_the_resource_attributes_give()
    {
        // Arrange
        var path = $"/api/v1/probe-{Guid.NewGuid():N}";
        using var browser = BffApp.Instance.CreateBrowser();

        // Act
        await browser.GetApiAsync(path);

        // Assert
        var log = await RequestLogAsync(path);
        log.Properties.Keys.Where(key => key is "ThreadId" or "MachineName" or "Application" or "Environment").ShouldBeEmpty();
    }

    // The request log is the last log of a request, and it is written after the response
    private static async Task<LogEvent> RequestLogAsync(string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var log = BffApp.Logs.WithPropertyContaining(path).FirstOrDefault(e => e.Properties.ContainsKey("RequestPath"));
            if (log is not null)
                return log;
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"No request log for {path}.");
            await Task.Delay(20);
        }
    }
}
