namespace FullstackTemplate.FunctionalTests.FunctionalTests.Mcp;

using System.Reflection;
using System.Text.Json;
using FullstackTemplate.Server.Resources.Entrypoints;
using FullstackTemplate.SharedTestHelpers.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Shouldly;

/// <summary>
/// An MCP client keeps the tool names and the arguments that it read. The baseline file lists the released tools: a
/// lost tool, a lost or retyped parameter, or a new required parameter fails. A change that a released client can take,
/// such as a new tool or a new optional parameter, fails until its line is committed in the file: a local run writes
/// the line into the file, and a CI run prints it. The test runs only when the contract freeze is on.
/// </summary>
public class ReleasedMcpToolTests
{
    private const string McpToolsFile = "tests/FullstackTemplate.FunctionalTests/FunctionalTests/Mcp/released-mcp-tools.txt";

    private static readonly string[] Header =
    [
        "The name and the parameters of each released MCP tool of the Server, one tool on each line:",
        "name required:type optional?:type",
        "A released tool keeps its name and its parameters, and gets no new required parameter. See ReleasedMcpToolTests.",
    ];

    [Test]
    [FrozenContract]
    public void no_released_mcp_tool_loses_a_name_or_a_parameter_or_gains_a_required_parameter()
    {
        // Arrange
        // The tools of the running Server, so that a parameter that DI fills is not an argument. BackWave owns the
        // contract of its own tools, so the test reads only the tools of the Server.
        // Reflection, a test: it reads the method of the tool. The SDK puts the method first in its metadata.
        var current = (TestingWebApplicationFactory.Instance.Services.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection ?? [])
            .Where(tool => tool.Metadata.OfType<MethodInfo>().FirstOrDefault()?.DeclaringType?.Assembly == typeof(EntrypointRegistration).Assembly)
            .Select(tool => ToolSignature.Of(tool.ProtocolTool.Name, tool.ProtocolTool.InputSchema))
            .ToDictionary(t => t.Name, StringComparer.Ordinal);
        if (ContractFreeze.WritesBaselines)
            ContractFreeze.WriteBaseline(McpToolsFile, Header, current.Values.Select(t => t.ToString()).Order(StringComparer.Ordinal));
        var released = ContractFreeze.ReadBaseline(McpToolsFile).Select(ToolSignature.Parse).ToDictionary(t => t.Name, StringComparer.Ordinal);

        // Act
        var gaps = released.Keys.Union(current.Keys)
            .Order(StringComparer.Ordinal)
            .SelectMany(name => Breaks(released.GetValueOrDefault(name), current.GetValueOrDefault(name)))
            .ToList();
        var added = gaps.Count == 0 ? Additions(released, current) : [];
        if (ContractFreeze.WritesAdditions && added.Count > 0)
            WriteAdditions(added);

        // Assert
        current.ShouldNotBeEmpty();
        gaps.ShouldBeEmpty();
        added.Select(tool => ContractFreeze.AdditionFailure(McpToolsFile, tool.Name, tool.ToString())).ShouldBeEmpty();
    }

    private static IEnumerable<string> Breaks(ToolSignature? released, ToolSignature? current)
    {
        const string NewName = "To change the arguments in a way that breaks a client, add a tool with a new name, and "
            + "keep the old tool. A new parameter of a tool that exists must be optional, with the default null after "
            + "the CancellationToken.";
        if (released is null)
            return [];
        if (current is null)
            return [$"{released.Name}: a released MCP tool has this name. Restore the tool. {NewName}"];

        return released.Parameters.Select(p => (Name: p.Key, Was: p.Value, Now: current.Parameters.GetValueOrDefault(p.Key)))
            .Select(p => p.Now is null ? $"it lost the released parameter {p.Name}. Restore it."
                : p.Now.Type != p.Was.Type ? $"the parameter {p.Name} changed its type from {p.Was.Type} to {p.Now.Type}. Restore the type."
                : p.Now.Required && !p.Was.Required ? $"the released parameter {p.Name} is now required. Make it optional again."
                : null)
            .Concat(current.Parameters.Where(p => p.Value.Required && !released.Parameters.ContainsKey(p.Key))
                .Select(p => $"the new parameter {p.Key} is required, so a released client that does not send it fails."))
            .OfType<string>()
            .Select(gap => $"{current.Name}: {gap} {NewName}");
    }

    // A new tool, or a tool that changed in a way that a client can take
    private static List<ToolSignature> Additions(Dictionary<string, ToolSignature> released, Dictionary<string, ToolSignature> current)
        => current.Values
            .Where(tool => !released.TryGetValue(tool.Name, out var was) || was.ToString() != tool.ToString())
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

    // A new tool goes at the end of the file. A tool that changed gets its new line in place of the old line.
    private static void WriteAdditions(List<ToolSignature> added)
    {
        var path = ContractFreeze.PathOf(McpToolsFile);
        var lines = File.ReadAllLines(path).ToList();
        foreach (var tool in added)
        {
            var index = lines.FindIndex(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() == tool.Name);
            if (index < 0)
                lines.Add(tool.ToString());
            else
                lines[index] = tool.ToString();
        }

        File.WriteAllLines(path, lines);
    }

    private sealed record Parameter(string Type, bool Required);

    /// <summary>A tool name and its parameters, in the form <c>name parameter:type optional?:type</c>.</summary>
    private sealed record ToolSignature(string Name, SortedDictionary<string, Parameter> Parameters)
    {
        public static ToolSignature Parse(string line)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var parameters = new SortedDictionary<string, Parameter>(StringComparer.Ordinal);
            foreach (var part in parts.Skip(1))
            {
                var (name, type) = (part[..part.IndexOf(':', StringComparison.Ordinal)], part[(part.IndexOf(':', StringComparison.Ordinal) + 1)..]);
                parameters[name.TrimEnd('?')] = new Parameter(type, !name.EndsWith('?'));
            }

            return new ToolSignature(parts[0], parameters);
        }

        public static ToolSignature Of(string name, JsonElement inputSchema)
        {
            var required = inputSchema.TryGetProperty("required", out var list)
                ? list.EnumerateArray().Select(item => item.GetString()).ToHashSet(StringComparer.Ordinal)
                : [];
            var parameters = new SortedDictionary<string, Parameter>(StringComparer.Ordinal);
            if (inputSchema.TryGetProperty("properties", out var properties))
            {
                foreach (var property in properties.EnumerateObject())
                    parameters[property.Name] = new Parameter(TypeOf(property.Value), required.Contains(property.Name));
            }

            return new ToolSignature(name, parameters);
        }

        public override string ToString()
            => string.Join(' ', [Name, .. Parameters.Select(p => $"{p.Key}{(p.Value.Required ? "" : "?")}:{p.Value.Type}")]);

        private static string TypeOf(JsonElement schema)
            => !schema.TryGetProperty("type", out var type) ? "any"
                : type.ValueKind == JsonValueKind.Array
                    ? string.Join('|', type.EnumerateArray().Select(t => t.GetString()).Order(StringComparer.Ordinal))
                    : type.GetString() ?? "any";
    }
}
