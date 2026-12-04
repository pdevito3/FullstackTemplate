namespace FullstackTemplate.UnitTests.Resources;

using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Runtime.CompilerServices;
using FullstackTemplate.Server.Resources;
using MediatR;
using Shouldly;

/// <summary>
/// A DTO and a model are values: a sealed record whose properties are set once, in the initializer. A request DTO
/// takes no ID and no <c>LastModifiedOn</c>, because the route and the database give them. A value type that the
/// caller leaves out binds to its default with no error, so each such property of a request DTO is <c>required</c>.
/// See <c>docs/backend/dtos-and-mappings.md</c>.
/// </summary>
public class DtoShapeTests
{
    private static readonly Assembly Server = typeof(PagedList).Assembly;

    [Test]
    public void dtos_and_models_are_sealed_records_with_no_public_setter()
    {
        // Act
        var broken = DtosAndModels()
            .Where(type => !type.IsSealed || !IsRecord(type) || type.GetProperties().Any(HasPublicSetter))
            .Select(type => type.FullName!)
            .ToList();

        // Assert
        broken.ShouldBeEmpty("Make each DTO and model a sealed record, and give each property { get; init; }.");
    }

    [Test]
    public void dtos_for_creation_and_update_take_no_id_or_last_modified_on()
    {
        // Act
        var broken = DtosAndModels()
            .Where(type => type.Name.EndsWith("ForCreationDto", StringComparison.Ordinal)
                || type.Name.EndsWith("ForUpdateDto", StringComparison.Ordinal))
            .SelectMany(type => type.GetProperties()
                .Where(p => p.Name is "Id" or "LastModifiedOn")
                .Select(p => $"{type.FullName}.{p.Name}"))
            .ToList();

        // Assert
        broken.ShouldBeEmpty(
            "Take the ID from the route, and let the database set LastModifiedOn. Remove the property from the DTO.");
    }

    [Test]
    public void each_value_type_of_a_request_dto_is_required()
    {
        // Act
        var broken = RequestDtos()
            .SelectMany(type => type.GetProperties()
                .Where(p => p.PropertyType.IsValueType && Nullable.GetUnderlyingType(p.PropertyType) is null)
                .Where(p => !p.IsDefined(typeof(RequiredMemberAttribute)))
                .Select(p => $"{type.FullName}.{p.Name}"))
            .ToList();

        // Assert
        broken.ShouldBeEmpty(
            "A value type that the caller leaves out binds to its default with no error. Mark the property required, " +
            "or make its type nullable and handle null.");
    }

    [Test]
    public void request_dtos_use_the_schema_attributes_of_the_entity()
    {
        // Act
        var broken = RequestDtos()
            .SelectMany(type => type.GetProperties()
                .Where(p => p.IsDefined(typeof(RangeAttribute)) || p.IsDefined(typeof(MaxLengthAttribute)))
                .Select(p => $"{type.FullName}.{p.Name}"))
            .ToList();

        // Assert
        broken.ShouldBeEmpty(
            "Take the limit from the entity, so the OpenAPI document and the domain rule cannot differ: use " +
            "SchemaMaxLength, SchemaMinimum, or SchemaMaximum with the constant of the entity, not Range or MaxLength.");
    }

    [Test]
    public void the_scan_finds_the_request_dtos()
    {
        // Act & Assert
        RequestDtos().Select(t => t.Name).ShouldContain("TenantForCreationDto");
        DtosAndModels().Select(t => t.Name).ShouldContain("TenantForUpdate");
    }

    private static IEnumerable<Type> DtosAndModels()
        => Server.GetTypes().Where(type => type is { IsClass: true, IsNested: false }
            && !type.IsDefined(typeof(CompilerGeneratedAttribute))
            && (type.Name.EndsWith("Dto", StringComparison.Ordinal) && !type.Name.EndsWith("ParametersDto", StringComparison.Ordinal)
                || type.Namespace?.EndsWith(".Models", StringComparison.Ordinal) == true));

    private static IEnumerable<Type> RequestDtos()
        => Server.GetTypes()
            .Where(type => typeof(IBaseRequest).IsAssignableFrom(type))
            .SelectMany(type => type.GetProperties())
            .Select(p => p.PropertyType.IsGenericType ? p.PropertyType.GetGenericArguments()[0] : p.PropertyType)
            .Where(type => type.Assembly == Server && type.Name.EndsWith("Dto", StringComparison.Ordinal)
                && !type.Name.EndsWith("ParametersDto", StringComparison.Ordinal))
            .Distinct();

    private static bool IsRecord(Type type) => type.GetMethod("<Clone>$") is not null;

    private static bool HasPublicSetter(PropertyInfo property)
        => property.SetMethod is { IsPublic: true } setter
           && !setter.ReturnParameter.GetRequiredCustomModifiers().Any(m => m.FullName == "System.Runtime.CompilerServices.IsExternalInit");
}
