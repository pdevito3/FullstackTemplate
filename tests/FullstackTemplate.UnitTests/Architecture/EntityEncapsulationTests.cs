namespace FullstackTemplate.UnitTests.Architecture;

using System.Reflection;
using FullstackTemplate.Server.Databases;
using FullstackTemplate.Server.Databases.Auditing;
using FullstackTemplate.Server.Domain;
using Microsoft.EntityFrameworkCore;
using Shouldly;

/// <summary>
/// An entity guards its own state: code outside it changes it only through its methods, and makes it only through its
/// static <c>Create</c>. EF reads and writes the backing field of a collection, so the entity hands out a read-only
/// view. See <c>docs/backend/domain-entities.md</c>.
/// </summary>
public class EntityEncapsulationTests
{
    private static readonly Assembly Server = typeof(BaseEntity).Assembly;

    [Test]
    public void entities_have_no_public_or_internal_setter()
    {
        // Act
        var broken = Entities()
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(p => p.SetMethod is { IsPublic: true } or { IsAssembly: true } or { IsFamilyOrAssembly: true })
                .Select(p => $"{type.FullName}.{p.Name}"))
            .ToList();

        // Assert
        broken.ShouldBeEmpty(
            "Make the setter private, and change the value in a method of the entity that checks the rule, such as " +
            "Update or Rename.");
    }

    [Test]
    public void entities_have_no_public_constructor()
    {
        // Act
        var broken = Entities()
            .Where(type => type.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Length > 0)
            .Select(type => type.FullName!)
            .ToList();

        // Assert
        broken.ShouldBeEmpty(
            "Make the constructor private for EF, and make the entity through a static Create method that checks the " +
            "input.");
    }

    [Test]
    public void each_aggregate_root_has_a_static_create()
    {
        // Arrange
        using var context = new AppDbContextFactory().CreateDbContext([]);
        var auditModel = AuditModel.Of(context.Model);

        // Act
        var broken = context.Model.GetEntityTypes()
            .Where(e => !e.ClrType.IsAbstract && e.ClrType.IsAssignableTo(typeof(BaseEntity)))
            .Where(e => auditModel.OwnerKeyOf(e) is not { IsRequired: true })
            .Select(e => e.ClrType)
            .Where(type => type.GetMethod("Create", BindingFlags.Public | BindingFlags.Static) is null)
            .Select(type => type.FullName!)
            .ToList();

        // Assert
        broken.ShouldBeEmpty("Add a public static Create method that checks the input and makes the entity.");
    }

    [Test]
    public void entities_expose_no_mutable_collection()
    {
        // Act
        var broken = Entities()
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(p => IsMutableCollection(p.PropertyType))
                .Select(p => $"{type.FullName}.{p.Name}"))
            .ToList();

        // Assert
        broken.ShouldBeEmpty(
            "Keep the List<T> in a private field, and expose it as IReadOnlyCollection<T>. Add and remove items through " +
            "methods of the entity.");
    }

    [Test]
    public void ef_reads_and_writes_each_collection_through_its_field()
    {
        // Arrange
        using var context = new AppDbContextFactory().CreateDbContext([]);

        // Act
        var broken = context.Model.GetEntityTypes()
            .SelectMany(e => e.GetDeclaredNavigations().Where(n => n.IsCollection)
                .Where(n => n.GetPropertyAccessMode() != PropertyAccessMode.Field)
                .Select(n => $"{e.ClrType.FullName}.{n.Name}"))
            .ToList();

        // Assert
        broken.ShouldBeEmpty(
            "Set UsePropertyAccessMode(PropertyAccessMode.Field) on the navigation in the entity configuration, so that " +
            "EF fills the private list, not the read-only view.");
    }

    [Test]
    public void the_scan_finds_the_entities()
    {
        // Act & Assert
        Entities().Select(t => t.Name).ShouldContain("Tenant");
    }

    private static IEnumerable<Type> Entities()
        => Server.GetTypes().Where(type => type.IsClass && type.IsAssignableTo(typeof(BaseEntity)) && type != typeof(BaseEntity));

    private static bool IsMutableCollection(Type type)
        => type.IsGenericType
           && type.GetGenericTypeDefinition() is var open
           && (open == typeof(List<>) || open == typeof(ICollection<>) || open == typeof(IList<>) || open == typeof(HashSet<>));
}
