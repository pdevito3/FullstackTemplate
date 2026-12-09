// Each type in this file is a fixture for JobShapeTests. A type named "Clean..." breaks no rule. Each other type breaks
// one rule. Do not fix the violations.

namespace FullstackTemplate.ArchitectureFixtures.Core.Jobs;

using BackWave.Jobs;
using FullstackTemplate.Server.Resources.Email;
using FullstackTemplate.Server.Resources.Jobs;

[Job("fixture-clean")]
public sealed record CleanJob(string TenantId, string UserId, int Attempt) : ITenantJob;

public sealed class CleanJobHandler(JobScope scope, IEmailSender email) : JobHandler<CleanJob>(scope)
{
    protected override Task RunAsync(CleanJob job, JobContext context, CancellationToken cancellationToken)
        => email.GetType() is null ? Task.CompletedTask : Task.CompletedTask;
}

// Personal data in the payload
[Job("fixture-email")]
public sealed record JobWithEmail(string TenantId, string Email) : ITenantJob;

// Personal data in a string whose name ends in Key, which only an ObjectKey may hold
[Job("fixture-email-key")]
public sealed record JobWithEmailKey(string TenantId, string CustomerEmailKey) : ITenantJob;

// Not sealed
[Job("fixture-unsealed")]
public record UnsealedJob(string TenantId) : ITenantJob;

// Neither a tenant job nor a system job
[Job("fixture-no-kind")]
public sealed record JobWithNoKind(string UserId);

// Both a tenant job and a system job
[Job("fixture-both-kinds")]
public sealed record JobOfBothKinds(string TenantId) : ITenantJob, ISystemJob;

// A handler that is not sealed
public class UnsealedJobHandler(JobScope scope) : JobHandler<JobOfBothKinds>(scope)
{
    protected override Task RunAsync(JobOfBothKinds job, JobContext context, CancellationToken cancellationToken)
        => Task.CompletedTask;
}

// A service that sends an email outside a job
public sealed class ServiceWithEmailSender(IEmailSender email)
{
    public IEmailSender Email { get; } = email;
}
