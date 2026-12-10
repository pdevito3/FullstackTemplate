namespace FullstackTemplate.UnitTests.Architecture;

using System.CodeDom.Compiler;
using System.ComponentModel;
using System.Reflection;
using System.Text.RegularExpressions;
using FullstackTemplate.Server.Domain.Users;
using FullstackTemplate.Server.Resources;
using FullstackTemplate.Server.Resources.Entrypoints.Http;
using global::Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing.Patterns;
using ModelContextProtocol.Server;
using Mono.Cecil;
using Mono.Cecil.Cil;

/// <summary>
/// Sorts the types of one assembly into core, adapters, the shared plumbing, and the gRPC contract, and finds the
/// types that break a boundary rule. The rules read the IL with Mono.Cecil, so they see a dependency in a method
/// body, an attribute argument, or a generic constraint, not only in a signature. A nested type, such as the state
/// machine of an async method, belongs to its outermost type, so a result names only top-level types.
/// <list type="bullet">
/// <item>An adapter is an <see cref="IEndpoint"/>, an <see cref="McpServerToolTypeAttribute"/> class, a gRPC service
/// (a class whose base has <see cref="BindServiceMethodAttribute"/>), or a hand-written type in a
/// <c>Grpc.V{n}</c> namespace, such as a map from a DTO to a message.</item>
/// <item>The shared plumbing is the <c>Resources.Entrypoints</c> namespaces under the root namespace.</item>
/// <item>The gRPC contract is the code that protoc generates in a <c>Grpc.V{n}</c> namespace.</item>
/// <item>The composition root wires the core to the entrypoints, so it sees both: <c>Program</c> in the global
/// namespace, and the types that the scope names.</item>
/// <item>Each other type under the root namespace is core.</item>
/// </list>
/// </summary>
/// <param name="assembly">The assembly to scan.</param>
/// <param name="rootNamespace">The root namespace of the assembly. A type outside it is not core.</param>
/// <param name="compositionRoot">The full names of the types that wire the host, outside the global namespace.</param>
/// <param name="allowedTransportTypes">The full names of the transport types that core can use.</param>
public sealed partial class BoundaryScanner(
    Assembly assembly,
    string rootNamespace,
    IEnumerable<string>? compositionRoot = null,
    IEnumerable<string>? allowedTransportTypes = null)
{
    /// <summary>The namespaces of the transport libraries. Only an adapter or the shared plumbing can use them.</summary>
    public static readonly string[] TransportNamespaces =
    [
        "Microsoft.AspNetCore.Http",
        "Microsoft.AspNetCore.Mvc",
        "Microsoft.AspNetCore.OpenApi",
        "Microsoft.AspNetCore.Routing",
        "Microsoft.OpenApi",
        "Asp.Versioning",
        "Swashbuckle",
        "Grpc",
        "Google.Protobuf",
        "Google.Rpc",
        "ModelContextProtocol",
    ];

    private static readonly string[] PermissionCheckTypes = [typeof(Caller).FullName!, typeof(IPermissionGuard).FullName!];

    private readonly Assembly _assembly = assembly;
    private readonly string _rootNamespace = rootNamespace;
    private readonly string _sharedPlumbing = rootNamespace + ".Resources.Entrypoints";
    private readonly HashSet<string> _compositionRoot = (compositionRoot ?? []).ToHashSet(StringComparer.Ordinal);
    private readonly HashSet<string> _allowedTransportTypes = (allowedTransportTypes ?? []).ToHashSet(StringComparer.Ordinal);
    // Cecil reads the method bodies on demand, so the module stays open. It reads from memory, so no file stays open.
    private readonly ModuleDefinition _module = ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(assembly.Location)));

    private readonly Lazy<ModuleDefinition> _moduleWithPdb = new(() => ModuleDefinition.ReadModule(
        new MemoryStream(File.ReadAllBytes(assembly.Location)),
        new ReaderParameters
        {
            ReadSymbols = true,
            SymbolStream = new MemoryStream(File.ReadAllBytes(Path.ChangeExtension(assembly.Location, ".pdb"))),
        }));

    /// <summary>The database. Only a handler or a service can use it, so an adapter must send a MediatR request.</summary>
    public string[] DatabaseNamespaces =>
    [
        _rootNamespace + ".Databases",
        "Microsoft.EntityFrameworkCore",
        "Npgsql",
    ];

    [GeneratedRegex(@"\.Grpc\.V\d+$")]
    private static partial Regex GrpcContractNamespace();

    /// <summary>Rule 1: the core types that use a transport library.</summary>
    public string[] CoreThatUsesATransport()
        => TypesWithDependencyOnAny(CoreTypes(), TransportNamespaces, _allowedTransportTypes);

    /// <summary>Rule 2: the core types that use an adapter, the shared plumbing, or the gRPC contract.</summary>
    public string[] CoreThatUsesAnEntrypoint()
    {
        var entrypoints = AdapterNames()
            .Concat(GrpcContractNamespaces())
            .Append(_sharedPlumbing)
            .ToArray();
        return TypesWithDependencyOnAny(CoreTypes(), entrypoints, []);
    }

    /// <summary>Rule 3: the adapters and the shared plumbing that use the database.</summary>
    public string[] AdaptersThatUseTheDatabase()
    {
        var adapterNames = AdapterNames();
        var adaptersAndPlumbing = AllTypes().Where(t =>
            adapterNames.Contains(Outermost(t).FullName) || IsSharedPlumbing(Outermost(t)));
        return TypesWithDependencyOnAny(adaptersAndPlumbing, DatabaseNamespaces, []);
    }

    /// <summary>
    /// Rule 4: the core types that create an <see cref="IRunsAgainWhenRaced"/> request. A run again discards each
    /// tracked change of the DI scope, so only an entrypoint sends one. The copy method of a record request does not
    /// count.
    /// </summary>
    public string[] CoreThatCreatesARunAgainRequest()
        => CoreTypes()
            .Where(type => type.Methods
                .Where(method => method.HasBody && method.Name != "<Clone>$")
                .SelectMany(method => method.Body.Instructions)
                .Any(CreatesARunAgainRequest))
            .Select(type => Outermost(type).FullName)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();

    public string[] TypesThatUseAny(params string[] prefixes)
        => TypesWithDependencyOnAny(
            AllTypes().Where(type => Outermost(type).Namespace is var ns
                && (ns == _rootNamespace || ns.StartsWith(_rootNamespace + ".", StringComparison.Ordinal))),
            prefixes,
            []);

    /// <summary>
    /// Rule 5: the HTTP endpoints out of place or out of shape. An endpoint is a public sealed <c>[Feature]Endpoint</c>
    /// in <c>Features/[Feature]/[Feature].Http.cs</c>, next to the static class <c>[Feature]</c> in
    /// <c>[Feature].cs</c> of the same namespace. Each method or lambda that it maps to a route returns a <c>Task</c> of
    /// a typed result, so that OpenAPI reads each status from the type. The file of a type comes from the sequence
    /// points of the PDB.
    /// </summary>
    public string[] EndpointFaults()
    {
        var found = new List<string>();
        foreach (var (definition, type) in TopLevelAdapters().Where(a => typeof(IEndpoint).IsAssignableFrom(a.Type)))
        {
            found.AddRange(AdapterPlaceProblems(definition, type, "Endpoint", ".Http.cs"));
            if (!type.IsSealed)
                found.Add($"{type.FullName}: make the endpoint sealed");
            foreach (var handler in HandlersOf(definition, type))
            {
                var result = handler.ReturnType.IsGenericType && handler.ReturnType.GetGenericTypeDefinition() == typeof(Task<>)
                    ? handler.ReturnType.GetGenericArguments()[0]
                    : null;
                if (result is null || result == typeof(IResult) || !typeof(IResult).IsAssignableFrom(result))
                    found.Add($"{type.FullName}: make {NameOf(handler)} return a Task of a typed result, such as Task<Ok<TDto>> or Task<Results<Ok<TDto>, NotFound>>");
            }
        }
        return found.Order(StringComparer.Ordinal).ToArray();
    }

    private const BindingFlags DeclaredMethods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private static IEnumerable<MethodInfo> HandlersOf(TypeDefinition definition, Type type)
        => type.GetMethods(DeclaredMethods).Where(m => m.Name == "Handle").Concat(DelegatesMadeInMap(definition, type)).Distinct();

    private static readonly HashSet<string> RouteMaps = ["Map", "MapGet", "MapPost", "MapPut", "MapDelete", "MapPatch", "MapMethods", "MapFallback"];

    private static IEnumerable<MethodInfo> DelegatesMadeInMap(TypeDefinition definition, Type type)
        => definition.Methods.Where(m => m.HasBody && (m.Name == nameof(IEndpoint.Map) || m.Name.EndsWith("." + nameof(IEndpoint.Map), StringComparison.Ordinal)))
            .SelectMany(m => m.Body.Instructions)
            .Where(i => i.OpCode.Code is Code.Ldftn or Code.Ldvirtftn && IsPassedToARouteMap(i))
            .Select(i => ((MethodReference)i.Operand).Resolve())
            .OfType<MethodDefinition>()
            .Where(method => method.Module == definition.Module)
            .Select(method => type.Module.ResolveMethod(method.MetadataToken.ToInt32()))
            .OfType<MethodInfo>();

    /// <summary>
    /// The delegate goes straight into the route map: <c>ldftn; newobj</c>, then <c>dup; stsfld</c> when the compiler
    /// caches a lambda, then the call. A delegate kept in a local or passed to another call is not a route handler.
    /// </summary>
    private static bool IsPassedToARouteMap(Instruction loadFunction)
    {
        var next = loadFunction.Next;
        if (next?.OpCode.Code is not Code.Newobj)
            return false;
        next = next.Next;
        if (next?.OpCode.Code is Code.Dup && next.Next?.OpCode.Code is Code.Stsfld)
            next = next.Next.Next;
        return next?.OpCode.Code is Code.Call or Code.Callvirt && RouteMaps.Contains(((MethodReference)next.Operand).Name);
    }

    private static string NameOf(MethodInfo handler)
    {
        var localFunction = handler.Name.IndexOf("g__", StringComparison.Ordinal);
        if (localFunction >= 0)
            return handler.Name[(localFunction + 3)..handler.Name.IndexOf('|', localFunction)];
        return handler.Name.StartsWith('<') ? "the lambda of Map" : handler.Name;
    }

    /// <summary>
    /// Rule 6: the MCP tool types out of place or out of shape. A tool type is a public static <c>[Feature]Tool</c> in
    /// <c>Features/[Feature]/[Feature].Mcp.cs</c>, next to <c>[Feature].cs</c>. Each tool gives structured content, has a
    /// description, describes each parameter that the client fills, and returns one object, not a list, so that the
    /// output schema is an object.
    /// </summary>
    public string[] ToolFaults()
    {
        var found = new List<string>();
        foreach (var (definition, type) in TopLevelAdapters().Where(a => a.Type.IsDefined(typeof(McpServerToolTypeAttribute))))
        {
            found.AddRange(AdapterPlaceProblems(definition, type, "Tool", ".Mcp.cs"));
            if (!type.IsAbstract || !type.IsSealed)
                found.Add($"{type.FullName}: make the tool type a static class");
            foreach (var tool in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
                         .Where(m => m.IsDefined(typeof(McpServerToolAttribute))))
            {
                var name = $"{type.FullName}.{tool.Name}";
                if (!tool.GetCustomAttribute<McpServerToolAttribute>()!.UseStructuredContent)
                    found.Add($"{name}: set UseStructuredContent = true on [McpServerTool]");
                if (!tool.IsDefined(typeof(DescriptionAttribute)))
                    found.Add($"{name}: add [Description] to the tool");
                foreach (var parameter in tool.GetParameters().Where(p => !IsBoundBySdk(p.ParameterType) && !p.IsDefined(typeof(DescriptionAttribute))))
                    found.Add($"{name}: add [Description] to the parameter {parameter.Name}");
                if (IsList(ResultOf(tool.ReturnType)))
                    found.Add($"{name}: return one object, such as McpPage<TDto>, not a list");
            }
        }
        return found.Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// Rule 7: the route parameters of an ID that have a constraint, such as <c>{id:int}</c>. A constraint turns a bad
    /// ID into a 404 of the router, not the 404 of the handler with its problem details. The rule reads each route
    /// template that an endpoint loads as a string.
    /// </summary>
    public string[] RouteIdsWithAConstraint()
        => AllTypes()
            .Where(t => AdapterNames().Contains(Outermost(t).FullName))
            .SelectMany(t => t.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions))
            .Select(i => i.Operand as string)
            .OfType<string>()
            .Where(text => text.StartsWith('/'))
            .Distinct(StringComparer.Ordinal)
            .Where(route => RoutePatternFactory.Parse(route).Parameters.Any(p => IsIdName(p.Name) && p.ParameterPolicies.Count > 0))
            .Order(StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Rule 8: the request handlers that read a <c>DbSet</c> of the context before their first permission check. A
    /// permission check is a <c>Require*</c> method of <c>Caller</c> or <c>IPermissionGuard</c>, or a method of the
    /// assembly that calls one, such as a guard method of an entity action. A handler with no check is not in the rule.
    /// The result names the top-level type of the handler.
    /// </summary>
    public string[] HandlersThatQueryBeforeTheCheck()
    {
        var checks = PermissionChecks();
        return AllTypes()
            .Where(IsRequestHandler)
            .Where(handler => handler.Methods.Where(m => m.Name == "Handle").Any(handle =>
            {
                var body = BodyOf(handle).ToList();
                var check = body.FindIndex(i => CallsAny(i, checks));
                return check > 0 && body.Take(check).Any(ReadsADbSet);
            }))
            .Select(type => Outermost(type).FullName)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Rule 9: the adapters that use <see cref="Caller"/> or <see cref="IPermissionGuard"/>. The handler checks the
    /// permission, so each entrypoint gets the same check.
    /// </summary>
    public string[] AdaptersThatCheckAPermission()
        => TypesWithDependencyOnAny(AdapterTypes(), PermissionCheckTypes, []);

    /// <summary>
    /// Rule 10: the adapters with a catch or a filter block. The exception handler of the entrypoint maps each domain
    /// exception to a response, so each entrypoint gives the same response. The catch that the compiler adds to the
    /// state machine of an async method, or for an <c>await using</c>, does not count.
    /// </summary>
    public string[] AdaptersThatCatch()
        => AdapterTypes()
            .Where(type => type.Methods.Any(method => method.HasBody && method.Body.ExceptionHandlers.Any(handler =>
                handler.HandlerType is ExceptionHandlerType.Catch or ExceptionHandlerType.Filter
                && !IsAsyncMachineCatch(handler) && !IsAwaitUsingCatch(handler))))
            .Select(type => Outermost(type).FullName)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Rule 11: the handlers of an <see cref="IRunsAgainWhenRaced"/> request with more than one save. A run again
    /// discards the tracked changes of the lost run, so a first save that committed would run again with the second.
    /// The handler makes each change, then saves one time. A save in a lambda or an async method of the handler counts.
    /// </summary>
    public string[] RunAgainHandlersThatSaveMoreThanOnce()
        => RequestHandlers()
            .Where(handler => HandledRequests(handler).Any(r => RunAgainRequest(r) is not null))
            .Where(handler => CallSites(handler, IsSave) > 1)
            .Select(handler => handler.FullName)
            .Order(StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Rule 12: the handlers that take a root lock more than one time. A second lock while the first is held can
    /// deadlock with a request that takes them in the other order, and a second lock after the first is free loses
    /// what the first one guarded.
    /// </summary>
    public string[] HandlersThatTakeMoreThanOneLock()
        => RequestHandlers()
            .Where(handler => CallSites(handler, TakesARootLock) > 1)
            .Select(handler => handler.FullName)
            .Order(StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Rule 13: the core types that create a request whose handler takes a root lock. MediatR runs the handler in the
    /// scope and the transaction of the sender, so a sender that holds a lock or an open transaction waits on itself.
    /// Only an entrypoint sends such a request. The request type itself, such as its copy method, does not count.
    /// </summary>
    public string[] CoreThatCreatesALockingRequest()
    {
        var locking = RequestHandlers()
            .Where(handler => CallSites(handler, TakesARootLock) > 0)
            .SelectMany(HandledRequests)
            .Select(r => r.FullName)
            .ToHashSet(StringComparer.Ordinal);
        return CoreTypes()
            .Where(type => type.Methods
                .Where(method => method.HasBody && method.Name != "<Clone>$")
                .SelectMany(method => method.Body.Instructions)
                .Any(i => CreatedType(i) is { } created && locking.Contains(created.FullName)
                    && created.Resolve() is { } request && Outermost(request) != Outermost(type)))
            .Select(type => Outermost(type).FullName)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>The top-level adapter types.</summary>
    public HashSet<string> AdapterNames()
        => AllTypes()
            .Where(t => t.DeclaringType is null && IsAdapter(t))
            .Select(t => t.FullName)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>The top-level core types.</summary>
    public HashSet<string> CoreNames()
        => CoreTypes().Select(t => Outermost(t).FullName).ToHashSet(StringComparer.Ordinal);

    /// <summary>The namespaces that hold the generated gRPC contract.</summary>
    public string[] GrpcContractNamespaces()
        => AllTypes()
            .Where(t => t.DeclaringType is null && IsGrpcContract(t))
            .Select(t => t.Namespace)
            .Distinct()
            .ToArray();

    private IEnumerable<(TypeDefinition Definition, Type Type)> TopLevelAdapters()
        => AllTypes()
            .Where(t => t.DeclaringType is null && IsAdapter(t))
            .Select(t => (t, _assembly.GetType(t.FullName)!));

    private IEnumerable<string> AdapterPlaceProblems(TypeDefinition definition, Type type, string suffix, string fileSuffix)
    {
        if (!type.IsPublic)
            yield return $"{type.FullName}: make the adapter public";
        if (!type.Name.EndsWith(suffix, StringComparison.Ordinal))
        {
            yield return $"{type.FullName}: name the adapter [Feature]{suffix}";
            yield break;
        }

        var feature = type.Name[..^suffix.Length];
        var file = SourceFileOf(definition);
        var folder = $"/Features/{feature}/";
        if (file is null || !file.EndsWith(folder + feature + fileSuffix, StringComparison.Ordinal))
            yield return $"{type.FullName}: move the adapter to Features/{feature}/{feature}{fileSuffix}";

        var featureType = AllTypes().FirstOrDefault(t => t.DeclaringType is null && t.FullName == $"{type.Namespace}.{feature}");
        var featureFile = featureType is null ? null : SourceFileOf(featureType);
        if (featureFile is null || !featureFile.EndsWith(folder + feature + ".cs", StringComparison.Ordinal))
            yield return $"{type.FullName}: put the static class {feature} with its request and handler in Features/{feature}/{feature}.cs, in the namespace {type.Namespace}";
    }

    private string? SourceFileOf(TypeDefinition type) => SourceFileOf(type.FullName);

    /// <summary>
    /// The source file of a top-level type: the document of the first sequence point of a method of the type or of a
    /// nested type, such as the handler of a feature class. Null for a type with no method body.
    /// </summary>
    public string? SourceFileOf(string fullName)
        => _moduleWithPdb.Value.GetType(fullName) is { } type ? DocumentOf(type)?.Replace('\\', '/') : null;

    private static string? DocumentOf(TypeDefinition type)
        => type.Methods
               .Select(m => m.DebugInformation.SequencePoints.FirstOrDefault()?.Document.Url)
               .FirstOrDefault(url => url is not null)
           ?? type.NestedTypes.Select(DocumentOf).FirstOrDefault(url => url is not null);

    // An adapter sends a MediatR request, so it takes no other service
    private static bool IsBoundBySdk(Type type)
        => type == typeof(CancellationToken)
           || type == typeof(IServiceProvider)
           || type.Namespace is { } ns && (ns == "MediatR" || ns.StartsWith("ModelContextProtocol", StringComparison.Ordinal));

    private static Type ResultOf(Type type)
        => type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Task<>) || type.GetGenericTypeDefinition() == typeof(ValueTask<>))
            ? type.GetGenericArguments()[0]
            : type;

    private static bool IsList(Type type) => type != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(type);

    private static bool IsIdName(string name)
        => name.Equals("id", StringComparison.OrdinalIgnoreCase)
           || name.Equals("identifier", StringComparison.OrdinalIgnoreCase)
           || name.EndsWith("Id", StringComparison.Ordinal);

    private IEnumerable<TypeDefinition> AdapterTypes()
    {
        var adapterNames = AdapterNames();
        return AllTypes().Where(t => adapterNames.Contains(Outermost(t).FullName));
    }

    // The state machine of an async method catches each exception and gives it to the builder of the task
    private static bool IsAsyncMachineCatch(ExceptionHandler handler)
    {
        for (var instruction = handler.HandlerStart; instruction is not null && instruction != handler.HandlerEnd; instruction = instruction.Next)
            if (instruction.Operand is MethodReference { Name: "SetException" } method
                && method.DeclaringType.Namespace == "System.Runtime.CompilerServices")
                return true;
        return false;
    }

    // An await using keeps the exception of its body in a variable, and throws it again after DisposeAsync. A catch
    // with no type in C# pops the exception instead
    private static bool IsAwaitUsingCatch(ExceptionHandler handler)
    {
        if (handler.CatchType?.FullName != typeof(object).FullName || handler.HandlerStart.OpCode.Code == Code.Pop)
            return false;
        for (var instruction = handler.HandlerStart; instruction is not null && instruction != handler.HandlerEnd; instruction = instruction.Next)
            if (instruction.OpCode.Code is Code.Call or Code.Callvirt or Code.Newobj)
                return false;
        return true;
    }

    private bool IsAdapter(TypeDefinition type)
    {
        var reflected = _assembly.GetType(type.FullName.Replace('/', '+'));
        if (reflected is null || !reflected.IsClass)
            return false;
        return typeof(IEndpoint).IsAssignableFrom(reflected)
            || reflected.IsDefined(typeof(McpServerToolTypeAttribute))
            || reflected.BaseType?.IsDefined(typeof(BindServiceMethodAttribute)) == true
            || GrpcContractNamespace().IsMatch(type.Namespace) && !IsGrpcContract(type);
    }

    /// <summary>
    /// protoc marks the members of the code that it generates with <see cref="GeneratedCodeAttribute"/>. The
    /// reflection class of a proto file has no mark, but it holds the <c>FileDescriptor</c> of the file.
    /// </summary>
    private static bool IsGrpcContract(TypeDefinition type)
    {
        if (!GrpcContractNamespace().IsMatch(type.Namespace))
            return false;
        return HasGeneratedCode(type)
            || type.Properties.Any(p => p.Name == "Descriptor"
                && p.PropertyType.FullName == "Google.Protobuf.Reflection.FileDescriptor");
    }

    private static bool HasGeneratedCode(TypeDefinition type)
    {
        static bool Marked(Mono.Cecil.ICustomAttributeProvider provider)
            => provider.CustomAttributes.Any(a => a.AttributeType.FullName == typeof(GeneratedCodeAttribute).FullName);
        return Marked(type)
            || type.Methods.Any(Marked)
            || type.Fields.Any(Marked)
            || type.Properties.Any(Marked)
            || type.NestedTypes.Any(HasGeneratedCode);
    }

    // A struct is also built in place, with call .ctor or initobj. A class calls the .ctor of its base with call. A
    // with expression calls the copy method of the record.
    private static bool CreatesARunAgainRequest(Instruction instruction) => instruction switch
    {
        { OpCode.Code: Code.Call or Code.Callvirt, Operand: MethodReference { Name: "<Clone>$" } clone }
            => RunAgainRequest(clone.DeclaringType) is not null,
        { OpCode.Code: Code.Newobj, Operand: MethodReference constructor }
            => RunAgainRequest(constructor.DeclaringType) is not null,
        { OpCode.Code: Code.Call, Operand: MethodReference { Name: ".ctor" } constructor }
            => RunAgainRequest(constructor.DeclaringType) is { IsValueType: true },
        { OpCode.Code: Code.Initobj, Operand: TypeReference type } => RunAgainRequest(type) is not null,
        _ => false,
    };

    private static Type? RunAgainRequest(TypeReference type)
    {
        var assemblyName = type.Scope switch
        {
            ModuleDefinition module => module.Assembly.Name.Name,
            AssemblyNameReference reference => reference.Name,
            _ => null,
        };
        var reflected = assemblyName is null
            ? null
            : Type.GetType($"{type.GetElementType().FullName.Replace('/', '+')}, {assemblyName}");
        return reflected is not null && typeof(IRunsAgainWhenRaced).IsAssignableFrom(reflected) ? reflected : null;
    }

    private HashSet<string> PermissionChecks()
    {
        var checks = new HashSet<string>(StringComparer.Ordinal);
        var methods = AllTypes().SelectMany(t => t.Methods).Where(m => m.HasBody && !m.IsConstructor).ToList();
        for (var added = true; added;)
        {
            added = false;
            foreach (var method in methods.Where(m => !checks.Contains(m.FullName)))
                if (BodyOf(method).Any(i => CallsAny(i, checks)))
                    added |= checks.Add(method.FullName);
        }
        return checks;
    }

    private static bool CallsAny(Instruction instruction, HashSet<string> checks)
        => instruction is { OpCode.Code: Code.Call or Code.Callvirt, Operand: MethodReference method }
           && (method.Name.StartsWith("Require", StringComparison.Ordinal)
                   && PermissionCheckTypes.Contains(method.DeclaringType.GetElementType().FullName)
               || checks.Contains(method.GetElementMethod().FullName));

    private static bool ReadsADbSet(Instruction instruction)
        => instruction is { OpCode.Code: Code.Call or Code.Callvirt, Operand: MethodReference method }
           && IsContext(method.DeclaringType)
           && (method.Name == "Set" || method.Name.StartsWith("get_", StringComparison.Ordinal)
               && method.ReturnType is GenericInstanceType { ElementType.FullName: "Microsoft.EntityFrameworkCore.DbSet`1" });

    private static bool IsContext(TypeReference type)
    {
        for (var current = type.Resolve(); current is not null; current = current.BaseType?.Resolve())
            if (current.FullName == "Microsoft.EntityFrameworkCore.DbContext")
                return true;
        return false;
    }

    private static bool IsRequestHandler(TypeDefinition type)
        => type is { IsClass: true, IsAbstract: false }
           && type.Interfaces.Any(i => i.InterfaceType.GetElementType().FullName.StartsWith("MediatR.IRequestHandler`", StringComparison.Ordinal));

    private static Mono.Collections.Generic.Collection<Instruction> BodyOf(MethodDefinition method)
    {
        var machine = method.CustomAttributes
            .FirstOrDefault(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.AsyncStateMachineAttribute")
            ?.ConstructorArguments[0].Value as TypeReference;
        var body = machine?.Resolve()?.Methods.FirstOrDefault(m => m.Name == "MoveNext") ?? method;
        return body.HasBody ? body.Body.Instructions : [];
    }

    private static TypeReference? CreatedType(Instruction instruction) => instruction switch
    {
        { OpCode.Code: Code.Newobj, Operand: MethodReference constructor } => constructor.DeclaringType,
        { OpCode.Code: Code.Call or Code.Callvirt, Operand: MethodReference { Name: "<Clone>$" } clone } => clone.DeclaringType,
        { OpCode.Code: Code.Initobj, Operand: TypeReference type } => type,
        _ => null,
    };

    private IEnumerable<TypeDefinition> RequestHandlers() => AllTypes().Where(IsRequestHandler);

    private static IEnumerable<TypeReference> HandledRequests(TypeDefinition handler)
        => handler.Interfaces
            .Select(i => i.InterfaceType)
            .OfType<GenericInstanceType>()
            .Where(i => i.ElementType.FullName.StartsWith("MediatR.IRequestHandler`", StringComparison.Ordinal))
            .Select(i => i.GenericArguments[0]);

    private static int CallSites(TypeDefinition type, Func<Instruction, bool> matches)
        => type.Methods.Where(m => m.HasBody).Sum(m => m.Body.Instructions.Count(matches))
           + type.NestedTypes.Sum(nested => CallSites(nested, matches));

    private static bool IsSave(Instruction instruction)
        => instruction is { OpCode.Code: Code.Call or Code.Callvirt, Operand: MethodReference { Name: "SaveChanges" or "SaveChangesAsync" } method }
           && IsContext(method.DeclaringType);

    private static bool TakesARootLock(Instruction instruction)
        => instruction is { OpCode.Code: Code.Call or Code.Callvirt, Operand: MethodReference method }
           && method.Name.StartsWith("Run", StringComparison.Ordinal)
           && method.DeclaringType.FullName == "FullstackTemplate.Server.Databases.RootLock";

    private bool IsSharedPlumbing(TypeDefinition outer)
        => outer.Namespace == _sharedPlumbing || outer.Namespace.StartsWith(_sharedPlumbing + ".", StringComparison.Ordinal);

    private IEnumerable<TypeDefinition> CoreTypes()
    {
        var adapterNames = AdapterNames();
        return AllTypes().Where(type =>
        {
            var outer = Outermost(type);
            return (outer.Namespace == _rootNamespace || outer.Namespace.StartsWith(_rootNamespace + ".", StringComparison.Ordinal))
                && !IsSharedPlumbing(outer)
                && !IsGrpcContract(outer)
                && !adapterNames.Contains(outer.FullName)
                && !_compositionRoot.Contains(outer.FullName);
        });
    }

    /// <summary>
    /// The top-level types that use a type whose full name starts with one of the prefixes, for example a namespace,
    /// and that is not in the allowed set.
    /// </summary>
    private static string[] TypesWithDependencyOnAny(
        IEnumerable<TypeDefinition> types, string[] prefixes, HashSet<string> allowed)
        => types
            .Where(type => ReferencedTypes(type).Any(name => !allowed.Contains(name) && prefixes.Any(prefix =>
                name == prefix || name.StartsWith(prefix + ".", StringComparison.Ordinal)
                || name.StartsWith(prefix + "/", StringComparison.Ordinal)
                || name.StartsWith(prefix + "`", StringComparison.Ordinal))))
            .Select(type => Outermost(type).FullName)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// The full names of the types in the signatures, the attributes, the generic constraints, and the method bodies
    /// of a type. A generic argument names its own type, so <c>List`1&lt;IResult&gt;</c> also gives <c>IResult</c>.
    /// </summary>
    private static IEnumerable<string> ReferencedTypes(TypeDefinition type)
    {
        var found = new List<TypeReference?> { type.BaseType };
        found.AddRange(type.Interfaces.Select(i => i.InterfaceType));
        found.AddRange(AttributeTypes(type));
        found.AddRange(ConstraintTypes(type));
        foreach (var field in type.Fields)
        {
            found.Add(field.FieldType);
            found.AddRange(AttributeTypes(field));
        }
        foreach (var property in type.Properties)
        {
            found.Add(property.PropertyType);
            found.AddRange(AttributeTypes(property));
        }
        foreach (var @event in type.Events)
        {
            found.Add(@event.EventType);
            found.AddRange(AttributeTypes(@event));
        }
        foreach (var method in type.Methods)
        {
            found.Add(method.ReturnType);
            found.AddRange(AttributeTypes(method));
            found.AddRange(AttributeTypes(method.MethodReturnType));
            found.AddRange(ConstraintTypes(method));
            foreach (var parameter in method.Parameters)
            {
                found.Add(parameter.ParameterType);
                found.AddRange(AttributeTypes(parameter));
            }
            if (!method.HasBody)
                continue;
            found.AddRange(method.Body.Variables.Select(v => v.VariableType));
            foreach (var instruction in method.Body.Instructions)
                found.AddRange(OperandTypes(instruction));
        }
        return found.OfType<TypeReference>().SelectMany(Flatten).Select(t => t.FullName).Distinct();
    }

    private static IEnumerable<TypeReference> ConstraintTypes(IGenericParameterProvider provider)
        => provider.GenericParameters.SelectMany(parameter => parameter.Constraints
            .Select(c => c.ConstraintType)
            .Concat(AttributeTypes(parameter)));

    /// <summary>The type of each attribute, and each type in its constructor arguments and its named arguments.</summary>
    private static IEnumerable<TypeReference> AttributeTypes(Mono.Cecil.ICustomAttributeProvider provider)
        => provider.CustomAttributes.SelectMany(attribute => attribute.ConstructorArguments
            .Concat(attribute.Properties.Select(p => p.Argument))
            .Concat(attribute.Fields.Select(f => f.Argument))
            .SelectMany(ArgumentTypes)
            .Prepend(attribute.AttributeType));

    // A typeof argument is a TypeReference. A params or array argument holds more arguments
    private static IEnumerable<TypeReference> ArgumentTypes(CustomAttributeArgument argument) => argument.Value switch
    {
        TypeReference type => [type, argument.Type],
        CustomAttributeArgument inner => ArgumentTypes(inner).Append(argument.Type),
        CustomAttributeArgument[] items => items.SelectMany(ArgumentTypes).Append(argument.Type),
        _ => [argument.Type],
    };

    private static IEnumerable<TypeReference?> OperandTypes(Instruction instruction) => instruction.Operand switch
    {
        TypeReference typeReference => [typeReference],
        MethodReference method => method.Parameters.Select(p => p.ParameterType)
            .Append(method.DeclaringType)
            .Append(method.ReturnType)
            .Concat(method is GenericInstanceMethod generic ? generic.GenericArguments : []),
        FieldReference field => [field.DeclaringType, field.FieldType],
        _ => [],
    };

    // A generic instance, an array, or a by-ref type also uses its element type and its generic arguments
    private static IEnumerable<TypeReference> Flatten(TypeReference type)
    {
        yield return type;
        if (type is TypeSpecification specification)
            foreach (var inner in Flatten(specification.ElementType))
                yield return inner;
        if (type is GenericInstanceType generic)
            foreach (var inner in generic.GenericArguments.SelectMany(Flatten))
                yield return inner;
    }

    /// <summary>Each type of the assembly, also each nested type and each type that the compiler generates.</summary>
    private IEnumerable<TypeDefinition> AllTypes() => _module.GetTypes();

    private static TypeDefinition Outermost(TypeDefinition type)
    {
        while (type.DeclaringType is not null)
            type = type.DeclaringType;
        return type;
    }
}
