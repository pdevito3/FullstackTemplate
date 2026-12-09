namespace FullstackTemplate.UnitTests.Architecture;

using System.CodeDom.Compiler;
using System.Reflection;
using FullstackTemplate.Server.Resources;
using Shouldly;

/// <summary>
/// Mapperly writes each map at build time, and its RMG020 warning fails the build on a source member that the map
/// neither maps nor ignores. So each mapper is a Mapperly mapper, and each list projection has the
/// name that the list handlers and the docs use. See <c>docs/backend/dtos-and-mappings.md</c>, section "Mapper".
/// </summary>
public class MapperShapeTests
{
    private static readonly Assembly Server = typeof(PagedList).Assembly;

    [Test]
    public void each_mapper_is_a_static_mapperly_mapper()
    {
        // Act
        var broken = Mappers()
            .Where(type => !(type is { IsAbstract: true, IsSealed: true } && IsMapperly(type)))
            .Select(type => type.FullName!)
            .ToList();

        // Assert
        broken.ShouldBeEmpty(
            "Make the mapper a public static partial class with [Mapper], and let Mapperly write each map. Do not map " +
            "by hand or with reflection. A map that needs I/O, such as a signed URL, calls a private generated map " +
            "and sets the rest with a with expression, as AttachmentMapper does.");
    }

    [Test]
    public void each_dto_projection_has_the_name_of_its_dto()
    {
        // Act
        var broken = Mappers()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(method => method.ReturnType.IsGenericType
                && method.ReturnType.GetGenericTypeDefinition() == typeof(IQueryable<>)
                && method.ReturnType.GetGenericArguments()[0].Name.EndsWith("Dto", StringComparison.Ordinal))
            .Where(method =>
            {
                var dto = method.ReturnType.GetGenericArguments()[0].Name;
                return method.Name != $"To{dto}Queryable" && method.Name != $"To{dto}WithoutActionsQueryable";
            })
            .Select(method => $"{method.DeclaringType!.FullName}.{method.Name}")
            .ToList();

        // Assert
        broken.ShouldBeEmpty(
            "Name the projection To[Entity]DtoQueryable, or To[Entity]DtoWithoutActionsQueryable when the list handler " +
            "adds the allowed actions after the query.");
    }

    [Test]
    public void the_scan_finds_the_mappers()
    {
        // Act & Assert
        Mappers().Select(t => t.Name).ShouldContain("TenantMapper");
    }

    // [Mapper] does not stay in the assembly, but Mapperly marks each method that it writes with [GeneratedCode]
    private static bool IsMapperly(Type type)
        => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Any(method => method.GetCustomAttribute<GeneratedCodeAttribute>()?.Tool == "Riok.Mapperly");

    private static IEnumerable<Type> Mappers()
        => Server.GetTypes().Where(type => !type.IsNested
            && type.Namespace?.EndsWith(".Mappings", StringComparison.Ordinal) == true
            && !type.Name.StartsWith('<'));
}
