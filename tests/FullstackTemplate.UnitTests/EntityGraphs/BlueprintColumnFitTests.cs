namespace FullstackTemplate.UnitTests.EntityGraphs;

using FullstackTemplate.Server.Databases;
using FullstackTemplate.Server.Domain;
using FullstackTemplate.Server.Exceptions;
using FullstackTemplate.SharedTestHelpers.EntityGraphs;
// example:start
using FullstackTemplate.SharedTestHelpers.Examples.EntityGraphs;
// example:end
using Microsoft.EntityFrameworkCore;
using Shouldly;

/// <summary>
/// A fake text that is too long for its column fails only when LeanFake picks a long value, so a test fails at random. The
/// rule builds each blueprint many times and checks each text that a write sends against the length of its column in
/// the EF model. Postgres counts characters, so the rule counts runes, not UTF-16 units.
/// </summary>
public class BlueprintColumnFitTests
{
    private const int Builds = 200;

    [Test]
    public void each_fake_text_fits_its_column()
    {
        // Arrange
        using var context = new AppDbContextFactory().CreateDbContext([]);
        var tooLong = new SortedSet<string>(StringComparer.Ordinal);

        // Act
        for (var build = 0; build < Builds; build++)
        {
            foreach (var (blueprint, buildIt) in Blueprints())
            {
                BaseEntity[] entities;
                try
                {
                    entities = buildIt();
                }
                catch (ValidationException exception)
                {
                    tooLong.Add($"{blueprint}: {exception.Message}");
                    continue;
                }

                foreach (var entity in entities)
                {
                    var entityType = context.Model.FindEntityType(entity.GetType())!;
                    var entry = context.Entry(entity);
                    foreach (var column in EntityColumn.Of(entityType))
                    {
                        if (column.Property.GetMaxLength() is not { } maxLength
                            || column.ProviderValueOf(entry, original: false) is not string value)
                            continue;
                        var length = value.EnumerateRunes().Count();
                        if (length > maxLength)
                            tooLong.Add($"{entityType.GetTableName()}.{column.Property.GetColumnName()}: max {maxLength}, a fake of {length}");
                    }
                }
            }
        }

        // Assert
        tooLong.ShouldBeEmpty(
            "Make the rule in SharedTestHelpers/Fakes/*Rules.cs give a value that fits the column, for example " +
            "g.Lorem.Letter(n) or a cut with [..Math.Min(text.Length, Entity.NameMaxLength)].");
    }

    private static IEnumerable<(string Blueprint, Func<BaseEntity[]> Build)> Blueprints()
    {
        yield return ("Tenant", () => { TestGraph.Start(out _).AddTenant(out var tenant); return [tenant]; });
        yield return ("User", () => { TestGraph.Start(out _).AddUser(out var user); return [user]; });
        yield return ("Agent", () => { TestGraph.Start(out _).AddAgent(out var agent); return [agent]; });
        yield return ("Invite", () => { TestGraph.Start(out _).AddInvite(out var invite); return [invite]; });
        // example:start
        yield return ("Venue, Workshop, and WorkshopAttachment", () =>
        {
            TestGraph.Start(out _)
                .AddVenue(out var venue)
                .AddWorkshop(out var workshop)
                .AddWorkshopAttachment(out var attachment);
            return [venue, workshop, attachment];
        });
        // example:end
    }
}
