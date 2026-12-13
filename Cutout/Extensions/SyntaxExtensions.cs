using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Cutout;

internal static class SyntaxExtensions
{
    public static SyntaxList<UsingDirectiveSyntax> TryGetUsings(this SyntaxNode node)
    {
        var result = SyntaxFactory.List<UsingDirectiveSyntax>();
        return node.Ancestors(ascendOutOfTrivia: false)
            .Aggregate(
                result,
                static (current, ancestor) =>
                    ancestor switch
                    {
                        NamespaceDeclarationSyntax syntax => current.AddRange(syntax.Usings),
                        CompilationUnitSyntax syntax => current.AddRange(syntax.Usings),
                        _ => current,
                    }
            );
    }
}
