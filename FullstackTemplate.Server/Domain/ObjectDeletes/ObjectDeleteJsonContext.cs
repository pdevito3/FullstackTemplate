namespace FullstackTemplate.Server.Domain.ObjectDeletes;

using System.Text.Json.Serialization;

/// <summary>The object delete jobs with a member that the BackWave codec gives to System.Text.Json, such as a key.</summary>
[JsonSerializable(typeof(DeleteObject))]
internal sealed partial class ObjectDeleteJsonContext : JsonSerializerContext;
