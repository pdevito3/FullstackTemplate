namespace FullstackTemplate.UnitTests.Databases.Auditing;

using System.Reflection;
using FullstackTemplate.Server.Domain.AuditEntries;
using FullstackTemplate.Server.Resources;
using FullstackTemplate.SharedTestHelpers.Utilities;
using Shouldly;

/// <summary>
/// An audit action is a sealed record in the domain that records it. A stored entry finds its action type by the name
/// in <see cref="AuditActionNameAttribute"/>, so a released name cannot change or go away. The baseline file lists the
/// released names. A removal fails. A new action fails until its name is committed in the file: a local run adds the
/// name to the file, and a CI run prints it. The name test runs only when the contract freeze is on. See
/// <c>docs/backend/audit-log.md</c>.
/// </summary>
public class AuditActionShapeTests
{
    private const string ActionNamesFile = "tests/FullstackTemplate.UnitTests/Databases/Auditing/released-audit-action-names.txt";

    private static readonly string[] Header =
    [
        "The stored name of each released audit action, one on each line. A stored entry finds its action type by this",
        "name, so a released name does not change. See AuditActionShapeTests.",
    ];

    private static readonly Assembly Server = typeof(PagedList).Assembly;

    private static readonly string[] DomainNamespaces = ["FullstackTemplate.Server.Domain.", "FullstackTemplate.Server.Examples."];

    [Test]
    public void audit_actions_are_sealed_records_in_the_domain()
    {
        // Act
        var broken = Actions()
            .Where(type => !type.IsSealed || !DomainNamespaces.Any(ns => type.Namespace?.StartsWith(ns, StringComparison.Ordinal) == true))
            .Select(type => type.FullName!)
            .ToList();

        // Assert
        broken.ShouldBeEmpty(
            "Declare the action as a sealed record in the Domain folder of the aggregate that it records, for example " +
            "Domain/Users/UsersExported.cs.");
    }

    [Test]
    [FrozenContract]
    public void no_released_audit_action_name_goes_away()
    {
        // Arrange
        var current = Actions().Select(AuditAction.NameOf).ToHashSet(StringComparer.Ordinal);
        if (ContractFreeze.WritesBaselines)
            ContractFreeze.WriteBaseline(ActionNamesFile, Header, current.Order(StringComparer.Ordinal));
        var released = ContractFreeze.ReadBaseline(ActionNamesFile, mayBeEmpty: current.Count == 0).ToHashSet(StringComparer.Ordinal);

        // Act
        var gaps = released.Except(current)
            .Order(StringComparer.Ordinal)
            .Select(name => $"{name}: a stored audit entry finds its action by this name. Restore the [AuditActionName] "
                + "value of the action, and keep the action type.")
            .ToList();
        var added = gaps.Count == 0 ? current.Except(released).Order(StringComparer.Ordinal).ToList() : [];
        if (ContractFreeze.WritesAdditions)
            ContractFreeze.AppendToBaseline(ActionNamesFile, added);

        // Assert
        gaps.ShouldBeEmpty();
        added.Select(name => ContractFreeze.AdditionFailure(ActionNamesFile, name, name)).ShouldBeEmpty();
    }

    private static IEnumerable<Type> Actions()
        => Server.GetTypes().Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(AuditAction)));
}
