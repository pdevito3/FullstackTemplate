namespace FullstackTemplate.UnitTests.Architecture;

using System.Reflection;
using BackWave.Jobs;
using FullstackTemplate.ArchitectureFixtures;
using FullstackTemplate.Server.Domain.Attachments;
using FullstackTemplate.Server.Resources;
using FullstackTemplate.Server.Resources.Email;
using FullstackTemplate.Server.Resources.Jobs;
using Shouldly;

/// <summary>
/// BackWave stores the payload of a job as text, and an operator can read it in the dashboard, so a payload holds IDs
/// and small values, not personal data. A job runs as one tenant or as the system, never both. A handler derives from
/// <see cref="JobHandler{TJob}"/> or <see cref="SystemJobHandler{TJob}"/>. An email goes out only from a job, so a
/// failed save sends no email. See <c>docs/backend/background-jobs.md</c>.
/// </summary>
public class JobShapeTests
{
    private static readonly Assembly Server = typeof(PagedList).Assembly;
    private static readonly Assembly Fixtures = typeof(FixtureMarker).Assembly;

    [Test]
    public void each_job_payload_holds_only_ids()
    {
        // Act & Assert
        PayloadValuesThatAreNotIds(Server).ShouldBeEmpty(
            "Put the ID of the row in the job, and load the value in the handler. A payload holds IDs, an ObjectKey, " +
            "numbers, flags, and enums, never personal data.");
    }

    [Test]
    public void each_job_is_a_sealed_record_of_one_kind()
    {
        // Act & Assert
        JobFaults(Server).ShouldBeEmpty(
            "Make the job a sealed record with [Job] that implements ITenantJob, or ISystemJob for work that must see " +
            "all tenants.");
    }

    [Test]
    public void each_job_handler_is_sealed()
    {
        // Act & Assert
        UnsealedHandlers(Server).ShouldBeEmpty("Make the job handler a sealed class.");
    }

    [Test]
    public void only_a_job_handler_takes_the_email_sender()
    {
        // Act & Assert
        EmailSendersOutsideAJob(Server).ShouldBeEmpty(
            "Send an email only from a job, so that a failed save sends no email. Queue a job with dbContext.QueueJob, " +
            "and take IEmailSender in its handler.");
    }

    [Test]
    public void the_rules_find_each_kind_of_problem()
    {
        // Act & Assert
        PayloadValuesThatAreNotIds(Fixtures).ShouldBe(["JobWithEmail.Email", "JobWithEmailKey.CustomerEmailKey"]);
        JobFaults(Fixtures).ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Core.Jobs.JobOfBothKinds",
            "FullstackTemplate.ArchitectureFixtures.Core.Jobs.JobWithNoKind",
            "FullstackTemplate.ArchitectureFixtures.Core.Jobs.UnsealedJob",
        ]);
        UnsealedHandlers(Fixtures).ShouldBe(["FullstackTemplate.ArchitectureFixtures.Core.Jobs.UnsealedJobHandler"]);
        EmailSendersOutsideAJob(Fixtures).ShouldBe(["FullstackTemplate.ArchitectureFixtures.Core.Jobs.ServiceWithEmailSender"]);
    }

    private static IEnumerable<Type> Jobs(Assembly assembly)
        => assembly.GetTypes().Where(type => type.IsDefined(typeof(JobAttribute)));

    private static string[] PayloadValuesThatAreNotIds(Assembly assembly)
        => Jobs(assembly)
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.Name != "EqualityContract" && !IsIdOrSmallValue(property.PropertyType, property.Name))
                .Select(property => $"{type.Name}.{property.Name}"))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static string[] JobFaults(Assembly assembly)
        => Names(Jobs(assembly).Where(type => !type.IsSealed
            || type.GetMethod("<Clone>$") is null
            || typeof(ITenantJob).IsAssignableFrom(type) == typeof(ISystemJob).IsAssignableFrom(type)));

    private static string[] UnsealedHandlers(Assembly assembly)
        => Names(assembly.GetTypes().Where(type => type is { IsClass: true, IsAbstract: false, IsSealed: false } && IsJobHandler(type)));

    private static string[] EmailSendersOutsideAJob(Assembly assembly)
        => Names(assembly.GetTypes().Where(type => !IsJobHandler(type)
            && type != typeof(LogEmailSender)
            && type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .SelectMany(constructor => constructor.GetParameters())
                .Any(parameter => parameter.ParameterType == typeof(IEmailSender))));

    private static bool IsJobHandler(Type type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
            if (current.IsGenericType && current.GetGenericTypeDefinition() is var open
                && (open == typeof(JobHandler<>) || open == typeof(SystemJobHandler<>)))
                return true;
        return false;
    }

    // An ObjectKey holds only the tenant, IDs, and fixed words, so its type proves what a string named Key cannot
    private static bool IsIdOrSmallValue(Type type, string name)
    {
        if (type == typeof(Guid) || type == typeof(int) || type == typeof(long) || type == typeof(bool) || type.IsEnum
            || type == typeof(ObjectKey))
            return true;
        return type == typeof(string) && name.EndsWith("Id", StringComparison.Ordinal);
    }

    private static string[] Names(IEnumerable<Type> types)
        => types.Select(type => type.FullName!).Order(StringComparer.Ordinal).ToArray();
}
