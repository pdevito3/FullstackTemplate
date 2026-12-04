namespace FullstackTemplate.UnitTests.Databases;

using System.Reflection;
using FullstackTemplate.Server.Databases;
using Microsoft.EntityFrameworkCore;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Shouldly;

/// <summary>
/// Each entity has one place for its EF configuration: a sealed <c>IEntityTypeConfiguration&lt;T&gt;</c> in
/// <c>Databases/EntityConfigurations</c>, which <c>ApplyConfigurationsFromAssembly</c> finds. A configuration in
/// <c>OnModelCreating</c> is a second place, and the next change to the entity misses it. See
/// <c>docs/backend/entity-configurations.md</c>.
/// </summary>
public class EntityConfigurationShapeTests
{
    private static readonly Assembly Server = typeof(AppDbContext).Assembly;

    [Test]
    public void entity_configurations_are_sealed()
    {
        // Act
        var broken = Server.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false, IsSealed: false }
                && type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEntityTypeConfiguration<>)))
            .Select(type => type.FullName!)
            .ToList();

        // Assert
        broken.ShouldBeEmpty("Make the entity configuration a sealed class.");
    }

    [Test]
    public void on_model_creating_configures_no_entity()
    {
        // Act
        var calls = EntityCallsOfOnModelCreating(typeof(AppDbContext));

        // Assert
        calls.ShouldBeEmpty(
            "Move the configuration of the entity to its IEntityTypeConfiguration<T> in Databases/EntityConfigurations. " +
            "OnModelCreating only applies the configurations of the assembly.");
    }

    private static string[] EntityCallsOfOnModelCreating(Type context)
    {
        var module = ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(context.Assembly.Location)));
        var onModelCreating = module.GetType(context.FullName).Methods.Single(m => m.Name == "OnModelCreating");
        return onModelCreating.Body.Instructions
            .Where(i => i is { OpCode.Code: Code.Call or Code.Callvirt, Operand: MethodReference { Name: "Entity" or "Owned" or "ComplexType" } method }
                && method.DeclaringType.FullName == typeof(ModelBuilder).FullName)
            .Select(i => ((MethodReference)i.Operand).FullName)
            .ToArray();
    }
}
