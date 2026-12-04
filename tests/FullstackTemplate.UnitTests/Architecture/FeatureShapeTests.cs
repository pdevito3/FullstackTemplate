namespace FullstackTemplate.UnitTests.Architecture;

using System.Reflection;
using FluentValidation;
using FullstackTemplate.ArchitectureFixtures;
using FullstackTemplate.Server.Domain;
using FullstackTemplate.Server.Resources;
using MediatR;
using Shouldly;

/// <summary>
/// Each feature has one shape, so a new feature copies the right one: a static class <c>[Feature]</c> in
/// <c>Features/[Feature]/[Feature].cs</c>, in a namespace that ends in <c>.Features</c>, with a sealed record
/// <c>Command</c> or <c>Query</c> and a sealed class <c>Handler</c>. A request returns DTOs, not entities. A value object
/// checks itself, so a validator is a private nested class of the value object, and a rule is a method of the entity,
/// not a rule object. See <c>docs/backend/features-and-cqrs.md</c>.
/// </summary>
public class FeatureShapeTests
{
    private static readonly Assembly Server = typeof(PagedList).Assembly;
    private static readonly Assembly Fixtures = typeof(FixtureMarker).Assembly;

    private static readonly Lazy<BoundaryScanner> ServerFiles = new(() => new BoundaryScanner(Server, "FullstackTemplate.Server"));
    private static readonly Lazy<BoundaryScanner> FixtureFiles = new(() => new BoundaryScanner(Fixtures, FixtureMarker.RootNamespace));

    [Test]
    public void features_requests_and_handlers_have_the_feature_shape()
    {
        // Act & Assert
        FeatureShapeProblems(Server, ServerFiles.Value).ShouldBeEmpty(
            "Each line names the fix. Copy the shape of Domain/Tenants/Features/GetTenant/GetTenant.cs.");
    }

    [Test]
    public void the_feature_shape_rule_finds_each_kind_of_problem()
    {
        // Act
        var problems = FeatureShapeProblems(Fixtures, FixtureFiles.Value)
            .Where(p => p.StartsWith("FullstackTemplate.ArchitectureFixtures.Domain.Things.", StringComparison.Ordinal));

        // Assert
        problems.ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ListThings+Handler: make the handler a sealed class",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ListThings+Request: name the request Command or Query",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.ListThings: move the feature to Features/ListThings/ListThings.cs",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.LoadThing+LoadThingHandler: name the handler Handler",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.LoadThing+Query: return a DTO, not the entity User",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.Features.LoadThing: move the feature to Features/LoadThing/LoadThing.cs",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.HandlerOutsideAFeature: nest the handler in a static feature class",
        ]);
    }

    [Test]
    public void no_validator_outside_a_value_object()
    {
        // Act & Assert
        ValidatorsOutsideAValueObject(Server).ShouldBeEmpty(
            "Check the value in the value object: a private nested validator class of the value object, as EmailAddress " +
            "does. A request DTO uses the attributes of the entity, and the entity method checks its own rules.");
    }

    [Test]
    public void no_rule_objects()
    {
        // Act & Assert
        RuleObjects(Server).ShouldBeEmpty(
            "Write the rule as a method of the entity or of the value object that owns the state. Do not add a rule " +
            "interface or a rule registry.");
    }

    [Test]
    public void the_validator_and_rule_object_rules_find_each_kind()
    {
        // Act & Assert
        ValidatorsOutsideAValueObject(Fixtures).ShouldBe(["FullstackTemplate.ArchitectureFixtures.Domain.Things.ThingValidator"]);
        RuleObjects(Fixtures).ShouldBe(
        [
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.IRule",
            "FullstackTemplate.ArchitectureFixtures.Domain.Things.ThingRuleRegistry",
        ]);
    }

    private static string[] FeatureShapeProblems(Assembly assembly, BoundaryScanner files)
    {
        var problems = new List<string>();
        var handlers = assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && Implements(t, typeof(IRequestHandler<,>), typeof(IRequestHandler<>)));
        var features = new HashSet<Type>();
        foreach (var handler in handlers)
        {
            if (handler.DeclaringType is not { IsAbstract: true, IsSealed: true } feature)
            {
                problems.Add($"{handler.FullName}: nest the handler in a static feature class");
                continue;
            }
            features.Add(feature);
            if (!handler.IsSealed)
                problems.Add($"{handler.FullName}: make the handler a sealed class");
            if (handler.Name != "Handler")
                problems.Add($"{handler.FullName}: name the handler Handler");
        }

        foreach (var feature in features)
        {
            if (feature.Namespace?.EndsWith(".Features", StringComparison.Ordinal) != true)
                problems.Add($"{feature.FullName}: put the feature in a namespace that ends in .Features");
            var file = files.SourceFileOf(feature.FullName!);
            if (file is null || !file.EndsWith($"/Features/{feature.Name}/{feature.Name}.cs", StringComparison.Ordinal))
                problems.Add($"{feature.FullName}: move the feature to Features/{feature.Name}/{feature.Name}.cs");

            foreach (var request in feature.GetNestedTypes().Where(t => typeof(IBaseRequest).IsAssignableFrom(t)))
            {
                if (request.Name is not ("Command" or "Query"))
                    problems.Add($"{request.FullName}: name the request Command or Query");
                if (!request.IsSealed || request.GetMethod("<Clone>$") is null)
                    problems.Add($"{request.FullName}: make the request a sealed record");
                foreach (var entity in EntitiesIn(request))
                    problems.Add($"{request.FullName}: return a DTO, not the entity {entity.Name}");
            }
        }
        return problems.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    private static IEnumerable<Type> EntitiesIn(Type request)
    {
        var response = request.GetInterfaces()
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>))
            .Select(i => i.GetGenericArguments()[0]);
        return response
            .Concat(request.GetProperties().Select(p => p.PropertyType))
            .SelectMany(Flatten)
            .Where(t => t.IsAssignableTo(typeof(BaseEntity)))
            .Distinct();
    }

    private static IEnumerable<Type> Flatten(Type type)
    {
        yield return type;
        var parts = type.HasElementType ? [type.GetElementType()!] : type.GetGenericArguments();
        foreach (var part in parts.SelectMany(Flatten))
            yield return part;
    }

    private static string[] ValidatorsOutsideAValueObject(Assembly assembly)
        => Names(assembly.GetTypes().Where(type => IsValidator(type)
            && !(type.IsNestedPrivate && type.DeclaringType!.IsAssignableTo(typeof(ValueObject)))));

    private static string[] RuleObjects(Assembly assembly)
        => Names(assembly.GetTypes().Where(type => type.Name == "IRule" || type.Name.EndsWith("RuleRegistry", StringComparison.Ordinal)));

    private static bool IsValidator(Type type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(AbstractValidator<>))
                return true;
        return false;
    }

    private static bool Implements(Type type, params Type[] openInterfaces)
        => type.GetInterfaces().Any(i => i.IsGenericType && openInterfaces.Contains(i.GetGenericTypeDefinition()));

    private static string[] Names(IEnumerable<Type> types)
        => types.Select(type => type.FullName!).Order(StringComparer.Ordinal).ToArray();
}
