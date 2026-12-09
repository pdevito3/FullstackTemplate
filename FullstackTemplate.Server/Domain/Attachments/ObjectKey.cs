namespace FullstackTemplate.Server.Domain.Attachments;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// The key of one object in storage: <see cref="StoredFile.TenantPrefix"/> of its tenant, then segments of lower-case
/// ASCII letters, digits, <c>_</c>, and <c>-</c>, as in <c>tenants/ten_1/workshops/wks_2/attachments/wat_3</c>. Entity
/// IDs and fixed words fit, and an email, a file name, or a name that a user typed does not. Thus a job payload can
/// carry the key, and an operator can read it.
/// </summary>
[JsonConverter(typeof(ObjectKeyJsonConverter))]
public sealed record ObjectKey
{
    /// <exception cref="ArgumentException">
    /// The key does not start with <see cref="StoredFile.TenantsPrefix"/>, has no segment after the tenant, or has a
    /// segment that is empty or holds another character.
    /// </exception>
    public ObjectKey(string value)
    {
        if (value is null
            || !value.StartsWith(StoredFile.TenantsPrefix, StringComparison.Ordinal)
            || value[StoredFile.TenantsPrefix.Length..].Split('/') is not { Length: >= 2 } segments
            || !segments.All(IsSegment))
            throw new ArgumentException(
                $"An object key is {StoredFile.TenantsPrefix}{{tenantId}}/ and then IDs and lower-case words, separated by /.",
                nameof(value));

        Value = value;
        TenantId = segments[0];
    }

    public string Value { get; }

    /// <summary>The tenant in the key, the first segment after <see cref="StoredFile.TenantsPrefix"/>.</summary>
    public string TenantId { get; }

    private static bool IsSegment(string segment)
        => segment.Length > 0 && segment.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '_' or '-');

    /// <summary>Writes the key as its text, so that a job payload stays a string.</summary>
    internal sealed class ObjectKeyJsonConverter : JsonConverter<ObjectKey>
    {
        public override ObjectKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.GetString() is { } text ? new(text) : throw new JsonException("An object key is a string.");

        public override void Write(Utf8JsonWriter writer, ObjectKey value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.Value);
    }
}
