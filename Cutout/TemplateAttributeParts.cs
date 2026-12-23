using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Cutout.Exceptions;
using Firebreak;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Cutout;

internal sealed record TemplateAttributeParts
{
    public string? Template { get; }

    private readonly SyntaxList _syntaxes;

    internal SyntaxList Syntaxes => _syntaxes;

    /// <summary>
    /// The node a failure inside this template is reported against when the
    /// template has no file of its own to point into. For an inline template
    /// that is the attribute argument; for a file backed one it is the method
    /// declaration, and failures are located in the file instead.
    /// </summary>
    internal SyntaxNode Origin { get; }

    internal TemplateAttributeParts(string template, SyntaxList syntaxes, SyntaxNode origin)
    {
        Template = template;
        _syntaxes = syntaxes;
        Origin = origin;
    }

    /// <summary>
    /// Lex and parse the template. A template that cannot be parsed becomes a
    /// located error instead of an exception that the compiler reports as AD0001.
    /// </summary>
    internal static Result<TemplateAttributeParts> Parse(
        string template,
        SyntaxNode origin,
        MethodDetails methodDetails,
        DiagnosticDescriptor descriptor,
        string? path = null,
        SourceText? content = null
    )
    {
        var text = template ?? string.Empty;
        var messageArgs = ImmutableArray.Create(
            methodDetails.ClassName,
            methodDetails.Name ?? string.Empty
        );

        return FirebreakPipeline.Capture(
            () =>
            {
                try
                {
                    var tokens = Lexer.Tokenize(text);
                    var tokensWithWsSuppressed = Lexer.ApplyWhitespaceSuppression(tokens);
                    var syntaxes = Parser.Parse(tokensWithWsSuppressed, text);
                    return new TemplateAttributeParts(text, syntaxes, origin);
                }
                catch (ParseException ex) when (path is not null && content is not null)
                {
                    // a template in an additional file has no syntax tree, so the
                    // squiggle goes on the token the parser stumbled on
                    throw new LocatedFailureException(
                        descriptor.FailFile(
                            ex.Message,
                            path,
                            content,
                            FailureSpan(ex.Token, content),
                            messageArgs.Add(ex.Message)
                        )
                    );
                }
            },
            origin,
            descriptor,
            messageArgs
        );
    }

    private static TextSpan FailureSpan(Token token, SourceText content)
    {
        if (token.Type is TokenType.Eof || token.Start.Offset < 0)
        {
            var last = Math.Max(content.Length - 1, 0);
            return new TextSpan(last, 1);
        }

        return new TextSpan(
            token.Start.Offset,
            Math.Max(token.End.Offset - token.Start.Offset + 1, 1)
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
