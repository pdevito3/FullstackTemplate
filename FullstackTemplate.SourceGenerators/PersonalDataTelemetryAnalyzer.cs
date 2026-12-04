namespace FullstackTemplate.SourceGenerators;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PersonalDataTelemetryAnalyzer : DiagnosticAnalyzer
{
	internal static readonly DiagnosticDescriptor PersonalData = new(
		id: "FSTTEL006",
		title: "A span tag or a log property reads personal data or the text of a DTO",
		messageFormat: "The {0} '{1}' reads {2}, which {3}. Telemetry carries ids, names of operations, counts, and values from a fixed set. {4} See the privacy rule in docs/telemetry.md.",
		category: "Telemetry",
		defaultSeverity: DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private const string SensitiveReason = "is marked [Sensitive]";

	private const string HolderReason = "has members marked [Sensitive]";

	private const string DtoReason = "is text that the caller sent or that the API shows";

	private const string TagFix = """Tag the id of the entity in its place, for example Activity.Current?.SetTag("app.user_id", user.Id).""";

	private const string LogFix = """Log the id of the entity in its place, for example _logger.Here().Information("Updated user {UserId}", user.Id).""";

	private const string DtoFix = "Tag or log the id of the entity, or the value object of a fixed set, such as UserRole, after the handler parses the text.";

	public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [PersonalData];

	public override void Initialize(AnalysisContext context)
	{
		context.EnableConcurrentExecution();
		context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

		context.RegisterCompilationStartAction(static start =>
		{
			if (PrivacyTypes.From(start.Compilation) is { } types)
			{
				start.RegisterOperationAction(ctx => AnalyzeInvocation(ctx, types), OperationKind.Invocation);
				start.RegisterOperationAction(ctx => AnalyzeCreation(ctx, types), OperationKind.ObjectCreation);
			}
		});
	}

	private static void AnalyzeInvocation(OperationAnalysisContext ctx, PrivacyTypes types)
	{
		var call = (IInvocationOperation)ctx.Operation;
		var method = call.TargetMethod;
		var owner = method.ContainingType;

		if (types.IsTelemetry(owner) && Argument(call.Arguments, "tags") is { } tags)
		{
			foreach (var tuple in Unwrap(tags).DescendantsAndSelf().OfType<ITupleOperation>().Where(static t => t.Elements.Length == 2))
				Check(ctx, tuple.Elements[1], "tag value", TagFix, types);
		}
		else if (types.IsActivity(owner) && method.Name is "SetTag" or "AddTag" or "SetBaggage" or "AddBaggage")
			Check(ctx, Argument(call.Arguments, "value"), "tag value", TagFix, types);
		else if (types.IsTagCollection(owner) && method.Name == "Add")
			Check(ctx, Argument(call.Arguments, "value"), "tag value", TagFix, types);
		else if (types.IsLogger(owner) && method.Name == "ForContext")
			Check(ctx, Argument(call.Arguments, "value"), "log property", LogFix, types);
		else if (types.IsLogContext(owner) && method.Name == "PushProperty")
			Check(ctx, Argument(call.Arguments, "value"), "log property", LogFix, types);
		else if (types.IsLogger(owner) && types.HasTemplate(method))
		{
			foreach (var argument in call.Arguments.Where(static a => a.Parameter?.Name.StartsWith("propertyValue", System.StringComparison.Ordinal) == true))
			{
				if (argument.ArgumentKind == ArgumentKind.ParamArray && Unwrap(argument.Value) is IArrayCreationOperation { Initializer: { } values })
				{
					foreach (var element in values.ElementValues)
						Check(ctx, element, "log property", LogFix, types);
				}
				else
					Check(ctx, argument.Value, "log property", LogFix, types);
			}
		}
	}

	private static void AnalyzeCreation(OperationAnalysisContext ctx, PrivacyTypes types)
	{
		var creation = (IObjectCreationOperation)ctx.Operation;
		if (types.IsTagPair(creation.Type) && PassesToTelemetry(creation, types))
			Check(ctx, Argument(creation.Arguments, "value"), "tag value", TagFix, types);
	}

	private static void Check(OperationAnalysisContext ctx, IOperation? value, string kind, string fix, PrivacyTypes types)
	{
		if (value is null || IsCountOrFlag(Unwrap(value).Type))
			return;

		var whole = ElementType(Unwrap(value).Type);
		if (AsDto(whole) is { } dto)
		{
			Report(ctx, value, kind, dto.Name, DtoReason, DtoFix);
			return;
		}

		if (whole is not null && types.HoldsSensitive(whole))
		{
			Report(ctx, value, kind, whole.Name, HolderReason, fix);
			return;
		}

		foreach (var (reference, member) in MembersRead(value))
		{
			if (!CarriesWhole(reference, value, types))
				continue;

			if (types.IsSensitive(member))
			{
				Report(ctx, value, kind, Name(member), SensitiveReason, fix);
				return;
			}

			if (IsDtoText(member))
			{
				Report(ctx, value, kind, Name(member), DtoReason, DtoFix);
				return;
			}
		}
	}

	private static IEnumerable<(IMemberReferenceOperation Reference, ISymbol Member)> MembersRead(IOperation value)
		=> value.DescendantsAndSelf()
			.OfType<IMemberReferenceOperation>()
			.Where(static reference => reference is IPropertyReferenceOperation or IFieldReferenceOperation)
			.Select(static reference => (reference, reference.Member));

	private static bool CarriesWhole(IOperation reference, IOperation value, PrivacyTypes types)
	{
		var current = reference;
		while (true)
		{
			var parent = current.Parent;
			while (current != value && parent is IConversionOperation)
			{
				current = parent;
				parent = parent.Parent;
			}

			if (current == value)
				return true;

			switch (parent)
			{
				case IMemberReferenceOperation part when part.Instance == current && part is IPropertyReferenceOperation or IFieldReferenceOperation:
					if (part.Member.Name != "Value" && !IsSensitiveComplexValue(current, types))
						return false;
					current = part;
					break;
				case IBinaryOperation binary when IsTest(binary.OperatorKind):
				case IIsPatternOperation or IIsTypeOperation:
				case IConditionalOperation conditional when conditional.Condition == current:
					return false;
				case IBinaryOperation or IConditionalOperation:
					current = parent;
					break;
				case IInvocationOperation call when call.Instance == current:
					return current.Type?.SpecialType == SpecialType.System_String || call.TargetMethod.Name == "ToString";
				case IArgumentOperation { Parent: { } target } when target is IInvocationOperation or IObjectCreationOperation:
					return target.Type?.SpecialType == SpecialType.System_String;
				default:
					return true;
			}
		}
	}

	private static bool IsTest(BinaryOperatorKind kind)
		=> kind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals or BinaryOperatorKind.ObjectValueEquals
			or BinaryOperatorKind.ObjectValueNotEquals or BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual
			or BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual or BinaryOperatorKind.ConditionalAnd
			or BinaryOperatorKind.ConditionalOr;

	private static ITypeSymbol? ElementType(ITypeSymbol? type)
		=> type switch
		{
			IArrayTypeSymbol array => array.ElementType,
			INamedTypeSymbol { SpecialType: SpecialType.None, IsGenericType: true } named
				when named.AllInterfaces.Append(named).Any(static i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)
				=> named.AllInterfaces.Append(named).First(static i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T).TypeArguments[0],
			_ => type,
		};

	private static bool PassesToTelemetry(IOperation pair, PrivacyTypes types)
		=> Ancestors(pair).OfType<IArgumentOperation>().Any(argument => argument.Parameter?.ContainingSymbol.ContainingType is { } owner
			&& (types.IsTelemetry(owner) || owner.ContainingNamespace.ToDisplayString().StartsWith("System.Diagnostics", System.StringComparison.Ordinal)));

	private static IEnumerable<IOperation> Ancestors(IOperation operation)
	{
		for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
			yield return parent;
	}

	private static bool IsSensitiveComplexValue(IOperation operation, PrivacyTypes types)
		=> Unwrap(operation) is IMemberReferenceOperation { Type.SpecialType: SpecialType.None } complex && types.IsSensitive(complex.Member);

	private static INamedTypeSymbol? AsDto(ITypeSymbol? type)
		=> type is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } named && named.Name.EndsWith("Dto", System.StringComparison.Ordinal)
			? named
			: null;

	private static bool IsDtoText(ISymbol member)
		=> AsDto(member.ContainingType) is not null
			&& !IsId(member)
			&& member switch
			{
				IPropertySymbol property => property.Type.SpecialType == SpecialType.System_String,
				IFieldSymbol field => field.Type.SpecialType == SpecialType.System_String,
				_ => false,
			};

	private static bool IsId(ISymbol member) => member.Name.EndsWith("Id", System.StringComparison.Ordinal);

	private static bool IsCountOrFlag(ITypeSymbol? type)
		=> type is not null
			&& (type.SpecialType is >= SpecialType.System_Boolean and <= SpecialType.System_Double || type.TypeKind == TypeKind.Enum);

	private static IOperation Unwrap(IOperation operation)
	{
		while (operation is IConversionOperation conversion)
			operation = conversion.Operand;
		return operation;
	}

	private static IOperation? Argument(ImmutableArray<IArgumentOperation> arguments, string parameter)
		=> arguments.FirstOrDefault(a => a.Parameter?.Name == parameter)?.Value;

	private static string Name(ISymbol member) => $"{member.ContainingType.Name}.{member.Name}";

	private static void Report(OperationAnalysisContext ctx, IOperation value, string kind, string read, string reason, string fix)
		=> ctx.ReportDiagnostic(Diagnostic.Create(
			PersonalData, value.Syntax.GetLocation(), kind, value.Syntax.ToString(), read, reason, fix));

	private sealed class PrivacyTypes(Compilation compilation, INamedTypeSymbol sensitive)
	{
		private readonly INamedTypeSymbol? telemetry = compilation.GetTypeByMetadataName("FullstackTemplate.Server.Resources.Telemetry");
		private readonly INamedTypeSymbol? activity = compilation.GetTypeByMetadataName("System.Diagnostics.Activity");
		private readonly INamedTypeSymbol? tagList = compilation.GetTypeByMetadataName("System.Diagnostics.TagList");
		private readonly INamedTypeSymbol? activityTagsCollection = compilation.GetTypeByMetadataName("System.Diagnostics.ActivityTagsCollection");
		private readonly INamedTypeSymbol? keyValuePair = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
		private readonly INamedTypeSymbol? logger = compilation.GetTypeByMetadataName("Serilog.ILogger");
		private readonly INamedTypeSymbol? log = compilation.GetTypeByMetadataName("Serilog.Log");
		private readonly INamedTypeSymbol? logContext = compilation.GetTypeByMetadataName("Serilog.Context.LogContext");
		private readonly INamedTypeSymbol? templateFormatMethod = compilation.GetTypeByMetadataName("Serilog.Core.MessageTemplateFormatMethodAttribute");

		public static PrivacyTypes? From(Compilation compilation)
			=> compilation.GetTypeByMetadataName("FullstackTemplate.Server.Domain.SensitiveAttribute") is { } sensitive
				? new PrivacyTypes(compilation, sensitive)
				: null;

		public bool IsTelemetry(INamedTypeSymbol? type) => Is(type, telemetry);
		public bool IsActivity(INamedTypeSymbol? type) => Is(type, activity);
		public bool IsTagCollection(INamedTypeSymbol? type) => Is(type, tagList) || Is(type, activityTagsCollection);

		public bool IsTagPair(ITypeSymbol? type)
			=> type is INamedTypeSymbol pair
				&& Is(pair.OriginalDefinition, keyValuePair)
				&& pair.TypeArguments[0].SpecialType == SpecialType.System_String
				&& pair.TypeArguments[1].SpecialType == SpecialType.System_Object;

		public bool IsLogger(INamedTypeSymbol? type)
			=> type is not null && (Is(type, log) || Is(type, logger) || type.AllInterfaces.Any(i => Is(i, logger)));

		public bool IsLogContext(INamedTypeSymbol? type) => Is(type, logContext);

		public bool HasTemplate(IMethodSymbol method)
			=> method.GetAttributes().Any(a => Is(a.AttributeClass, templateFormatMethod));

		public bool HoldsSensitive(ITypeSymbol type)
		{
			for (var current = type; current is not null; current = current.BaseType)
			{
				if (current.GetMembers().Any(member => member is IPropertySymbol or IFieldSymbol && IsSensitive(member)))
					return true;
			}

			return false;
		}

		public bool IsSensitive(ISymbol member)
			=> member.GetAttributes().Any(a => Is(a.AttributeClass, sensitive));

		private static bool Is(INamedTypeSymbol? type, INamedTypeSymbol? expected)
			=> expected is not null && SymbolEqualityComparer.Default.Equals(type, expected);
	}
}
