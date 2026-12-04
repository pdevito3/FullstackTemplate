internal static partial class Templates
{
    private static string HttpHeader(Spec s, params string[] usings) => $$"""
        namespace {{s.Names.Ns}}.Features;

        {{string.Join("\n", usings.Select(u => $"using {u};"))}}
        """;

    public static string AddHttp(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{HttpHeader(s, "Dtos", "MediatR", "Microsoft.AspNetCore.Http.HttpResults", "Resources.Entrypoints.Http")}}

            public sealed class Add{{n.Entity}}Endpoint : IEndpoint
            {
                public void Map(IEndpointRouteBuilder versionedGroup) => versionedGroup
                    .MapPost("/{{n.KebabPlural}}", Handle)
                    .WithName("Add{{n.Entity}}")
                    .WithTags("{{n.Plural}}")
                    .MapToApiVersion(ApiVersions.V1)
                    .RequireAuthorization()
                    .ProducesValidationProblem()
                    .ProducesProblem(StatusCodes.Status403Forbidden)
                    .ProducesProblem(StatusCodes.Status404NotFound)
                    .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

                /// <summary>
                /// Adds {{n.A}} {{n.Words}} to the tenant of the caller.
                /// </summary>
                public static async Task<CreatedAtRoute<{{n.Entity}}Dto>> Handle(
                    {{n.Entity}}ForCreationDto dto,
                    IMediator mediator,
                    CancellationToken cancellationToken)
                {
                    var result = await mediator.Send(new Add{{n.Entity}}.Command(dto), cancellationToken);
                    return TypedResults.CreatedAtRoute(result, "Get{{n.Entity}}", new { id = result.Id });
                }
            }
            """;
    }

    public static string GetHttp(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{HttpHeader(s, "Dtos", "MediatR", "Microsoft.AspNetCore.Http.HttpResults", "Resources.Entrypoints.Http")}}

            public sealed class Get{{n.Entity}}Endpoint : IEndpoint
            {
                public void Map(IEndpointRouteBuilder versionedGroup) => versionedGroup
                    .MapGet("/{{n.KebabPlural}}/{id}", Handle)
                    .WithName("Get{{n.Entity}}")
                    .WithTags("{{n.Plural}}")
                    .MapToApiVersion(ApiVersions.V1)
                    .RequireAuthorization()
                    .ProducesProblem(StatusCodes.Status404NotFound);

                /// <summary>
                /// Gets one {{n.Words}} by ID.
                /// </summary>
                public static async Task<Ok<{{n.Entity}}Dto>> Handle(string id, IMediator mediator, CancellationToken cancellationToken)
                {
                    var result = await mediator.Send(new Get{{n.Entity}}.Query(id), cancellationToken);
                    return TypedResults.Ok(result);
                }
            }
            """;
    }

    public static string ListHttp(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{HttpHeader(s, "System.ComponentModel.DataAnnotations", "Dtos", "MediatR", "Microsoft.AspNetCore.Http.HttpResults", "Resources", "Resources.Entrypoints.Http")}}

            public sealed class Get{{n.Entity}}ListEndpoint : IEndpoint
            {
                public void Map(IEndpointRouteBuilder versionedGroup) => versionedGroup
                    .MapGet("/{{n.KebabPlural}}", Handle)
                    .WithName("Get{{n.Entity}}List")
                    .WithTags("{{n.Plural}}")
                    .MapToApiVersion(ApiVersions.V1)
                    .RequireAuthorization()
                    .ProducesValidationProblem();

                /// <summary>
                /// Gets a page of {{n.WordsPlural}}.
                /// </summary>
                public static async Task<Ok<PagedList<{{n.Entity}}Dto>>> Handle(
                    [MaxLength(CustomQueryKitConfiguration.FilterMaxLength)] string? filters,
                    string? sortOrder,
                    [Range(1, BasePaginationParameters.MaxPageNumber)] int? pageNumber,
                    [Range(1, int.MaxValue)] int? pageSize,
                    IMediator mediator,
                    CancellationToken cancellationToken)
                {
                    var parameters = {{n.Entity}}ParametersDto.From(pageNumber, pageSize, filters, sortOrder);

                    var result = await mediator.Send(new Get{{n.Entity}}List.Query(parameters), cancellationToken);
                    return TypedResults.Ok(result);
                }
            }
            """;
    }

    public static string UpdateHttp(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{HttpHeader(s, "Dtos", "MediatR", "Microsoft.AspNetCore.Http.HttpResults", "Resources.Entrypoints.Http")}}

            public sealed class Update{{n.Entity}}Endpoint : IEndpoint
            {
                public void Map(IEndpointRouteBuilder versionedGroup) => versionedGroup
                    .MapPut("/{{n.KebabPlural}}/{id}", Handle)
                    .WithName("Update{{n.Entity}}")
                    .WithTags("{{n.Plural}}")
                    .MapToApiVersion(ApiVersions.V1)
                    .RequireAuthorization()
                    .ProducesProblem(StatusCodes.Status403Forbidden)
                    .ProducesProblem(StatusCodes.Status404NotFound)
                    .ProducesValidationProblem()
                    .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
                    .ProducesValidationProblem(StatusCodes.Status409Conflict);

                /// <summary>
                /// Updates {{n.A}} {{n.Words}}.
                /// </summary>
                public static async Task<Ok<{{n.Entity}}Dto>> Handle(
                    string id,
                    {{n.Entity}}ForUpdateDto dto,
                    IMediator mediator,
                    CancellationToken cancellationToken)
                {
                    var result = await mediator.Send(new Update{{n.Entity}}.Command(id, dto), cancellationToken);
                    return TypedResults.Ok(result);
                }
            }
            """;
    }

    public static string DeleteHttp(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{HttpHeader(s, "MediatR", "Microsoft.AspNetCore.Http.HttpResults", "Resources.Entrypoints.Http")}}

            public sealed class Delete{{n.Entity}}Endpoint : IEndpoint
            {
                public void Map(IEndpointRouteBuilder versionedGroup) => versionedGroup
                    .MapDelete("/{{n.KebabPlural}}/{id}", Handle)
                    .WithName("Delete{{n.Entity}}")
                    .WithTags("{{n.Plural}}")
                    .MapToApiVersion(ApiVersions.V1)
                    .RequireAuthorization()
                    .ProducesProblem(StatusCodes.Status403Forbidden)
                    .ProducesProblem(StatusCodes.Status404NotFound)
                    .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
                    .ProducesValidationProblem(StatusCodes.Status409Conflict);

                /// <summary>
                /// Deletes {{n.A}} {{n.Words}}.
                /// </summary>
                public static async Task<NoContent> Handle(string id, IMediator mediator, CancellationToken cancellationToken)
                {
                    await mediator.Send(new Delete{{n.Entity}}.Command(id), cancellationToken);
                    return TypedResults.NoContent();
                }
            }
            """;
    }

    private static string McpHeader(Spec s, string feature, params string[] usings) => $$"""
        namespace {{s.Names.Ns}}.Features;

        {{string.Join("\n", usings.Select(u => $"using {u};"))}}

        /// <summary>
        /// The MCP tool of <see cref="{{feature}}"/>. The SDK resolves <see cref="IMediator"/> from the request services,
        /// so it is not in the input schema. <c>McpDomainErrors</c> maps the domain exceptions to tool errors.
        /// </summary>
        """;

    private static string ToolParameter(Spec s, Field f)
    {
        var description = $"""[Description({Literal(Texts.ToolParameter(s, f))})]""";
        return f.Optional ? $"{description} string? {f.Camel} = null," : $"{description} {f.Type} {f.Camel},";
    }

    private static List<string> ToolParameters(Spec s, bool forUpdate)
    {
        var fields = forUpdate ? s.Updatable.ToList() : s.Fields.ToList();
        var lines = new List<string> { "IMediator mediator," };
        if (forUpdate)
            lines.Add($"""[Description("The {s.Names.Words} ID, for example {s.Names.Prefix}_0199f0c1a2b37c4d8e9f0a1b2c3d4e5f.")] string id,""");
        lines.AddRange(fields.Where(f => !f.Optional).Select(f => ToolParameter(s, f)));
        if (forUpdate)
            lines.Add($"""[Description("The version of the {s.Names.Words} that get_{s.Names.Snake} gave. If the {s.Names.Words} changed after that, the tool gives the aborted error.")] uint version,""");
        lines.Add("CancellationToken cancellationToken,");
        lines.AddRange(fields.Where(f => f.Optional).Select(f => ToolParameter(s, f)));
        lines[^1] = lines[^1].TrimEnd(',');
        return lines;
    }

    private static string ToolDto(Spec s, string dto, bool forUpdate)
    {
        var values = (forUpdate ? s.Updatable : s.Fields).Select(f => $"{f.Name} = {f.Camel},").ToList();
        if (forUpdate)
            values.Add("Version = version,");
        return $$"""
            new {{dto}}
            {
            {{Block(values, 4)}}
            }
            """;
    }

    public static string AddMcp(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{McpHeader(s, $"Add{n.Entity}", "System.ComponentModel", "Domain.Users", "Dtos", "MediatR", "ModelContextProtocol.Server", "Resources.Entrypoints.Mcp")}}
            [McpServerToolType]
            public static class Add{{n.Entity}}Tool
            {
                [McpServerTool(Name = "add_{{n.Snake}}", Destructive = false, OpenWorld = false, UseStructuredContent = true)]
                [ToolAccess(Permission.Names.{{n.Permission}})]
                [Description({{Literal(Texts.AddTool(s))}})]
                public static Task<{{n.Entity}}Dto> Handle(
            {{Block(ToolParameters(s, forUpdate: false), 8)}})
                    => mediator.Send(new Add{{n.Entity}}.Command(
            {{Block([ToolDto(s, $"{n.Entity}ForCreationDto", forUpdate: false)], 12)}}),
                        cancellationToken);
            }
            """;
    }

    public static string GetMcp(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{McpHeader(s, $"Get{n.Entity}", "System.ComponentModel", "Dtos", "MediatR", "ModelContextProtocol.Server", "Resources.Entrypoints.Mcp")}}
            [McpServerToolType]
            public static class Get{{n.Entity}}Tool
            {
                [McpServerTool(Name = "get_{{n.Snake}}", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
                [ToolAccess(ToolAccessKind.Read)]
                [Description({{Literal(Texts.GetTool(s))}})]
                public static Task<{{n.Entity}}Dto> Handle(
                    IMediator mediator,
                    [Description("The {{n.Words}} ID, for example {{n.Prefix}}_0199f0c1a2b37c4d8e9f0a1b2c3d4e5f.")] string id,
                    CancellationToken cancellationToken)
                    => mediator.Send(new Get{{n.Entity}}.Query(id), cancellationToken);
            }
            """;
    }

    public static string ListMcp(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{McpHeader(s, $"Get{n.Entity}List", "System.ComponentModel", "Dtos", "MediatR", "ModelContextProtocol.Server", "Resources.Entrypoints.Mcp")}}
            [McpServerToolType]
            public static class Get{{n.Entity}}ListTool
            {
                [McpServerTool(Name = "list_{{n.SnakePlural}}", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
                [ToolAccess(ToolAccessKind.Read)]
                [Description({{Literal(Texts.ListTool(s))}})]
                public static async Task<McpPage<{{n.Entity}}Dto>> Handle(
                    IMediator mediator,
                    CancellationToken cancellationToken,
                    [Description("The page number. The first page is 1. Leave it out for the first page.")] int? pageNumber = null,
                    [Description("The number of {{n.WordsPlural}} on a page, at least 1. Leave it out for the default size. A value more than the maximum gives the maximum. The result gives the size that was used.")] int? pageSize = null,
                    [Description({{Literal(Texts.Filters(s))}})] string? filters = null,
                    [Description("A QueryKit sort order, for example: -{{s.Title.Json}}")] string? sortOrder = null)
                {
                    var parameters = {{n.Entity}}ParametersDto.From(pageNumber, pageSize, filters, sortOrder);
                    var result = await mediator.Send(new Get{{n.Entity}}List.Query(parameters), cancellationToken);
                    return McpPage.From(result);
                }
            }
            """;
    }

    public static string UpdateMcp(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{McpHeader(s, $"Update{n.Entity}", "System.ComponentModel", "Domain.Users", "Dtos", "MediatR", "ModelContextProtocol.Server", "Resources.Entrypoints.Mcp")}}
            [McpServerToolType]
            public static class Update{{n.Entity}}Tool
            {
                // An update overwrites the values, so the tool is not additive: the MCP spec says destructive.
                [McpServerTool(Name = "update_{{n.Snake}}", Destructive = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
                [ToolAccess(Permission.Names.{{n.Permission}})]
                [Description({{Literal(Texts.UpdateTool(s))}})]
                public static Task<{{n.Entity}}Dto> Handle(
            {{Block(ToolParameters(s, forUpdate: true), 8)}})
                    => mediator.Send(new Update{{n.Entity}}.Command(id,
            {{Block([ToolDto(s, $"{n.Entity}ForUpdateDto", forUpdate: true)], 12)}}),
                        cancellationToken);
            }
            """;
    }

    private static string ProtoType(Field f) => f.Kind switch
    {
        Kind.Text => f.Optional ? "optional string" : "string",
        Kind.ParentId => "string",
        Kind.Int => "int32",
        Kind.Bool => "bool",
        Kind.Instant => "google.protobuf.Timestamp",
        _ => throw new FeatureException("Protobuf has no date type."),
    };

    private static IEnumerable<string> ProtoFields(IEnumerable<Field> fields, int first)
        => fields.Select((f, i) => $"{ProtoType(f)} {f.Snake} = {first + i};");

    public static string Proto(Spec s)
    {
        var n = s.Names;
        var import = s.Fields.Any(f => f.Kind == Kind.Instant) ? """

            import "google/protobuf/timestamp.proto";

            """ : "";
        return $$"""
            syntax = "proto3";

            // The package and the C# namespace carry the version, the same as the /api/v1 segment of the HTTP API.
            package {{n.GrpcPackage}};
            {{import}}
            option csharp_namespace = "{{n.Ns}}.Grpc.V1";

            // The {{n.WordsPlural}} of the tenant of the caller. Each call needs a JWT bearer token in the authorization metadata,
            // and it sees the same tenant scope as the HTTP API.
            service {{n.GrpcService}} {
              // Gets one {{n.Words}}. NOT_FOUND when the caller cannot see {{n.A}} {{n.Words}} with the ID.
              rpc Get{{n.Entity}}(Get{{n.Entity}}Request) returns (Get{{n.Entity}}Response);

              // Gets one page of {{n.WordsPlural}}. INVALID_ARGUMENT for a bad filter, sort order, or page.
              rpc List{{n.Plural}}(List{{n.Plural}}Request) returns (List{{n.Plural}}Response);

              // Adds {{n.A}} {{n.Words}}. PERMISSION_DENIED without the {{n.PermissionName}} permission.
              rpc Add{{n.Entity}}(Add{{n.Entity}}Request) returns (Add{{n.Entity}}Response);

              // Updates {{n.A}} {{n.Words}}. ABORTED when the version is stale.
              rpc Update{{n.Entity}}(Update{{n.Entity}}Request) returns (Update{{n.Entity}}Response);

              // Deletes {{n.A}} {{n.Words}}. NOT_FOUND when the caller cannot see {{n.A}} {{n.Words}} with the ID.
              rpc Delete{{n.Entity}}(Delete{{n.Entity}}Request) returns (Delete{{n.Entity}}Response);
            }

            message {{n.Entity}} {
              string id = 1;
            {{Block(ProtoFields(s.Fields, 2), 2)}}
              uint32 version = {{s.Fields.Count + 2}};
            }

            message Get{{n.Entity}}Request {
              string id = 1;
            }

            message Get{{n.Entity}}Response {
              {{n.Entity}} {{n.Snake}} = 1;
            }

            // Each field is optional. An unset field uses the default of the HTTP API.
            message List{{n.Plural}}Request {
              optional int32 page_number = 1;
              optional int32 page_size = 2;
              optional string filters = 3;
              optional string sort_order = 4;
            }

            message List{{n.Plural}}Response {
              repeated {{n.Entity}} {{n.SnakePlural}} = 1;
              Pagination pagination = 2;
            }

            // The same data as the X-Pagination header of the HTTP API.
            message Pagination {
              int32 page_number = 1;
              int32 page_size = 2;
              int32 current_page_size = 3;
              int32 total_count = 4;
              int32 total_pages = 5;
              bool has_previous = 6;
              bool has_next = 7;
            }

            message Add{{n.Entity}}Request {
            {{Block(ProtoFields(s.Fields, 1), 2)}}
            }

            message Add{{n.Entity}}Response {
              {{n.Entity}} {{n.Snake}} = 1;
            }

            message Update{{n.Entity}}Request {
              string id = 1;
            {{Block(ProtoFields(s.Updatable, 2), 2)}}
              uint32 version = {{s.Updatable.Count() + 2}};
            }

            message Update{{n.Entity}}Response {
              {{n.Entity}} {{n.Snake}} = 1;
            }

            message Delete{{n.Entity}}Request {
              string id = 1;
            }

            message Delete{{n.Entity}}Response {}
            """;
    }

    public static string GrpcService(Spec s) => $$"""
        namespace {{s.Names.Ns}}.Grpc.V1;

        using MediatR;
        using Microsoft.AspNetCore.Authorization;

        /// <summary>
        /// The gRPC v1 adapter of the {{s.Names.Words}} features. Each RPC is a partial method in the folder of its feature.
        /// <c>DomainErrorInterceptor</c> maps the domain exceptions to gRPC status codes.
        /// </summary>
        [Authorize]
        public sealed partial class {{s.Names.Plural}}GrpcService(IMediator mediator) : {{s.Names.GrpcService}}.{{s.Names.GrpcService}}Base;
        """;

    private static bool HasInstant(Spec s) => s.Fields.Any(f => f.Kind == Kind.Instant);

    public static string GrpcMappings(Spec s)
    {
        var n = s.Names;
        var values = s.Fields.Where(f => !f.Optional).Select(f => f.Kind == Kind.Instant
            ? $"{f.Name} = Timestamp.FromDateTimeOffset(dto.{f.Name}),"
            : $"{f.Name} = dto.{f.Name},");
        var optional = s.Fields.Where(f => f.Optional).Select(f => $"""
            if (dto.{f.Name} is not null)
                message.{f.Name} = dto.{f.Name};
            """);
        var usings = HasInstant(s) ? """
            using Dtos;
            using global::Google.Protobuf.WellKnownTypes;
            using Resources;
            """ : """
            using Dtos;
            using Resources;
            """;
        return $$"""
            namespace {{n.Ns}}.Grpc.V1;

            {{usings}}

            /// <summary>Maps the {{n.Words}} DTOs to the gRPC v1 messages. More than one RPC uses each map.</summary>
            public static class {{n.Entity}}GrpcMappings
            {
                public static {{n.Entity}} ToMessage(this {{n.Entity}}Dto dto)
                {
                    var message = new {{n.Entity}}
                    {
                        Id = dto.Id,
            {{Block(values, 12)}}
                        Version = dto.Version,
                    };
            {{Block(optional, 8)}}
                    return message;
                }

                public static Pagination ToPaginationMessage(this IPagedList pagedList) => new()
                {
                    PageNumber = pagedList.PageNumber,
                    PageSize = pagedList.PageSize,
                    CurrentPageSize = pagedList.CurrentPageSize,
                    TotalCount = pagedList.TotalCount,
                    TotalPages = pagedList.TotalPages,
                    HasPrevious = pagedList.HasPrevious,
                    HasNext = pagedList.HasNext,
                };
            }
            """.Replace("""


                        return message;
                """, """

                        return message;
                """);
    }

    private static IEnumerable<string> FromRequest(IEnumerable<Field> fields) => fields.Select(f => f.Kind switch
    {
        Kind.Text when f.Optional => $"{f.Name} = request.Has{f.Name} ? request.{f.Name} : null,",
        Kind.Instant => $"{f.Name} = request.{f.Name}?.ToDateTimeOffset() ?? default,",
        _ => $"{f.Name} = request.{f.Name},",
    });

    private static string GrpcHeader(Spec s, bool dtos) => $$"""
        namespace {{s.Names.Ns}}.Grpc.V1;

        // "Grpc" alone would bind to the Grpc segment of this namespace, so the gRPC library needs the global alias.
        using global::Grpc.Core;
        {{(dtos ? "using Dtos;\n" : "")}}using Features;
        """;

    public static string AddGrpc(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{GrpcHeader(s, dtos: true)}}

            public sealed partial class {{n.Plural}}GrpcService
            {
                public override async Task<Add{{n.Entity}}Response> Add{{n.Entity}}(Add{{n.Entity}}Request request, ServerCallContext context)
                {
                    var dto = new {{n.Entity}}ForCreationDto
                    {
            {{Block(FromRequest(s.Fields), 12)}}
                    };
                    var result = await mediator.Send(new Add{{n.Entity}}.Command(dto), context.CancellationToken);
                    return new Add{{n.Entity}}Response { {{n.Entity}} = result.ToMessage() };
                }
            }
            """;
    }

    public static string GetGrpc(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{GrpcHeader(s, dtos: false)}}

            public sealed partial class {{n.Plural}}GrpcService
            {
                public override async Task<Get{{n.Entity}}Response> Get{{n.Entity}}(Get{{n.Entity}}Request request, ServerCallContext context)
                {
                    var result = await mediator.Send(new Get{{n.Entity}}.Query(request.Id), context.CancellationToken);
                    return new Get{{n.Entity}}Response { {{n.Entity}} = result.ToMessage() };
                }
            }
            """;
    }

    public static string ListGrpc(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{GrpcHeader(s, dtos: true)}}

            public sealed partial class {{n.Plural}}GrpcService
            {
                public override async Task<List{{n.Plural}}Response> List{{n.Plural}}(List{{n.Plural}}Request request, ServerCallContext context)
                {
                    var parameters = {{n.Entity}}ParametersDto.From(
                        request.HasPageNumber ? request.PageNumber : null,
                        request.HasPageSize ? request.PageSize : null,
                        request.HasFilters ? request.Filters : null,
                        request.HasSortOrder ? request.SortOrder : null);

                    var result = await mediator.Send(new Get{{n.Entity}}List.Query(parameters), context.CancellationToken);

                    var response = new List{{n.Plural}}Response { Pagination = result.ToPaginationMessage() };
                    response.{{n.Plural}}.AddRange(result.Select(x => x.ToMessage()));
                    return response;
                }
            }
            """;
    }

    public static string UpdateGrpc(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{GrpcHeader(s, dtos: true)}}

            public sealed partial class {{n.Plural}}GrpcService
            {
                public override async Task<Update{{n.Entity}}Response> Update{{n.Entity}}(Update{{n.Entity}}Request request, ServerCallContext context)
                {
                    var dto = new {{n.Entity}}ForUpdateDto
                    {
            {{Block(FromRequest(s.Updatable), 12)}}
                        Version = request.Version,
                    };
                    var result = await mediator.Send(new Update{{n.Entity}}.Command(request.Id, dto), context.CancellationToken);
                    return new Update{{n.Entity}}Response { {{n.Entity}} = result.ToMessage() };
                }
            }
            """;
    }

    public static string DeleteGrpc(Spec s)
    {
        var n = s.Names;
        return $$"""
            {{GrpcHeader(s, dtos: false)}}

            public sealed partial class {{n.Plural}}GrpcService
            {
                public override async Task<Delete{{n.Entity}}Response> Delete{{n.Entity}}(Delete{{n.Entity}}Request request, ServerCallContext context)
                {
                    await mediator.Send(new Delete{{n.Entity}}.Command(request.Id), context.CancellationToken);
                    return new Delete{{n.Entity}}Response();
                }
            }
            """;
    }
}
