using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Firebreak;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Cutout;

internal sealed record TemplateAttributeParts
{
    public string? Template { get; }

    private readonly SyntaxList _syntaxes;

    internal SyntaxList Syntaxes => _syntaxes;

    public TemplateAttributeParts(string template, SyntaxList syntaxes)
    {
        Template = template;
        _syntaxes = syntaxes;
    }

    /// <summary>
    /// Lex and parse the template. A template that cannot be parsed becomes a
    /// located error instead of an exception that the compiler reports as AD0001.
    /// </summary>
    internal static Result<TemplateAttributeParts> Parse(
        string template,
        SyntaxNode origin,
        MethodDetails methodDetails,
        DiagnosticDescriptor descriptor
    )
    {
        var text = template ?? string.Empty;

        return FirebreakPipeline.Capture(
            () =>
            {
                var tokens = Lexer.Tokenize(text);
                var tokensWithWsSuppressed = Lexer.ApplyWhitespaceSuppression(tokens);
                var syntaxes = Parser.Parse(tokensWithWsSuppressed, text);
                return new TemplateAttributeParts(text, syntaxes);
            },
            origin,
            descriptor,
            ImmutableArray.Create(methodDetails.ClassName, methodDetails.Name ?? string.Empty)
        );
    }

    [ExcludeFromCodeCoverage]
    public bool Equals(TemplateAttributeParts? other)
    {
        if (other is null)
            return false;
        return ReferenceEquals(this, other)
            || string.Equals(Template, other.Template, StringComparison.Ordinal);
    }

    [ExcludeFromCodeCoverage]
    public override int GetHashCode()
    {
        return Template != null ? StringComparer.Ordinal.GetHashCode(Template) : 0;
    }
}
