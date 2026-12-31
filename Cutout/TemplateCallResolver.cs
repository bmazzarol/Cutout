using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Firebreak;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Cutout;

/// <summary>
/// Resolves the target of every <c>{% call %}</c> statement in a template
/// against the semantic model of the template method.
/// </summary>
/// <remarks>
/// A call target may be any static method whose first parameter is the builder
/// the template writes into, not only a Cutout template method. The resolver
/// probes each call as the exact invocation the renderer emits, inside a copy
/// of the template method's containing type, so a call that binds in the probe
/// binds in the generated file too. A Cutout template method is the only callee
/// that grows a whitespace receiver overload, so only it can be handed the
/// <c>whitespace</c> argument; a plain helper is called with the builder and
/// the call's own arguments in both rendered variants. A target that cannot be
/// resolved is reported as a located CUTOUT008 instead of being emitted as a
/// call the consumer's compiler rejects with CS1501.
/// </remarks>
internal static class TemplateCallResolver
{
    private const string BuilderTypeDisplay = "System.Text.StringBuilder";

    // Marks the inserted probe method so it can be found again without a name
    // lookup that a user member of the same name would collide with.
    private static readonly SyntaxAnnotation ProbeAnnotation = new("CutoutCallProbe");

    /// <summary>
    /// Resolves every call in the template. The template is unchanged when it
    /// carries no call; each resolved call carries the outcome the renderer
    /// needs. Failures are reported for every bad call, not just the first.
    /// </summary>
    internal static Result<TemplateMethodDetails> Resolve(
        TemplateMethodDetails details,
        SemanticModel semanticModel,
        CancellationToken token,
        string? templatePath,
        SourceText? templateContent
    )
    {
        var calls = EnumerateCalls(details.AttributeDetails.Syntaxes).ToList();
        if (calls.Count == 0)
        {
            return details;
        }

        var origin = details.AttributeDetails.Origin;
        var errors = new List<GenerationError>();

        // Each call is probed as the invocation the renderer emits: the
        // receiver under the name the author declared, then the call's own
        // arguments verbatim.
        var receiverName = details.MethodDetails.ReceiverName;
        var probeStatements = new List<ExpressionStatementSyntax>();
        var probedCalls = new List<Syntax.CallStatement>();
        foreach (var call in calls)
        {
            var argumentList =
                call.Arguments.Length == 0 ? receiverName : receiverName + ", " + call.Arguments;
            var parsed = SyntaxFactory.ParseStatement(call.Name + "(" + argumentList + ");");

            if (
                parsed is not ExpressionStatementSyntax expressionStatement
                || expressionStatement.Expression is not InvocationExpressionSyntax
            )
            {
                errors.Add(
                    LocateCallFailure(
                        call,
                        $"the call to '{call.Name}' is not a valid C# method call",
                        templatePath,
                        templateContent,
                        origin
                    )
                );
                continue;
            }

            probeStatements.Add(expressionStatement);
            probedCalls.Add(call);
        }

        if (errors.Count > 0)
        {
            // EquatableArray converts implicitly to a failed Result, so the
            // collection is the failure; no explicit Err call is needed.
            return EquatableArray<GenerationError>.Create(errors);
        }

        var probe = TryBuildProbe(
            semanticModel,
            details.MethodDetails.MethodDeclaration,
            probeStatements
        );
        if (probe is null)
        {
            // The probe mirrors the template method's own shape, so a probe
            // that cannot be built means the template method itself is shaped
            // in a way Cutout did not expect. The calls are not at fault.
            throw new InvalidOperationException(
                $"The call probe for {details.ClassDetails.Name}.{details.MethodDetails.Name} could not be built."
            );
        }

        var stringBuilderType = semanticModel.Compilation.GetTypeByMetadataName(BuilderTypeDisplay);
        // The shape check guarantees a this parameter is declared first, so
        // the receiver is always the first parameter here.
        var ambientBuilderType = details.MethodDetails.MethodSymbol.Parameters[0].Type;

        var probeModel = probe.Value.Model;
        var bodyStatements = probe.Value.Method.Body!.Statements;

        // Each probed call is an independent question, so every bad call is
        // answered rather than only the first: Validate runs every guard and
        // collects every failure they report.
        GenerationError? CheckProbedCall(Syntax.CallStatement call, int index)
        {
            var invocation = (InvocationExpressionSyntax)
                ((ExpressionStatementSyntax)bodyStatements[index]).Expression;
            var (method, error) = CheckCall(
                call,
                invocation,
                probeModel,
                token,
                stringBuilderType,
                ambientBuilderType,
                templatePath,
                templateContent,
                origin
            );

            if (error is null)
            {
                call.Resolution = new Syntax.ResolvedCall(HasWhitespaceOverload(method!));
            }

            return error;
        }

        var guards = probedCalls
            .Select(
                (call, index) =>
                    new Func<TemplateMethodDetails, GenerationError?>(_ =>
                        CheckProbedCall(call, index)
                    )
            )
            .ToArray();

        return Result.Validate(details, guards);
    }

    private static IEnumerable<Syntax.CallStatement> EnumerateCalls(IReadOnlyList<Syntax> syntaxes)
    {
        foreach (var syntax in syntaxes)
        {
            switch (syntax)
            {
                case Syntax.CallStatement call:
                    yield return call;
                    break;
                case Syntax.IfStatement ifStatement:
                    // an if statement keeps its else and else-if branches
                    // outside Expressions, so they have to be walked as well
                    foreach (var nested in EnumerateCalls(ifStatement.Expressions))
                    {
                        yield return nested;
                    }

                    foreach (var elseif in ifStatement.ElseIfs ?? [])
                    {
                        foreach (var nested in EnumerateCalls(elseif.Expressions))
                        {
                            yield return nested;
                        }
                    }

                    if (ifStatement.Else is not null)
                    {
                        foreach (var nested in EnumerateCalls(ifStatement.Else.Expressions))
                        {
                            yield return nested;
                        }
                    }

                    break;
                case Syntax.WrappingExpressionsStatement wrapping:
                    foreach (var nested in EnumerateCalls(wrapping.Expressions))
                    {
                        yield return nested;
                    }

                    break;
            }
        }
    }

    private static (SemanticModel Model, MethodDeclarationSyntax Method)? TryBuildProbe(
        SemanticModel semanticModel,
        MethodDeclarationSyntax methodDeclaration,
        IReadOnlyList<ExpressionStatementSyntax> statements
    )
    {
        var tree = methodDeclaration.SyntaxTree;
        var root = tree.GetRoot();

        // The probe method lives inside a copy of the template method's
        // containing type, so a target that is a member of that type resolves
        // exactly as it does in the generated body.
        var probeMethodText = BuildProbeMethodText(methodDeclaration, statements);
        if (
            SyntaxFactory.ParseMemberDeclaration(probeMethodText)
            is not MethodDeclarationSyntax probeMethod
        )
        {
            return null;
        }

        probeMethod = probeMethod.WithAdditionalAnnotations(ProbeAnnotation);

        // A method is always declared inside a type declaration, and the copy
        // has to stay in the position the original held.
        var containingType =
            methodDeclaration.Parent as MemberDeclarationSyntax
            ?? throw new InvalidOperationException(
                "A template method is always declared inside a type declaration."
            );

        MemberDeclarationSyntax replacement = containingType switch
        {
            ClassDeclarationSyntax classDeclaration => classDeclaration.AddMembers(probeMethod),
            StructDeclarationSyntax structDeclaration => structDeclaration.AddMembers(probeMethod),
            RecordDeclarationSyntax recordDeclaration => recordDeclaration.AddMembers(probeMethod),
            _ => throw new InvalidOperationException(
                "A template method is declared inside a class, struct or record."
            ),
        };

        // The original tree leaves and the probe tree enters, so the probe
        // compilation carries the whole project except the copy it replaces:
        // no duplicated type, every other source file still resolvable.
        var probeRoot = (CompilationUnitSyntax)root.ReplaceNode(containingType, replacement);

        // The probe tree has to carry the parse options of the tree it copies,
        // or the compilation rejects it for inconsistent tree features.
        var probeTree = CSharpSyntaxTree.Create(
            probeRoot,
            (CSharpParseOptions)tree.Options,
            path: null,
            encoding: null
        );
        var probeCompilation = semanticModel
            .Compilation.RemoveSyntaxTrees(tree)
            .AddSyntaxTrees(probeTree);
        var probeModel = probeCompilation.GetSemanticModel(probeTree);

        // Nodes only belong to a tree once they are inside it, and only
        // in-tree nodes can be queried, so the probe method is read back from
        // the tree rather than kept from the parse. The annotation, not the
        // name, picks it out: a user method of the same name is no collision.
        var embedded = probeTree
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.HasAnnotation(ProbeAnnotation));

        return (probeModel, embedded);
    }

    private static string BuildProbeMethodText(
        MethodDeclarationSyntax methodDeclaration,
        IReadOnlyList<ExpressionStatementSyntax> statements
    )
    {
        var typeParameters = methodDeclaration.TypeParameterList?.ToString() ?? string.Empty;
        var constraints = string.Concat(
            methodDeclaration.ConstraintClauses.Select(clause =>
                "\n    " + clause.WithLeadingTrivia().ToString()
            )
        );
        var body = string.Join(
            "\n",
            statements.Select(statement => "        " + statement.WithLeadingTrivia().ToString())
        );

        return "private static void __CutoutCallProbe"
            + typeParameters
            + methodDeclaration.ParameterList
            + constraints
            + "\n    {\n"
            + body
            + "\n    }";
    }

    private static (IMethodSymbol? Method, GenerationError? Error) CheckCall(
        Syntax.CallStatement call,
        InvocationExpressionSyntax invocation,
        SemanticModel probeModel,
        CancellationToken token,
        ITypeSymbol? stringBuilderType,
        ITypeSymbol? ambientBuilderType,
        string? templatePath,
        SourceText? templateContent,
        SyntaxNode origin
    )
    {
        GenerationError Locate(string message) =>
            LocateCallFailure(call, message, templatePath, templateContent, origin);

        var symbolInfo = probeModel.GetSymbolInfo(invocation, token);

        if (symbolInfo.Symbol is IMethodSymbol method)
        {
            // The call bound. An unqualified call can only bind to a static
            // method, so the only shape left to check is the receiver: the
            // first argument is the builder, and it has to land on a builder
            // parameter.
            if (!TakesBuilderFirst(method, stringBuilderType, ambientBuilderType))
            {
                return (
                    null,
                    Locate(
                        $"the first parameter of '{call.Name}' must be {BuilderTypeDisplay}, the builder the template writes into, but {FirstParameterDescription(method)}"
                    )
                );
            }

            return (method, null);
        }

        // The call did not bind, and Roslyn leaves the story in the candidates
        // rather than the symbol. The expression's candidates say the name is
        // not a method at all; the invocation's say it is a method the call
        // form defeats.
        var expressionInfo = probeModel.GetSymbolInfo(invocation.Expression, token);

        if (
            expressionInfo.CandidateReason == CandidateReason.NotInvocable
            && expressionInfo.CandidateSymbols.FirstOrDefault() is { } target
        )
        {
            return (
                null,
                Locate(
                    $"the call target '{call.Name}' resolves to {DescribeKind(target.Kind)}, not a method"
                )
            );
        }

        var candidates = symbolInfo
            .CandidateSymbols.Concat(expressionInfo.CandidateSymbols)
            .Distinct(SymbolEqualityComparer.Default)
            .OfType<IMethodSymbol>()
            .ToList();

        if (candidates.Count > 0)
        {
            if (candidates.All(candidate => !candidate.IsStatic))
            {
                return (
                    null,
                    Locate(
                        $"the method '{call.Name}' called from a template must be static, but the candidates are: {Signatures(candidates)}"
                    )
                );
            }

            if (
                candidates.All(candidate =>
                    !TakesBuilderFirst(candidate, stringBuilderType, ambientBuilderType)
                )
            )
            {
                return (
                    null,
                    Locate(
                        $"the first parameter of '{call.Name}' must be {BuilderTypeDisplay}, the builder the template writes into, but the candidates are: {Signatures(candidates)}"
                    )
                );
            }

            if (candidates.Count > 1)
            {
                // more than one static builder-first method answers the name
                // and the call form suits all of them, so the name itself is
                // the problem, not the arguments
                return (
                    null,
                    Locate(
                        $"the call to '{call.Name}' matches more than one method: {Signatures(candidates)}"
                    )
                );
            }

            return (
                null,
                Locate(
                    $"no overload of '{call.Name}' can be called from a template with these arguments: {Signatures(candidates)}"
                )
            );
        }

        return (
            null,
            Locate($"no method named '{call.Name}' that a template can call could be resolved")
        );
    }

    // A Cutout template method is the only method Cutout generates a
    // whitespace receiver overload for, and that generated overload is not part
    // of the compilation the probe sees, so the test is the attribute. It is
    // checked across the method's same-named siblings as well: when a template
    // overload shares the name the two-argument probe bound to a plain helper,
    // the whitespace argument still has to be emitted so an indented call keeps
    // binding to the generated template overload instead of silently dropping
    // onto the helper.
    private static bool HasWhitespaceOverload(IMethodSymbol method)
    {
        foreach (var member in method.ContainingType.GetMembers(method.Name))
        {
            if (member is IMethodSymbol sibling && IsCutoutTemplate(sibling))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TakesBuilderFirst(
        IMethodSymbol method,
        ITypeSymbol? stringBuilderType,
        ITypeSymbol? ambientBuilderType
    ) =>
        method.Parameters.Length > 0
        && IsBuilderLike(method.Parameters[0].Type, stringBuilderType, ambientBuilderType);

    private static string FirstParameterDescription(IMethodSymbol method) =>
        method.Parameters.Length == 0
            ? "it takes no parameters"
            : $"it is {method.Parameters[0].Type.ToDisplayString()}";

    private static string Signatures(IEnumerable<IMethodSymbol> candidates) =>
        string.Join(", ", candidates.Select(candidate => candidate.ToDisplayString()));

    private static string DescribeKind(SymbolKind kind) =>
        kind switch
        {
            SymbolKind.Field => "a field",
            SymbolKind.Property => "a property",
            SymbolKind.NamedType => "a type",
            SymbolKind.Local => "a local variable",
            SymbolKind.Parameter => "a parameter",
            _ => "a " + kind.ToString().ToLowerInvariant(),
        };

    private static bool IsBuilderLike(
        ITypeSymbol type,
        ITypeSymbol? stringBuilderType,
        ITypeSymbol? ambientBuilderType
    )
    {
        // A type that does not resolve is the compiler's problem, not ours: the
        // code that fails to resolve is reported by the compiler anyway, and
        // the generator must not pile a second diagnostic on the same root
        // cause. Only a type that resolved and is not a builder is a failure.
        if (type.Kind == SymbolKind.ErrorType || ambientBuilderType?.Kind == SymbolKind.ErrorType)
        {
            return true;
        }

        return SymbolEqualityComparer.Default.Equals(type, stringBuilderType)
            || SymbolEqualityComparer.Default.Equals(type, ambientBuilderType);
    }

    // A Cutout template method is the only method Cutout generates a
    // whitespace receiver overload for, and the attribute is what marks one,
    // so the attribute is the test for whether the call may be handed the
    // whitespace argument. The check is by name because the attributes reach
    // the compilation as generated source, not as a reference.
    private static bool IsCutoutTemplate(IMethodSymbol method)
    {
        foreach (var attribute in method.GetAttributes())
        {
            if (
                attribute.AttributeClass
                    is {
                        Name: "TemplateAttribute" or "FileTemplateAttribute",
                        ContainingNamespace: { } namespaceSymbol
                    }
                && string.Equals(
                    namespaceSymbol.ToDisplayString(),
                    "Cutout",
                    StringComparison.Ordinal
                )
            )
            {
                return true;
            }
        }

        return false;
    }

    private static GenerationError LocateCallFailure(
        Syntax.CallStatement call,
        string message,
        string? templatePath,
        SourceText? templateContent,
        SyntaxNode origin
    )
    {
        // A template in an additional file has no syntax tree, so the squiggle
        // goes on the call's span in the file. An inline template is reported
        // against the node the template was written on, the same node a parse
        // failure lands on.
        return templatePath is not null && templateContent is not null
            ? GenerationError.AtFile(
                Descriptors.TemplateCallFailure,
                message,
                templatePath,
                templateContent,
                new TextSpan(call.Start, Math.Max(call.End - call.Start + 1, 1))
            )
            : GenerationError.At(Descriptors.TemplateCallFailure, message, origin);
    }
}
