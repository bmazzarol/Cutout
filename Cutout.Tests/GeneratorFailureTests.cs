using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using Cutout.Tests.Extensions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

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
        return Run(methods, [], null);
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, ImmutableList<string> Generated) Run(
        string methods,
        ImmutableArray<AdditionalText> additionalTexts,
        string? templateMethod
    )
    {
        var driver = CSharpGeneratorDriver
            .Create(new TemplateSourceGenerator())
            .AddAdditionalTexts(additionalTexts);

        if (templateMethod is not null)
        {
            driver = driver.WithUpdatedAnalyzerConfigOptions(
                new TemplateMethodOptions(templateMethod)
            );
        }

        driver.RunGeneratorsAndUpdateCompilation(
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

    [Fact(DisplayName = "A template file that names a method which does not exist is reported")]
    public void TemplateFileNamingAMissingMethodIsReported()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [FileTemplate]
                public static partial void Test(this StringBuilder builder);
            }
            """,
            [new TestAdditionalFile("orphan.txt", SourceText.From("hello {{ name }}"))],
            "Test.NotThere"
        );

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT005", d));
        Assert.NotNull(diagnostic);
        Assert.NotEqual(Location.None, diagnostic.Location);
        Assert.Contains(
            "orphan.txt",
            diagnostic.Location.GetLineSpan().Path,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Test.NotThere",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Test.Test",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    [Fact(DisplayName = "A file template method with no template file is reported, not swallowed")]
    public void FileTemplateMethodWithoutATemplateIsReported()
    {
        var (diagnostics, generated) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [FileTemplate]
                public static partial void Test(this StringBuilder builder);
            }
            """
        );

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT006", d));
        Assert.NotNull(diagnostic);
        Assert.NotEqual(Location.None, diagnostic.Location);
        Assert.Contains(
            "no additional file has template_method",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );

        Assert.DoesNotContain(
            generated,
            text =>
                text.Contains(
                    "Test(this System.Text.StringBuilder builder)",
                    StringComparison.Ordinal
                )
        );
    }

    [Fact(
        DisplayName = "A generated implementation keeps the accessibility of the method it completes"
    )]
    public void GeneratedImplementationKeepsMethodAccessibility()
    {
        var (diagnostics, generated) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static partial class Test
            {
                [Template("hello {{ name }}")]
                public static partial void Test(this StringBuilder builder, string name);
            }
            """
        );

        var implementation = generated.FirstOrDefault(text =>
            text.Contains(
                "Test(this System.Text.StringBuilder builder, string name)",
                StringComparison.Ordinal
            )
        );

        Assert.NotNull(implementation);
        Assert.Contains(
            "public static partial void Test",
            implementation,
            StringComparison.Ordinal
        );

        Assert.DoesNotContain(diagnostics, d => Is("CS8799", d));
    }

    [Fact(DisplayName = "A template file that cannot be parsed is reported in that file")]
    public void FileTemplateParseFailureIsLocatedInTheFile()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [FileTemplate]
                public static partial void Test(this StringBuilder builder);
            }
            """,
            [
                new TestAdditionalFile(
                    "broken.txt",
                    SourceText.From("hello {% if name %}\n{{ name }}\n")
                ),
            ],
            "Test.Test"
        );

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT001", d));
        Assert.NotNull(diagnostic);
        Assert.NotEqual(Location.None, diagnostic.Location);
        Assert.Contains(
            "broken.txt",
            diagnostic.Location.GetLineSpan().Path,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Test.Test",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    [Fact(DisplayName = "An additional file that is not a cutout template is left alone")]
    public void UnrelatedAdditionalFilesAreNotReported()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("hello {{ name }}")]
                public static partial void Test(this StringBuilder builder, string name);
            }
            """,
            [new TestAdditionalFile("other.txt", SourceText.From("not a template"))],
            null
        );

        Assert.DoesNotContain(diagnostics, d => Is("CUTOUT005", d));
        Assert.DoesNotContain(diagnostics, d => Is("CUTOUT006", d));
    }

    [Fact(DisplayName = "A template attribute on a method that cannot be a template is reported")]
    public void TemplateOnAMethodThatCannotBeATemplateIsReported()
    {
        var (diagnostics, generated) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("hello {{ name }}")]
                public static partial string Test(this StringBuilder builder, string name);
            }
            """
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT007", d));
        Assert.NotNull(diagnostic);
        Assert.NotEqual(Location.None, diagnostic.Location);
        Assert.Contains(
            "Test.Test",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "it does not return void",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            generated,
            text => text.Contains("Test(this", StringComparison.Ordinal)
        );
    }

    [Fact(DisplayName = "A template attribute on a method with no this parameter is reported")]
    public void TemplateWithoutThisParameterIsReported()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("hello {{ name }}")]
                public static partial void Test(string name);
            }
            """
        );

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT007", d));
        Assert.NotNull(diagnostic);
        Assert.Contains(
            "it has no this parameter",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    [Fact(DisplayName = "A file template on a method that cannot be a template is reported")]
    public void FileTemplateOnAMethodThatCannotBeATemplateIsReported()
    {
        var (diagnostics, generated) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [FileTemplate]
                public static partial void Test(string name);
            }
            """,
            [new TestAdditionalFile("greet.txt", SourceText.From("hello {{ name }}"))],
            "Test.Test"
        );

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT007", d));
        Assert.NotNull(diagnostic);
        Assert.Contains(
            "it has no this parameter",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );

        // the file is not the problem, so the file is not blamed for it
        Assert.DoesNotContain(diagnostics, d => Is("CUTOUT005", d));
        Assert.DoesNotContain(diagnostics, d => Is("CUTOUT006", d));
        Assert.DoesNotContain(
            generated,
            text => text.Contains("public static partial void Test(", StringComparison.Ordinal)
        );
    }

    [Fact(DisplayName = "A template attribute on a method that is not partial is reported")]
    public void TemplateOnNonPartialMethodIsReported()
    {
        var (diagnostics, generated) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("hello {{ name }}")]
                public static void Test(this StringBuilder builder, string name)
                {
                    builder.Append(name);
                }
            }
            """
        );

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT007", d));
        Assert.NotNull(diagnostic);
        Assert.Contains(
            "it is not partial",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );

        Assert.DoesNotContain(
            generated,
            text => text.Contains("public static partial void Test(", StringComparison.Ordinal)
        );
    }

    [Fact(DisplayName = "Two templates that render to the same file are reported, not crashed on")]
    public void DuplicateGeneratedFileNamesAreReported()
    {
        var (diagnostics, generated) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("hello {{ name }}")]
                public static partial void Test(this StringBuilder builder, string name);

                [Template("goodbye {{ count }}")]
                public static partial void Test(this StringBuilder builder, int count);
            }
            """
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var collisions = diagnostics.Where(d => Is("FB0002", d)).ToList();
        Assert.Equal(2, collisions.Count);
        Assert.Contains(
            "Test.Test.g.cs",
            collisions[0].GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
        Assert.NotEqual(Location.None, collisions[0].Location);

        Assert.Equal(
            1,
            generated.Count(text =>
                text.Contains("public static partial void Test(", StringComparison.Ordinal)
            )
        );

        Assert.DoesNotContain(
            generated,
            text => text.Contains("goodbye", StringComparison.Ordinal)
        );
        Assert.Contains(generated, text => text.Contains("hello ", StringComparison.Ordinal));
    }

    [Fact(
        DisplayName = "An inline template and a file template that render to the same file are reported"
    )]
    public void InlineAndFileTemplatesThatCollideAreReported()
    {
        var (diagnostics, generated) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("hello {{ name }}")]
                public static partial void Test(this StringBuilder builder, string name);

                [FileTemplate]
                public static partial void Test(this StringBuilder builder, int count);
            }
            """,
            [new TestAdditionalFile("greet.txt", SourceText.From("goodbye {{ count }}"))],
            "Test.Test"
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var collision = diagnostics.FirstOrDefault(d => Is("FB0002", d));
        Assert.NotNull(collision);
        Assert.Contains(
            "Test.Test.g.cs",
            collision.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
        Assert.NotEqual(Location.None, collision.Location);

        Assert.Contains(generated, text => text.Contains("hello ", StringComparison.Ordinal));
        Assert.DoesNotContain(
            generated,
            text => text.Contains("goodbye", StringComparison.Ordinal)
        );
    }

    [Fact(DisplayName = "Every file template that cannot be a template is reported")]
    public void EveryFileTemplateShapeFailureIsReported()
    {
        var (diagnostics, generated) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [FileTemplate]
                public static partial void Test(string name);

                [FileTemplate]
                public static partial void Test(int count);
            }
            """,
            [new TestAdditionalFile("greet.txt", SourceText.From("hello {{ name }}"))],
            "Test.Test"
        );

        var shapeFailures = diagnostics.Where(d => Is("CUTOUT007", d)).ToList();
        Assert.Equal(2, shapeFailures.Count);

        foreach (var failure in shapeFailures)
        {
            Assert.NotEqual(Location.None, failure.Location);
        }

        Assert.DoesNotContain(
            generated,
            text => text.Contains("public static partial void Test(", StringComparison.Ordinal)
        );
    }

    [Fact(DisplayName = "A file template that cannot be a template does not hide one that can")]
    public void InvalidFileTemplateOverloadDoesNotHideTheValidOne()
    {
        var (diagnostics, generated) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [FileTemplate]
                public static partial void Test(string name);

                [FileTemplate]
                public static partial void Test(this StringBuilder builder, int count);
            }
            """,
            [new TestAdditionalFile("greet.txt", SourceText.From("hello {{ count }}"))],
            "Test.Test"
        );

        Assert.Contains(
            diagnostics,
            d =>
                Is("CUTOUT007", d)
                && d.GetMessage(CultureInfo.InvariantCulture)
                    .Contains("no this parameter", StringComparison.Ordinal)
        );

        Assert.Contains(
            generated,
            text => text.Contains("public static partial void Test(", StringComparison.Ordinal)
        );
        Assert.Contains(generated, text => text.Contains("hello ", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "A call to a method that does not exist is reported at the template")]
    public void UnresolvedCallIsReported()
    {
        var (diagnostics, generated) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("hello {% call Missing() %}")]
                public static partial void Test(this StringBuilder builder);
            }
            """
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT008", d));
        Assert.NotNull(diagnostic);
        Assert.NotEqual(Location.None, diagnostic.Location);
        Assert.Contains(
            "Missing",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );

        // the template that could not be resolved produces no source
        Assert.DoesNotContain(
            generated,
            text => text.Contains("void Test(this", StringComparison.Ordinal)
        );
    }

    [Fact(DisplayName = "A call to a method that does not take the builder first is reported")]
    public void CallWithWrongFirstParameterIsReported()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("hello {% call Wrong() %}")]
                public static partial void Test(this StringBuilder builder);

                private static void Wrong(int value) { }
            }
            """
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT008", d));
        Assert.NotNull(diagnostic);
        Assert.Contains(
            "StringBuilder",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    [Fact(DisplayName = "A call to an instance method is reported")]
    public void CallToInstanceMethodIsReported()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("hello {% call Helpers.Instance() %}")]
                public static partial void Test(this StringBuilder builder);
            }

            internal class Helpers
            {
                public void Instance(StringBuilder builder) { }
            }
            """
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT008", d));
        Assert.NotNull(diagnostic);
        Assert.Contains(
            "static",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    [Fact(DisplayName = "A file template call that cannot be resolved is located in the file")]
    public void FileTemplateCallIsLocatedInTheFile()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [FileTemplate]
                public static partial void Test(this StringBuilder builder);
            }
            """,
            [new TestAdditionalFile("call.txt", SourceText.From("hello {% call Missing() %}\n"))],
            "Test.Test"
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT008", d));
        Assert.NotNull(diagnostic);
        Assert.NotEqual(Location.None, diagnostic.Location);
        Assert.Contains(
            "call.txt",
            diagnostic.Location.GetLineSpan().Path,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Missing",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    [Fact(DisplayName = "A call that is not a valid C# method call is reported")]
    public void InvalidCallTextIsReported()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("hello {% call Foo-Bar(x) %}")]
                public static partial void Test(this StringBuilder builder, string x);
            }
            """
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT008", d));
        Assert.NotNull(diagnostic);
        Assert.Contains(
            "not a valid C# method call",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    [Fact(DisplayName = "A call whose arguments no overload accepts is reported")]
    public void CallWithUnmatchedArgumentsIsReported()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("hello {% call NeedsMore(x) %}")]
                public static partial void Test(this StringBuilder builder, string x);

                private static void NeedsMore(StringBuilder builder, string a, string b) { }
            }
            """
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT008", d));
        Assert.NotNull(diagnostic);
        Assert.Contains(
            "no overload",
            diagnostic.GetMessage(CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    [Fact(DisplayName = "A call colliding between two static imports is reported")]
    public void CollidingCallIsReported()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;
            using static Left.Helper;
            using static Right.Helper;

            internal static class Test
            {
                [Template("hello {% call Go(x) %}")]
                public static partial void Test(this StringBuilder builder, string x);
            }

            namespace Left
            {
                internal static class Helper
                {
                    internal static void Go(StringBuilder builder, string x) { }
                }
            }

            namespace Right
            {
                internal static class Helper
                {
                    internal static void Go(StringBuilder builder, string x) { }
                }
            }
            """
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var diagnostic = diagnostics.FirstOrDefault(d => Is("CUTOUT008", d));
        Assert.NotNull(diagnostic);
        var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
        Assert.Contains("matches more than one method", message, StringComparison.Ordinal);
        Assert.Contains("Left.Helper.Go", message, StringComparison.Ordinal);
        Assert.Contains("Right.Helper.Go", message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "A call to something that is not a method is reported")]
    public void CallToNonMethodIsReported()
    {
        var (diagnostics, _) = Run(
            """
            using System;
            using System.Text;
            using Cutout;

            internal static class Test
            {
                [Template("{% call FieldName() %}{% call PropertyName() %}{% call Widget() %}")]
                public static partial void Test(this StringBuilder builder);

                private static readonly string FieldName = "";
                private static string PropertyName => "";
            }

            internal class Widget { }
            """
        );

        Assert.DoesNotContain(diagnostics, d => Is("AD0001", d));

        var calls = diagnostics.Where(d => Is("CUTOUT008", d)).ToList();
        Assert.Equal(3, calls.Count);
        Assert.Contains(
            calls,
            d =>
                d.GetMessage(CultureInfo.InvariantCulture)
                    .Contains("field", StringComparison.Ordinal)
        );
        Assert.Contains(
            calls,
            d =>
                d.GetMessage(CultureInfo.InvariantCulture)
                    .Contains("property", StringComparison.Ordinal)
        );
        Assert.Contains(
            calls,
            d =>
                d.GetMessage(CultureInfo.InvariantCulture)
                    .Contains("type", StringComparison.Ordinal)
        );
    }

    private sealed class TemplateMethodOptions(string method) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
            new SingleOption(method);

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) =>
            new SingleOption(method);

        public override AnalyzerConfigOptions GlobalOptions => new SingleOption(method);

        private sealed class SingleOption(string method) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
            {
                if (string.Equals(key, "template_method", StringComparison.Ordinal))
                {
                    value = method;
                    return true;
                }

                value = null;
                return false;
            }
        }
    }
}
