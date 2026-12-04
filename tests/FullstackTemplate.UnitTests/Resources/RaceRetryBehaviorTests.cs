namespace FullstackTemplate.UnitTests.Resources;

using System.Diagnostics;
using System.Runtime.ExceptionServices;
using FullstackTemplate.Server.Databases;
using FullstackTemplate.Server.Domain.Tenants;
using FullstackTemplate.Server.Domain.Users;
using FullstackTemplate.Server.Exceptions;
using FullstackTemplate.Server.Resources;
using FullstackTemplate.Server.Resources.Jobs;
using FullstackTemplate.SharedTestHelpers.Fakes.Tenant;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Shouldly;

public sealed class RaceRetryBehaviorTests : IDisposable
{
    private readonly ActivitySource _testSource = new("FullstackTemplate.UnitTests.RaceRetry");
    private readonly ActivityListener _listener;

    public RaceRetryBehaviorTests()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "FullstackTemplate.UnitTests.RaceRetry",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public void Dispose()
    {
        _listener.Dispose();
        _testSource.Dispose();
        GC.SuppressFinalize(this);
    }

    [Test]
    public async Task command_that_loses_one_time_runs_again_on_an_empty_tracker_and_succeeds()
    {
        // Arrange
        using var span = _testSource.StartActivity("request").ShouldNotBeNull();
        using var dbContext = CreateContext();
        var trackedAtEachRun = new List<int>();
        RequestHandlerDelegate<string> handler = _ =>
        {
            trackedAtEachRun.Add(dbContext.ChangeTracker.Entries().Count());
            if (trackedAtEachRun.Count == 1)
            {
                dbContext.Add(Tenant.Create(new FakeTenantForCreation().Generate()));
                throw new StaleVersionException();
            }
            return Task.FromResult("saved");
        };

        // Act
        var result = await new RaceRetryBehavior<RacedCommand, string>(dbContext, TimeProvider.System)
            .Handle(new RacedCommand(), handler, CancellationToken.None);

        // Assert
        result.ShouldBe("saved");
        trackedAtEachRun.ShouldBe([0, 0]);
        var lost = span.Events.ShouldHaveSingleItem();
        lost.Name.ShouldBe("race.lost");
        lost.Tags.ShouldContain(new KeyValuePair<string, object?>("app.race.run", 1));
    }

    [Test]
    public async Task command_that_loses_each_run_is_a_concurrent_change_after_the_last_run()
    {
        // Arrange
        using var span = _testSource.StartActivity("request").ShouldNotBeNull();
        using var dbContext = CreateContext();
        var clock = new FakeTimeProvider();
        var runs = 0;
        RequestHandlerDelegate<string> handler = _ =>
        {
            runs++;
            throw new StaleVersionException();
        };

        // Act
        var handle = new RaceRetryBehavior<RacedCommand, string>(dbContext, clock)
            .Handle(new RacedCommand(), handler, CancellationToken.None);
        while (!handle.IsCompleted)
        {
            clock.Advance(TimeSpan.FromMilliseconds(RaceRetryBehavior<RacedCommand, string>.MaxWaitMs));
            await Task.Yield();
        }

        // Assert
        const int maxRuns = RaceRetryBehavior<RacedCommand, string>.MaxRuns;
        var exception = await Should.ThrowAsync<ConcurrentChangeException>(handle);
        exception.InnerException.ShouldBeOfType<StaleVersionException>();
        runs.ShouldBe(maxRuns);
        span.Events.Select(e => e.Name).ShouldBe([.. Enumerable.Repeat("race.lost", maxRuns - 1), "race.exhausted"]);
        span.Events.Last().Tags.ShouldContain(new KeyValuePair<string, object?>("app.race.run", maxRuns));
    }

    [Test]
    public async Task other_failure_is_not_run_again()
    {
        // Arrange
        using var dbContext = CreateContext();
        var runs = 0;
        RequestHandlerDelegate<string> handler = _ =>
        {
            runs++;
            throw new ConflictException("name", "A tenant with this name already exists.");
        };

        // Act
        var act = () => new RaceRetryBehavior<RacedCommand, string>(dbContext, TimeProvider.System)
            .Handle(new RacedCommand(), handler, CancellationToken.None);

        // Assert
        await act.ShouldThrowAsync<ConflictException>();
        runs.ShouldBe(1);
    }

    [Test]
    public async Task command_that_is_not_marked_is_not_run_again_after_a_lost_race()
    {
        // Arrange
        using var dbContext = CreateContext();
        var runs = 0;
        RequestHandlerDelegate<string> handler = _ =>
        {
            runs++;
            throw new StaleVersionException();
        };

        // Act
        var act = () => new RaceRetryBehavior<PlainCommand, string>(dbContext, TimeProvider.System)
            .Handle(new PlainCommand(), handler, CancellationToken.None);

        // Assert
        await act.ShouldThrowAsync<StaleVersionException>();
        runs.ShouldBe(1);
    }

    [Test]
    public void pipeline_of_a_command_that_is_not_marked_resolves_with_no_exception()
    {
        // Arrange
        var services = new ServiceCollection()
            .AddSingleton(TimeProvider.System)
            .AddScoped(_ => CreateContext())
            .AddTransient(typeof(IPipelineBehavior<,>), typeof(RaceRetryBehavior<,>));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var thread = Environment.CurrentManagedThreadId;
        var thrown = new List<string>();
        void Note(object? sender, FirstChanceExceptionEventArgs args)
        {
            if (Environment.CurrentManagedThreadId == thread)
                thrown.Add(args.Exception.GetType().Name);
        }

        // Act
        List<IPipelineBehavior<PlainCommand, string>> behaviors;
        AppDomain.CurrentDomain.FirstChanceException += Note;
        try
        {
            behaviors = scope.ServiceProvider.GetServices<IPipelineBehavior<PlainCommand, string>>().ToList();
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Note;
        }

        // Assert
        thrown.ShouldBeEmpty("dotnet.exceptions counts each of these");
        behaviors.ShouldHaveSingleItem();
    }

    private sealed record RacedCommand : IRequest<string>, IRunsAgainWhenRaced;

    private sealed record PlainCommand : IRequest<string>;

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=unused")
            .UseSnakeCaseNamingConvention()
            .Options;
        return new AppDbContext(options, TimeProvider.System, Substitute.For<ICurrentUserService>(),
            Substitute.For<ICallerIdentityResolver>(), Substitute.For<ITenantScopeProvider>(),
            new DomainEventDispatcher(new ServiceCollection().BuildServiceProvider()), Substitute.For<IJobWriter>());
    }
}
