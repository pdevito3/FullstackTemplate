using System.Diagnostics.CodeAnalysis;

[assembly: SuppressMessage("ApiDesign", "RS0030:Do not use banned APIs",
    Scope = "member",
    Target = "~M:Microsoft.AspNetCore.OpenApi.Generated.XmlCommentOperationTransformer.GetModelName(System.Reflection.ICustomAttributeProvider,System.String)",
    Justification = "OpenAPI transformer. ASP.NET Core reads the model name from attributes when it builds the document.")]
