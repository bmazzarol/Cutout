using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Cutout;

internal sealed record TemplateMethodDetails(
    string? Namespace,
    SyntaxList<UsingDirectiveSyntax> Usings,
    ClassDetails ClassDetails,
    MethodDetails MethodDetails,
    TemplateAttributeParts AttributeDetails
);

internal sealed record ClassDetails(string? Name, INamedTypeSymbol ClassSymbol);

internal sealed record MethodDetails(
    string? Name,
    MethodDeclarationSyntax MethodDeclaration,
    IMethodSymbol MethodSymbol
)
{
    internal string ClassName => MethodSymbol.ContainingType?.Name ?? string.Empty;

    // The template body writes into the receiver parameter under whatever
    // name the author gave it: the shape check guarantees a this parameter
    // is declared first, so the generated body can use the real name and a
    // receiver named e.g. sb does not collide with an unrelated local.
    internal string ReceiverName => MethodSymbol.Parameters[0].Name;
}
