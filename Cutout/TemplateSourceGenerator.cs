using System.CodeDom.Compiler;
using System.Collections.Immutable;
using System.Text;
using Firebreak;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Pasted;
using SF = Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Cutout;

/// <summary>
/// Source generator for Cutout templates
/// </summary>
#pragma warning disable RS1038
[Generator]
#pragma warning restore RS1038
public sealed partial class TemplateSourceGenerator : IIncrementalGenerator
{
    private const string DiagnosticCategory = "Cutout";

    /// <summary>
    /// The template could not be lexed or parsed.
    /// </summary>
    private static readonly DiagnosticDescriptor TemplateParseFailure = new DiagnosticDescriptor(
        "CUTOUT001",
        "Template parsing error",
        "Failed to parse the template for {0}.{1}: {2}",
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// The template attribute is missing, has no argument, or the argument is
    /// not a compile time constant.
    /// </summary>
    private static readonly DiagnosticDescriptor TemplateAttributeFailure =
        new DiagnosticDescriptor(
            "CUTOUT002",
            "Template attribute error",
            "The template attribute is not usable: {0}",
            DiagnosticCategory,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

    /// <summary>
    /// The declared symbol of a template method could not be resolved.
    /// </summary>
    private static readonly DiagnosticDescriptor MethodResolutionFailure = new DiagnosticDescriptor(
        "CUTOUT003",
        "Template method resolution error",
        "Could not resolve the method behind the template attribute",
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// A stage of the generator threw something it should not have.
    /// </summary>
    private static readonly DiagnosticDescriptor GeneratorFailure = new DiagnosticDescriptor(
        "CUTOUT004",
        "Generator failure",
        "The Cutout generator failed while rendering {0}.{1}: {2}",
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// An additional file sets <c>template_method</c> to a method that is not
    /// decorated with <c>FileTemplateAttribute</c>.
    /// </summary>
    private static readonly DiagnosticDescriptor TemplateConfigFailure = new DiagnosticDescriptor(
        "CUTOUT005",
        "Template configuration error",
        "{0}",
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// A method decorated with <c>FileTemplateAttribute</c> has no additional
    /// file configured to supply its template.
    /// </summary>
    private static readonly DiagnosticDescriptor MissingTemplateFile = new DiagnosticDescriptor(
        "CUTOUT006",
        "Missing template file",
        "{0}",
        DiagnosticCategory,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(ctx =>
        {
            ctx.AddSource("TemplateAttribute.g", EmbeddedFiles.TemplateAttribute_Source);
            ctx.AddSource("FileTemplateAttribute.g", EmbeddedFiles.FileTemplateAttribute_Source);
            ctx.AddSource("RenderUtilities.g", EmbeddedFiles.RenderUtilities_Source);
        });

        // attribute-based template methods
        var attributeTemplateProvider = context.SyntaxProvider.ForAttributeWithMetadataName(
            "Cutout.TemplateAttribute",
            IsTemplateMethod,
            BuildTemplateDetails
        );

        context.RegisterSourceOutput(attributeTemplateProvider, GenerateTemplate);

        // external config-based template methods
        var embeddedFiles = context.AdditionalTextsProvider.Select((file, _) => file).Collect();
        var configProvider = context.AnalyzerConfigOptionsProvider.Select((options, _) => options);
        var fileTemplateAttributeProvider = context
            .SyntaxProvider.ForAttributeWithMetadataName(
                "Cutout.FileTemplateAttribute",
                IsTemplateMethod,
                (x, _) => x
            )
            .Collect();

        var fileTemplateProvider = embeddedFiles
            .Combine(configProvider)
            .Combine(fileTemplateAttributeProvider)
            .SelectMany(BuildTemplateDetailsFromFile);

        context.RegisterSourceOutput(fileTemplateProvider, GenerateTemplate);
    }

    private static bool IsTemplateMethod(SyntaxNode syntax, CancellationToken token)
    {
        return syntax is MethodDeclarationSyntax mds
            // the method is either static
            && mds.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
            // and returns a void
            && mds.ReturnType is PredefinedTypeSyntax pts
            && pts.Keyword.IsKind(SyntaxKind.VoidKeyword)
            // and has at least one this parameter
            && mds.ParameterList.Parameters.Any(p =>
                p.Modifiers.Any(m => m.IsKind(SyntaxKind.ThisKeyword))
            );
    }

    private static IEnumerable<Result<TemplateMethodDetails>> BuildTemplateDetailsFromFile(
        (
            (ImmutableArray<AdditionalText> Files, AnalyzerConfigOptionsProvider Options) Static,
            ImmutableArray<GeneratorAttributeSyntaxContext> Methods
        ) ctx,
        CancellationToken token
    )
    {
        var methodLookup = BuildFileTemplateLookup(ctx.Methods, token);
        var matchedMethods = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in ctx.Static.Files)
        {
            var text = file.GetText(token);

            if (text is null)
            {
                continue;
            }

            var method = TemplateMethodFor(ctx.Static.Options.GetOptions(file));

            if (method is null)
            {
                continue;
            }

            if (!methodLookup.TryGetValue(method, out var methodContext))
            {
                // the additional file has no syntax tree, so the squiggle goes
                // on the option line that named the missing method
                yield return GenerationError.AtFile(
                    TemplateConfigFailure,
                    UnmatchedTemplateFile(file.Path, method, methodLookup.Keys),
                    file.Path,
                    text,
                    TemplateMethodSpan(text)
                );
                continue;
            }

            matchedMethods.Add(method);

            yield return BuildTemplateDetailsFromSyntax(
                methodContext.SemanticModel,
                methodContext.MethodDeclaration,
                methodContext.MethodSymbol,
                text.ToString(),
                token,
                file.Path,
                text
            );
        }

        foreach (var entry in methodLookup)
        {
            if (matchedMethods.Contains(entry.Key))
            {
                continue;
            }

            yield return FirebreakPipeline.Fail<TemplateMethodDetails>(
                MissingTemplateFile,
                $"{entry.Key} is decorated with [FileTemplateAttribute] but no additional file has template_method set to it",
                entry.Value.MethodDeclaration
            );
        }
    }

    // An additional file is a cutout template only when it names the method it
    // belongs to. Additional files are shared with every generator in the
    // compilation, so a file without template_method is not a cutout template
    // and reporting it would punish unrelated setups.
    private static string? TemplateMethodFor(AnalyzerConfigOptions options)
    {
        return
            options.TryGetValue("template_method", out var method)
            && !string.IsNullOrWhiteSpace(method)
            ? method
            : null;
    }

    private static Dictionary<string, MethodContext> BuildFileTemplateLookup(
        ImmutableArray<GeneratorAttributeSyntaxContext> methods,
        CancellationToken token
    )
    {
        var lookup = new Dictionary<string, MethodContext>(StringComparer.Ordinal);

        foreach (var context in methods)
        {
            if (context.TargetNode is not MethodDeclarationSyntax mds)
            {
                continue;
            }

            var methodSymbol = context.SemanticModel.GetDeclaredSymbol(mds, token);

            if (methodSymbol is null)
            {
                continue;
            }

            lookup[FullNameOf(methodSymbol)] = new MethodContext(
                context.SemanticModel,
                mds,
                methodSymbol
            );
        }

        return lookup;
    }

    private sealed record MethodContext(
        SemanticModel SemanticModel,
        MethodDeclarationSyntax MethodDeclaration,
        IMethodSymbol MethodSymbol
    );

    private static TextSpan TemplateMethodSpan(SourceText text)
    {
        var index = text.ToString().IndexOf("template_method", StringComparison.Ordinal);
        return index < 0 ? new TextSpan(0, 0) : new TextSpan(index, "template_method".Length);
    }

    private static string UnmatchedTemplateFile(
        string path,
        string method,
        IEnumerable<string> decoratedMethods
    )
    {
        var candidates = string.Join(", ", decoratedMethods);
        return candidates.Length == 0
            ? $"{path} sets template_method to {method}, but no method is decorated with [FileTemplateAttribute]"
            : $"{path} sets template_method to {method}, but no decorated method has that name. Decorated methods: {candidates}";
    }

    private static Result<TemplateMethodDetails> BuildTemplateDetails(
        GeneratorAttributeSyntaxContext ctx,
        CancellationToken token
    )
    {
        var methodDeclarationSyntax = (MethodDeclarationSyntax)ctx.TargetNode;

        return FirebreakSemanticHelpers
            .GetDeclaredSymbol<IMethodSymbol>(
                methodDeclarationSyntax,
                ctx.SemanticModel,
                token,
                MethodResolutionFailure
            )
            .FlatMap(methodSymbol =>
                BuildTemplateDetailsFromSyntax(
                    ctx.SemanticModel,
                    methodDeclarationSyntax,
                    methodSymbol,
                    template: null,
                    token
                )
            );
    }

    private static Result<TemplateMethodDetails> BuildTemplateDetailsFromSyntax(
        SemanticModel semanticModel,
        MethodDeclarationSyntax methodDeclarationSyntax,
        IMethodSymbol methodSymbol,
        string? template,
        CancellationToken token,
        string? templatePath = null,
        SourceText? templateContent = null
    )
    {
        // get all usings
        var usings = methodDeclarationSyntax
            .TryGetUsings()
            .Add(SF.UsingDirective(SF.ParseName(" System")))
            .Add(SF.UsingDirective(SF.ParseName(" System.Diagnostics.CodeAnalysis")))
            .Add(SF.UsingDirective(SF.ParseName(" Cutout")));

        // get the method details
        var containingType = methodSymbol.ContainingType;
        var @class = containingType.Name;
        var classDetails = new ClassDetails(Name: @class, ClassSymbol: containingType);

        var name = methodDeclarationSyntax.Identifier.Text;
        var methodDetails = new MethodDetails(
            Name: name,
            MethodDeclaration: methodDeclarationSyntax,
            MethodSymbol: methodSymbol
        );

        // get the attribute details
        return ReadTemplateParts(
                semanticModel,
                methodDetails,
                methodDeclarationSyntax,
                template,
                token,
                templatePath,
                templateContent
            )
            .Map(attributeDetails => new TemplateMethodDetails(
                Namespace: NamespaceOf(methodSymbol),
                Usings: usings,
                ClassDetails: classDetails,
                MethodDetails: methodDetails,
                AttributeDetails: attributeDetails
            ));
    }

    private static string FullNameOf(ISymbol methodSymbol)
    {
        var ns = NamespaceOf(methodSymbol);
        return ns is null
            ? $"{methodSymbol.ContainingType.Name}.{methodSymbol.Name}"
            : $"{ns}.{methodSymbol.ContainingType.Name}.{methodSymbol.Name}";
    }

    private static string? NamespaceOf(ISymbol symbol)
    {
        // Roslyn renders the global namespace as "<global namespace>", which is not
        // valid C#, so templates declared at the top level are emitted unnamespaced.
        return symbol.ContainingNamespace is { IsGlobalNamespace: false } namespaceSymbol
            ? namespaceSymbol.ToDisplayString()
            : null;
    }

    private static Result<TemplateAttributeParts> ReadTemplateParts(
        SemanticModel semanticModel,
        MethodDetails methodDetails,
        MethodDeclarationSyntax methodDeclarationSyntax,
        string? template,
        CancellationToken token,
        string? templatePath = null,
        SourceText? templateContent = null
    )
    {
        if (template is not null && !string.IsNullOrWhiteSpace(template))
        {
            return ParseTemplate(
                template,
                methodDeclarationSyntax,
                methodDetails,
                templatePath,
                templateContent
            );
        }

        var attribute = methodDeclarationSyntax
            .AttributeLists.SelectMany(list => list.Attributes)
            .FirstOrDefault(attributeSyntax => attributeSyntax.IsNamedAttribute("Cutout.Template"));

        if (attribute is null)
        {
            return TemplateAttributeFailure.Fail("no template argument", methodDeclarationSyntax);
        }

        // squiggling the template literal is more useful than squiggling the
        // whole method declaration
        var origin =
            attribute.ArgumentList is not null && attribute.ArgumentList.Arguments.Count > 0
                ? (SyntaxNode)attribute.ArgumentList.Arguments[0]
                : attribute;

        return FirebreakAttributeHelpers
            .GetConstantStringArgument(
                attribute,
                index: 0,
                semanticModel,
                token,
                TemplateAttributeFailure
            )
            .Map(templateText => templateText ?? string.Empty)
            .FlatMap(templateText => ParseTemplate(templateText, origin, methodDetails));
    }

    private static Result<TemplateAttributeParts> ParseTemplate(
        string template,
        SyntaxNode origin,
        MethodDetails methodDetails,
        string? path = null,
        SourceText? content = null
    )
    {
        return TemplateAttributeParts.Parse(
            template,
            origin,
            methodDetails,
            TemplateParseFailure,
            path,
            content
        );
    }

    private static void GenerateTemplate(
        SourceProductionContext context,
        Result<TemplateMethodDetails> result
    )
    {
        if (result.Try(out var details))
        {
            EmitTemplate(context, details);
            return;
        }

        context.ReportDiagnostics(result);
    }

    private static void EmitTemplate(SourceProductionContext context, TemplateMethodDetails details)
    {
        var methodDetails = details.MethodDetails;
        var hintName = $"{details.ClassDetails.Name}.{methodDetails.Name}";
        var messageArgs = ImmutableArray.Create(
            methodDetails.ClassName,
            methodDetails.Name ?? string.Empty
        );

        context.AddSourceOrReport(
            $"{hintName}.g.cs",
            FirebreakPipeline.Capture(
                () => RenderTemplateMethod(details, includeWhitespaceReceiver: false),
                methodDetails.MethodDeclaration,
                GeneratorFailure,
                messageArgs
            )
        );

        context.AddSourceOrReport(
            $"{hintName}.wsr.g.cs",
            FirebreakPipeline.Capture(
                () => RenderTemplateMethod(details, includeWhitespaceReceiver: true),
                methodDetails.MethodDeclaration,
                GeneratorFailure,
                messageArgs
            )
        );
    }

    private static string RenderTemplateMethod(
        TemplateMethodDetails details,
        bool includeWhitespaceReceiver
    )
    {
        using var writer = new StringWriter();
        var indentedWriter = new IndentedTextWriter(writer, "    ");

        WriteTemplateMethod(indentedWriter, details, includeWhitespaceReceiver);

        return writer.ToString();
    }
}
