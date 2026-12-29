using System.CodeDom.Compiler;
using System.Collections.Generic;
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

    /// <summary>
    /// A method decorated with a Cutout template attribute is not the shape a
    /// template can be generated from.
    /// </summary>
    private static readonly DiagnosticDescriptor TemplateMethodShapeFailure =
        new DiagnosticDescriptor(
            "CUTOUT007",
            "Template attribute on a method that cannot be a template",
            "{0}",
            DiagnosticCategory,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

    /// <summary>
    /// A <c>{% call %}</c> statement names a target a template cannot call:
    /// the name resolves to nothing, to something that is not a method, or to
    /// a method that is not static or does not take the builder first.
    /// </summary>
    internal static readonly DiagnosticDescriptor TemplateCallFailure = new DiagnosticDescriptor(
        "CUTOUT008",
        "Template call error",
        "{0}",
        DiagnosticCategory,
        DiagnosticSeverity.Error,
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
            static (syntax, _) => syntax is MethodDeclarationSyntax,
            BuildTemplateDetails
        );

        // external config-based template methods
        var embeddedFiles = context.AdditionalTextsProvider.Select((file, _) => file).Collect();
        var configProvider = context.AnalyzerConfigOptionsProvider.Select((options, _) => options);
        var fileTemplateAttributeProvider = context
            .SyntaxProvider.ForAttributeWithMetadataName(
                "Cutout.FileTemplateAttribute",
                static (syntax, _) => syntax is MethodDeclarationSyntax,
                (x, _) => x
            )
            .Collect();

        var fileTemplateProvider = embeddedFiles
            .Combine(configProvider)
            .Combine(fileTemplateAttributeProvider)
            .SelectMany(BuildTemplateDetailsFromFile);

        // Both kinds of template come out of the same generator, so a name
        // claimed by an inline template has to be seen by a file backed one.
        // Roslyn rejects a duplicate hint name across the outputs of a
        // generator, so the collision is claimed here rather than left to the
        // driver to crash on.
        var allTemplates = attributeTemplateProvider
            .Collect()
            .Combine(fileTemplateProvider.Collect());

        context.RegisterSourceOutput(
            allTemplates,
            (ctx, templates) => GenerateTemplates(ctx, templates.Item1, templates.Item2)
        );
    }

    /// <summary>
    /// A Cutout attribute is only useful on a method a template can be built
    /// from. Anything else is reported instead of dropped, so the author is
    /// told why the method generated nothing.
    /// </summary>
    private static GenerationError? TemplateMethodShapeProblem(
        MethodDeclarationSyntax methodDeclaration,
        ISymbol? methodSymbol,
        string attributeName
    )
    {
        var reasons = new List<string>();

        if (
            !methodDeclaration.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PartialKeyword))
        )
        {
            reasons.Add("it is not partial, so there is no body for Cutout to fill in");
        }

        if (!methodDeclaration.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.StaticKeyword)))
        {
            reasons.Add("it is not static");
        }

        if (
            methodDeclaration.ReturnType is not PredefinedTypeSyntax returnType
            || !returnType.Keyword.IsKind(SyntaxKind.VoidKeyword)
        )
        {
            reasons.Add("it does not return void");
        }

        var parameters = methodDeclaration.ParameterList.Parameters;
        var thisParameter = parameters.FirstOrDefault(parameter =>
            parameter.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.ThisKeyword))
        );

        if (thisParameter is null)
        {
            reasons.Add("it has no this parameter");
        }
        else if (parameters[0] != thisParameter)
        {
            reasons.Add("the this parameter must be the first parameter");
        }

        if (reasons.Count == 0)
        {
            return null;
        }

        var name = methodSymbol is null
            ? methodDeclaration.Identifier.Text
            : methodSymbol.ToDisplayString();

        var reason = string.Join(" and ", reasons);
        const string shape =
            "a Cutout template is a static void partial method whose first parameter is this";

        return TemplateMethodShapeFailure.Fail(
            $"{name} is decorated with [{attributeName}], but {shape}: {reason}",
            TemplateAttributeNode(methodDeclaration, attributeName)
        );
    }

    // The squiggle goes on the attribute rather than the whole method, because
    // the attribute is what the author wrote and expects to do something. Both
    // the short and the Attribute suffixed spelling are matched.
    private static SyntaxNode? TemplateAttributeNode(
        MethodDeclarationSyntax methodDeclaration,
        string attributeName
    )
    {
        var attribute = FirebreakAttributeHelpers
            .AttributesOf(methodDeclaration)
            .FirstOrDefault(syntax =>
                syntax.IsNamed(attributeName) || syntax.IsNamed($"{attributeName}Attribute")
            );

        return attribute is null ? methodDeclaration : attribute;
    }

    private static IEnumerable<Result<TemplateMethodDetails>> BuildTemplateDetailsFromFile(
        (
            (ImmutableArray<AdditionalText> Files, AnalyzerConfigOptionsProvider Options) Static,
            ImmutableArray<GeneratorAttributeSyntaxContext> Methods
        ) ctx,
        CancellationToken token
    )
    {
        var decorated = BuildFileTemplateLookup(ctx.Methods, token);
        var matchedMethods = new HashSet<string>(StringComparer.Ordinal);

        // an attribute on a method that cannot be a template is the author's
        // mistake rather than the file's, and every declaration that has one is
        // reported, even when an overload with the same name is usable
        foreach (var failure in decorated.ShapeFailures)
        {
            yield return failure;
        }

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

            if (!decorated.Templates.TryGetValue(method, out var entry))
            {
                // the additional file has no syntax tree, so the squiggle goes
                // on the option line that named the missing method
                yield return GenerationError.AtValue(
                    TemplateConfigFailure,
                    UnmatchedTemplateFile(
                        file.Path,
                        method,
                        decorated
                            .Templates.Values.Where(entry => entry.ShapeFailure is null)
                            .Select(entry => entry.Name)
                    ),
                    file.Path,
                    text,
                    "template_method"
                );
                continue;
            }

            if (entry.ShapeFailure is not null)
            {
                // CUTOUT007 already says what is wrong with the method
                continue;
            }

            matchedMethods.Add(method);

            yield return BuildTemplateDetailsFromSyntax(
                entry.Context.SemanticModel,
                entry.Context.MethodDeclaration,
                entry.Context.MethodSymbol,
                text.ToString(),
                token,
                file.Path,
                text
            );
        }

        foreach (var entry in decorated.Templates.Values)
        {
            if (entry.ShapeFailure is not null || matchedMethods.Contains(entry.Name))
            {
                continue;
            }

            yield return MissingTemplateFile.Fail(
                $"{entry.Name} is decorated with [FileTemplateAttribute] but no additional file has template_method set to it",
                entry.Context.MethodDeclaration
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

    // Overloads collapse onto one name, so the lookup keeps the declaration that
    // can actually be generated from while every shape failure is still reported
    // against the declaration that produced it.
    private static FileTemplateLookup BuildFileTemplateLookup(
        ImmutableArray<GeneratorAttributeSyntaxContext> methods,
        CancellationToken token
    )
    {
        var lookup = new Dictionary<string, DecoratedMethod>(StringComparer.Ordinal);
        var failures = new List<GenerationError>();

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

            var name = FullNameOf(methodSymbol);
            var shapeFailure = TemplateMethodShapeProblem(mds, methodSymbol, "FileTemplate");
            var decorated = new DecoratedMethod(
                name,
                new MethodContext(context.SemanticModel, mds, methodSymbol),
                shapeFailure
            );

            if (shapeFailure is not null)
            {
                failures.Add(shapeFailure);
            }

            // a declaration that cannot be a template must not push out one that
            // can be generated from
            if (
                lookup.TryGetValue(name, out var existing)
                && existing.ShapeFailure is null
                && shapeFailure is not null
            )
            {
                continue;
            }

            lookup[name] = decorated;
        }

        return new FileTemplateLookup(lookup, failures.ToImmutableArray());
    }

    private sealed record DecoratedMethod(
        string Name,
        MethodContext Context,
        GenerationError? ShapeFailure
    );

    private sealed record FileTemplateLookup(
        Dictionary<string, DecoratedMethod> Templates,
        ImmutableArray<GenerationError> ShapeFailures
    );

    private sealed record MethodContext(
        SemanticModel SemanticModel,
        MethodDeclarationSyntax MethodDeclaration,
        IMethodSymbol MethodSymbol
    );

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
        var shapeProblem = TemplateMethodShapeProblem(
            methodDeclarationSyntax,
            ctx.TargetSymbol,
            "Template"
        );

        // The shape check is a guard: it keeps the value the stage produced and
        // fails with the located problem when the method is not the shape a
        // template can be generated from. A stage that already failed passes
        // through untouched, so the guard never double-reports.
        var resolved = FirebreakSemanticHelpers
            .GetDeclaredSymbol<IMethodSymbol>(
                methodDeclarationSyntax,
                ctx.SemanticModel,
                token,
                MethodResolutionFailure
            )
            .Guard(_ => shapeProblem);

        return from methodSymbol in resolved
            from details in BuildTemplateDetailsFromSyntax(
                ctx.SemanticModel,
                methodDeclarationSyntax,
                methodSymbol,
                template: null,
                token
            )
            select details;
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
            ))
            .FlatMap(details =>
                TemplateCallResolver.Resolve(
                    details,
                    semanticModel,
                    token,
                    templatePath,
                    templateContent
                )
            );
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

        var attribute = FirebreakAttributeHelpers
            .AttributesOf(methodDeclarationSyntax)
            .FirstOrDefault(attributeSyntax =>
                attributeSyntax.IsNamed("Template") || attributeSyntax.IsNamed("TemplateAttribute")
            );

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

        var constant = FirebreakAttributeHelpers.GetConstantStringArgument(
            attribute,
            index: 0,
            semanticModel,
            token,
            TemplateAttributeFailure
        );

        return from templateText in constant
            from parts in ParseTemplate(templateText ?? string.Empty, origin, methodDetails)
            select parts;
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

    /// <summary>
    /// Emits every template built in this pass. The hint names are claimed per
    /// pass, so two template methods that render to the same file name are
    /// reported instead of crashing the generator.
    /// </summary>
    private static void GenerateTemplates(
        SourceProductionContext context,
        ImmutableArray<Result<TemplateMethodDetails>> attributeTemplates,
        ImmutableArray<Result<TemplateMethodDetails>> fileTemplates
    )
    {
        // one registry for the whole pass: inline templates and file backed
        // templates render into the same set of files
        var hintNames = new HintNameRegistry();

        foreach (var result in attributeTemplates)
        {
            GenerateTemplate(context, hintNames, result);
        }

        foreach (var result in fileTemplates)
        {
            GenerateTemplate(context, hintNames, result);
        }
    }

    private static void GenerateTemplate(
        SourceProductionContext context,
        HintNameRegistry hintNames,
        Result<TemplateMethodDetails> result
    )
    {
        if (result.Try(out var details))
        {
            EmitTemplate(context, hintNames, details);
            return;
        }

        context.ReportDiagnostics(result);
    }

    private static void EmitTemplate(
        SourceProductionContext context,
        HintNameRegistry hintNames,
        TemplateMethodDetails details
    )
    {
        var methodDetails = details.MethodDetails;
        var hintName = $"{details.ClassDetails.Name}.{methodDetails.Name}";
        var messageArgs = ImmutableArray.Create(
            methodDetails.ClassName,
            methodDetails.Name ?? string.Empty
        );

        context.AddSourceOrReport(
            hintNames,
            $"{hintName}.g.cs",
            FirebreakPipeline.Capture(
                () => RenderTemplateMethod(details, includeWhitespaceReceiver: false),
                methodDetails.MethodDeclaration,
                GeneratorFailure,
                messageArgs
            ),
            methodDetails.MethodDeclaration
        );

        context.AddSourceOrReport(
            hintNames,
            $"{hintName}.wsr.g.cs",
            FirebreakPipeline.Capture(
                () => RenderTemplateMethod(details, includeWhitespaceReceiver: true),
                methodDetails.MethodDeclaration,
                GeneratorFailure,
                messageArgs
            ),
            methodDetails.MethodDeclaration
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
