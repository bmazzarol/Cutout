using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Cutout.Tests.Extensions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Cutout.Tests;

public sealed class GeneratorFailureTests
{
    private static CSharpCompilation Compile(string methods)
    {
        return CSharpCompilation.Create(
            "name",
            [CSharpSyntaxTree.ParseText(methods)],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(TemplateAttribute).Assembly.Location),
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, ImmutableList<string> Generated) Run(
        string methods
    )
    {
        CSharpGeneratorDriver
            .Create(new TemplateSourceGenerator())
            .RunGeneratorsAndUpdateCompilation(
                Compile(methods),
                out var compilation,
                out var diagnostics
            );

        var generated = compilation
            .SyntaxTrees.Skip(1)
            .Select(tree => tree.ToString())
            .ToImmutableList();

        return (diagnostics, generated);
    }

    private static bool Is(string id, Diagnostic diagnostic)
    {
        return diagnostic.Id.Equals(id, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "A template that cannot be parsed is reported where it is written")]
    public void UnbalancedConditionalIsReportedAtTheMethod()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("{% if value %}yes")]
                public static partial void Test(this StringBuilder builder, string value);
            }
            """
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT001", d));
        Assert.NotNull(diagnostic);
        Assert.NotEqual(Location.None, diagnostic.Location);
        Assert.Contains(
            "Test.Test",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    [Fact(
        DisplayName = "A template argument that is not a compile time constant is reported, not swallowed"
    )]
    public void NonConstantTemplateIsReported()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                private static string Template() => "hello";

                [Template(Template())]
                public static partial void Test(this StringBuilder builder);
            }
            """
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT002", d));
        Assert.NotNull(diagnostic);
        Assert.NotEqual(Location.None, diagnostic.Location);
    }

    [Fact(DisplayName = "A template attribute with no argument is reported")]
    public void TemplateAttributeWithNoArgumentIsReported()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template()]
                public static partial void Test(this StringBuilder builder);
            }
            """
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT002", d));
        Assert.NotNull(diagnostic);
        Assert.NotEqual(Location.None, diagnostic.Location);
        Assert.Contains(
            "argument 0 is missing",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    [Fact(DisplayName = "One bad template does not take the good templates with it")]
    public void GoodTemplatesSurviveABadOne()
    {
        var (diagnostics, generated) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("fine {{ value }}")]
                public static partial void Good(this StringBuilder builder, string value);

                [Template("{% if value %}yes")]
                public static partial void Bad(this StringBuilder builder, string value);
            }
            """
        );

        Assert.Contains(
            generated,
            text =>
                text.Contains(
                    "Good(this System.Text.StringBuilder builder, string value",
                    StringComparison.Ordinal
                )
        );
        Assert.DoesNotContain(
            generated,
            text =>
                text.Contains(
                    "Bad(this System.Text.StringBuilder builder, string value",
                    StringComparison.Ordinal
                )
        );
        Assert.Contains(diagnostics, d => Is("CUTOUT001", d));
    }
}
