namespace FullstackTemplate.Server.Databases.Auditing;

using System.Diagnostics.CodeAnalysis;
using Domain;
using Domain.AuditEntries;
using Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>
/// The tracked entities indexed by type and id, with the ownership rule of <see cref="AuditModel.OwnerKeyOf"/>. The
/// owner touch and the audit capture both read it, so they cannot disagree about what an aggregate is.
/// </summary>
internal sealed class TrackedAggregates
{
    private readonly AuditModel _model;
    private readonly Dictionary<(IEntityType Type, string Id), EntityEntry<BaseEntity>> _entries;
    private readonly Dictionary<BaseEntity, EntityEntry<BaseEntity>?> _owners = [with(ReferenceEqualityComparer.Instance)];
    private readonly Dictionary<BaseEntity, AuditSubject> _subjects = [with(ReferenceEqualityComparer.Instance)];

    private TrackedAggregates(AuditModel model, List<EntityEntry<BaseEntity>> entries)
    {
        _model = model;
        _entries = entries.ToDictionary(e => (e.Metadata.GetRootType(), e.Entity.Id));
        Changed = entries.Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList();
    }

    /// <summary>The entries that were Added, Modified, or Deleted when the index was made.</summary>
    public IReadOnlyList<EntityEntry<BaseEntity>> Changed { get; }

    /// <summary>
    /// Indexes the tracker and finds the subject of each changed entry now, while a deleted entry still shows the
    /// Deleted state.
    /// </summary>
    public static TrackedAggregates Index(ChangeTracker tracker, AuditModel model)
    {
        var aggregates = new TrackedAggregates(model, tracker.Entries<BaseEntity>().ToList());
        foreach (var entry in aggregates.Changed)
            aggregates._subjects[entry.Entity] = aggregates.SubjectOfEntry(entry);
        return aggregates;
    }

    public AuditSubject SubjectOf(EntityEntry<BaseEntity> changed) => _subjects[changed.Entity];

    /// <summary>
    /// Null for an aggregate root. An entity whose optional owner key is null is a root.
    /// </summary>
    /// <exception cref="InvalidOperationException">The owner is not tracked.</exception>
    public EntityEntry<BaseEntity>? OwnerOf(EntityEntry<BaseEntity> child)
    {
        if (_owners.TryGetValue(child.Entity, out var known))
            return known;

        EntityEntry<BaseEntity>? owner = null;
        if (_model.OwnerKeyOf(child.Metadata) is { } ownerKey)
        {
            var ownerIdProperty = child.Property(ownerKey.Properties.Single().Name);
            var ownerId = child.State == EntityState.Deleted ? ownerIdProperty.OriginalValue : ownerIdProperty.CurrentValue;
            owner = ownerId is null && !ownerKey.IsRequired ? null : TrackedOwner(child, ownerKey, ownerId);
        }

        _owners[child.Entity] = owner;
        return owner;
    }

    /// <summary>The owner that a child leaves in this save, or null when the owner key of the child did not change.</summary>
    /// <exception cref="InvalidOperationException">The former owner is not tracked.</exception>
    public EntityEntry<BaseEntity>? FormerOwnerOf(EntityEntry<BaseEntity> child)
    {
        if (child.State != EntityState.Modified || _model.OwnerKeyOf(child.Metadata) is not { } ownerKey)
            return null;

        var ownerIdProperty = child.Property(ownerKey.Properties.Single().Name);
        return ownerIdProperty is { IsModified: true, OriginalValue: { } formerId }
            ? TrackedOwner(child, ownerKey, formerId)
            : null;
    }

    /// <summary>
    /// <see cref="AuditSubject.Of{TEntity}"/> names the entity as the root. A tree node has a tenant and can have an
    /// owner, so this checks each tracked root of an action.
    /// </summary>
    /// <exception cref="InvalidOperationException">An action names a tracked entity that has an owner as its root.</exception>
    public void GuardRootsOf(IEnumerable<AuditAction> actions)
    {
        foreach (var action in actions)
        {
            var subject = action.Subject;
            var root = _entries.Values.FirstOrDefault(e =>
                e.Entity.Id == subject.RootId && e.Metadata.ClrType.Name == subject.RootType);
            if (root is null || _model.OwnerKeyOf(root.Metadata) is not { } ownerKey
                             || root.Property(ownerKey.Properties.Single().Name).CurrentValue is null)
                continue;

            throw new InvalidOperationException(
                $"The action {action.GetType().Name} names {subject.RootType} '{subject.RootId}' as its aggregate root, but the {subject.RootType} has an owner. Make the subject from the root at the end of its owners, such as the top node of a tree.");
        }
    }

    [SuppressMessage("Types", "FSTTYP004:A signature takes or returns object",
        Justification = "EF boundary. EF gives the value of a foreign key as object, and the method checks that it is a string ID.")]
    private EntityEntry<BaseEntity> TrackedOwner(EntityEntry<BaseEntity> child, IForeignKey ownerKey, object? ownerId)
    {
        var ownerType = ownerKey.PrincipalEntityType;
        return ownerId is string id && _entries.TryGetValue((ownerType.GetRootType(), id), out var tracked)
            ? tracked
            : throw new InvalidOperationException(
                $"The {ownerType.ClrType.Name} '{ownerId}' owns a {child.Metadata.ClrType.Name} in an aggregate that changed, but the {ownerType.ClrType.Name} is not tracked. Load the {ownerType.ClrType.Name}, then change the {child.Metadata.ClrType.Name} through it.");
    }

    private AuditSubject SubjectOfEntry(EntityEntry<BaseEntity> entry)
    {
        var root = entry;
        var visited = new HashSet<BaseEntity>(ReferenceEqualityComparer.Instance) { entry.Entity };
        while (OwnerOf(root) is { } owner)
        {
            if (!visited.Add(owner.Entity))
                throw new InvalidOperationException(
                    $"The owners of {entry.Metadata.ClrType.Name} '{entry.Entity.Id}' form a cycle at {owner.Metadata.ClrType.Name} '{owner.Entity.Id}', so the audit log cannot find its aggregate root. Give each entity one owner through a Cascade foreign key, and do not let an entity own itself.");
            root = owner;
        }

        var tenantId = TenantOf(root);
        if (!ReferenceEquals(root.Entity, entry.Entity) && entry.Entity is ITenantable tenantable && tenantable.TenantId != tenantId)
            throw new InvalidOperationException(
                $"{entry.Metadata.ClrType.Name} '{entry.Entity.Id}' has the tenant '{tenantable.TenantId}', but its aggregate root {root.Metadata.ClrType.Name} '{root.Entity.Id}' has the tenant '{tenantId}'. Give the {entry.Metadata.ClrType.Name} the tenant of its parent.");

        return new AuditSubject(entry.Metadata.ClrType.Name, entry.Entity.Id, root.Metadata.ClrType.Name,
            root.Entity.Id, tenantId);
    }

    private static string TenantOf(EntityEntry<BaseEntity> root) => root.Entity switch
    {
        Tenant tenant => tenant.Id,
        ITenantable tenantable => tenantable.TenantId,
        _ => throw new InvalidOperationException(
            $"{root.Metadata.ClrType.Name} is an aggregate root with no tenant, so the audit log cannot find the tenant of its changes. Implement ITenantable on it, or give it an owner through a Cascade foreign key."),
    };
}

/// <summary>Reads the changed entries of the tracker into plain snapshots. It runs after the stamps.</summary>
internal static class AuditSnapshots
{
    public static IEnumerable<EntitySnapshot> Take(TrackedAggregates aggregates, AuditModel model)
    {
        foreach (var entry in aggregates.Changed)
        {
            var isAdded = entry.State == EntityState.Added;
            var isDeleted = entry.Property(e => e.IsDeleted);
            var properties = model.ValuesOf(entry.Metadata)
                .Where(value => value.IsRecorded)
                .Select(value => Snapshot(entry, value, isAdded))
                .ToList();

            yield return new EntitySnapshot(aggregates.SubjectOf(entry), isAdded,
                WasDeleted: !isAdded && isDeleted.OriginalValue, IsDeleted: isDeleted.CurrentValue, properties);
        }
    }

    // A snapshot holds provider values, so it holds what the column holds.
    private static PropertySnapshot Snapshot(EntityEntry<BaseEntity> entry, AuditedValue value, bool isAdded)
        => new(value.Path, isAdded ? null : value.Column.ProviderValueOf(entry, original: true),
            value.Column.ProviderValueOf(entry, original: false));
}
