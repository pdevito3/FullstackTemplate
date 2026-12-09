namespace FullstackTemplate.UnitTests.Databases;

using System.Text.RegularExpressions;
using FullstackTemplate.Server.Domain.Users;
using Shouldly;

/// <summary>
/// The rows of <c>user_permissions</c> decide what a user can do, not the role. A new permission reaches the admins and
/// the tenant managers that exist only through a migration that grants it, so each permission has such a migration.
/// See <c>docs/backend.md</c>, section "Add a permission".
/// </summary>
public partial class PermissionMigrationTests
{
    private const string Migrations = "FullstackTemplate.Server/Databases/Migrations";

    [Test]
    public void each_permission_has_a_migration_that_grants_it()
    {
        // Arrange
        var granted = GrantedPermissions();

        // Act
        var missing = Permission.ListNames().Except(granted).ToList();

        // Assert
        missing.ShouldBeEmpty(
            """
            Add an EF Core migration that calls migrationBuilder.GrantPermissionToManagers("name") in Up and migrationBuilder.DeletePermission("name") in Down, so that the admins and the tenant managers that exist get the new permission.
            """);
    }

    [Test]
    public void the_scan_reads_each_kind_of_grant()
    {
        // Act & Assert
        GrantedPermissions().ShouldContain(Permission.Names.ReadUsers);
        Grants().Matches("""migrationBuilder.GrantPermissionToManagers("manage_orders");""").Single().Groups["name"].Value
            .ShouldBe("manage_orders");
        Grants().Matches("""migrationBuilder.GrantPermissionToRole("Admin", "manage_orders");""").Single().Groups["name"].Value
            .ShouldBe("manage_orders");
    }

    private static HashSet<string> GrantedPermissions()
    {
        var folder = Path.Combine(FindRepositoryRoot(), Migrations);
        return Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.EndsWith(".Designer.cs", StringComparison.Ordinal))
            .SelectMany(file => Grants().Matches(File.ReadAllText(file)))
            .Select(match => match.Groups["name"].Value)
            .ToHashSet(StringComparer.Ordinal);
    }

    [GeneratedRegex("""GrantPermissionTo(?:Managers|HoldersOf)\(\s*"(?<name>[^"]+)"|GrantPermissionToRole\(\s*"[^"]*"\s*,\s*"(?<name>[^"]+)"\)""")]
    private static partial Regex Grants();

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FullstackTemplate.slnx")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Could not find FullstackTemplate.slnx above the test output directory.");
    }
}
