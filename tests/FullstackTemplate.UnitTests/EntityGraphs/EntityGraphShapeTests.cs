namespace FullstackTemplate.UnitTests.EntityGraphs;

using System.Reflection;
using FullstackTemplate.Server.Domain;
using FullstackTemplate.SharedTestHelpers.EntityGraphs;
using FullstackTemplate.SharedTestHelpers.EntityGraphs.Core;
using FullstackTemplate.UnitTests.Architecture;
using Shouldly;

public class EntityGraphShapeTests
{
    private static readonly NullabilityInfoContext Nullability = new();

    private static readonly Type[] InputTypes = typeof(TenantInput).Assembly.GetTypes()
        .Where(type => type.Namespace == typeof(TenantInput).Namespace && type.Name.EndsWith("Input", StringComparison.Ordinal))
        .ToArray();

    [Test]
    public void each_input_property_is_settable_and_nullable()
    {
        // Act
        var wrong = InputTypes
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Where(property => property.SetMethod is not { IsPublic: true }
                || Nullability.Create(property).WriteState != NullabilityState.Nullable)
            .Select(property => $"{property.DeclaringType!.Name}.{property.Name}")
            .ToList();

        // Assert
        InputTypes.ShouldContain(typeof(TenantInput));
        wrong.ShouldBeEmpty("Each property of an input in Inputs.cs needs a public setter and a nullable type, "
            + "so that a blueprint derives the value that a test does not set. Write it as 'public T? Name { get; set; }'.");
    }

    [Test]
    public void no_input_holds_a_parent_key()
    {
        // Arrange
        var entityKeys = typeof(BaseEntity).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(BaseEntity)))
            .Select(type => type.Name + "Id")
            .ToHashSet(StringComparer.Ordinal);

        // Act
        var wrong = InputTypes
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Where(property => property.Name.EndsWith("TenantId", StringComparison.Ordinal)
                || entityKeys.Any(key => property.Name.EndsWith(key, StringComparison.Ordinal)))
            .Select(property => $"{property.DeclaringType!.Name}.{property.Name}")
            .ToList();

        // Assert
        wrong.ShouldBeEmpty("An input holds no tenant ID or parent ID. Use Blueprint.ChildFromInput in Blueprints.cs, "
            + "and take the parent key from the parent entity.");
    }

    [Test]
    public void the_engine_does_not_use_the_server()
    {
        // Arrange
        var scanner = new BoundaryScanner(typeof(EntityGraph).Assembly, typeof(EntityGraph).Namespace!);

        // Act
        var wrong = scanner.TypesThatUseAny("FullstackTemplate.Server");

        // Assert
        wrong.ShouldBeEmpty("EntityGraphs.Core is a domain-free engine. Put the domain part in Blueprints.cs, "
            + "Inputs.cs, or TestSeed.cs of FullstackTemplate.SharedTestHelpers.EntityGraphs.");
    }
}
