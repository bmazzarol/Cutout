using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SF = Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Cutout.Tests;

public static class TemplateMethodDetailsTests
{
    private static TemplateMethodDetails BuildDetails(string source, string template)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var compilation = CSharpCompilation.Create(
            "identity",
            new[] { tree },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );
        var model = compilation.GetSemanticModel(tree);

        var method = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First();
        var symbol = model.GetDeclaredSymbol(method)!;

        return new TemplateMethodDetails(
            Namespace: symbol.ContainingNamespace?.ToDisplayString(),
            Usings: SF.List(
                tree.GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>().ToList()
            ),
            ClassDetails: new ClassDetails(symbol.ContainingType.Name, symbol.ContainingType),
            MethodDetails: new MethodDetails(method.Identifier.Text, method, symbol),
            AttributeDetails: new TemplateAttributeParts(template, [], method)
        );
    }

    [Fact(DisplayName = "Two independently parsed identical templates compare equal")]
    public static void IdenticalContentIsEqualDespiteFreshSyntaxAndSymbols()
    {
        const string source = """
            using System.Text;
            public static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, string name);
            }
            """;

        var a = BuildDetails(source, "Hello {{ name }}");
        var b = BuildDetails(source, "Hello {{ name }}");

        Assert.True(a.Equals(b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact(DisplayName = "A template text change is detected")]
    public static void TemplateChangeIsDetected()
    {
        const string source = """
            using System.Text;
            public static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, string name);
            }
            """;

        var a = BuildDetails(source, "Hello {{ name }}");
        var b = BuildDetails(source, "Hi {{ name }}");

        Assert.False(a.Equals(b));
    }

    [Fact(DisplayName = "A parameter type change is detected")]
    public static void ParameterTypeChangeIsDetected()
    {
        var a = BuildDetails(
            """
            using System.Text;
            public static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, string name);
            }
            """,
            "Hello {{ name }}"
        );
        var b = BuildDetails(
            """
            using System.Text;
            public static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, int name);
            }
            """,
            "Hello {{ name }}"
        );

        Assert.False(a.Equals(b));
    }

    [Fact(DisplayName = "A class accessibility change is detected")]
    public static void AccessibilityChangeIsDetected()
    {
        var a = BuildDetails(
            """
            using System.Text;
            public static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, string name);
            }
            """,
            "Hello {{ name }}"
        );
        var b = BuildDetails(
            """
            using System.Text;
            internal static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, string name);
            }
            """,
            "Hello {{ name }}"
        );

        Assert.False(a.Equals(b));
    }

    [Fact(DisplayName = "A method accessibility change is detected")]
    public static void MethodAccessibilityChangeIsDetected()
    {
        var a = BuildDetails(
            """
            using System.Text;
            public static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, string name);
            }
            """,
            "Hello {{ name }}"
        );
        var b = BuildDetails(
            """
            using System.Text;
            public static partial class Test
            {
                internal static partial void Hello(this StringBuilder builder, string name);
            }
            """,
            "Hello {{ name }}"
        );

        Assert.False(a.Equals(b));
    }

    [Fact(DisplayName = "A parameter name change is detected")]
    public static void ParameterNameChangeIsDetected()
    {
        var a = BuildDetails(
            """
            using System.Text;
            public static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, string name);
            }
            """,
            "Hello {{ name }}"
        );
        var b = BuildDetails(
            """
            using System.Text;
            public static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, string other);
            }
            """,
            "Hello {{ name }}"
        );

        Assert.False(a.Equals(b));
    }

    [Fact(DisplayName = "A namespace change is detected")]
    public static void NamespaceChangeIsDetected()
    {
        var a = BuildDetails(
            """
            using System.Text;
            namespace Outer
            {
                public static partial class Test
                {
                    public static partial void Hello(this StringBuilder builder, string name);
                }
            }
            """,
            "Hello {{ name }}"
        );
        var b = BuildDetails(
            """
            using System.Text;
            namespace Inner
            {
                public static partial class Test
                {
                    public static partial void Hello(this StringBuilder builder, string name);
                }
            }
            """,
            "Hello {{ name }}"
        );

        Assert.False(a.Equals(b));
    }

    [Fact(DisplayName = "A using change is detected")]
    public static void UsingChangeIsDetected()
    {
        var a = BuildDetails(
            """
            using System.Text;
            public static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, string name);
            }
            """,
            "Hello {{ name }}"
        );
        var b = BuildDetails(
            """
            using System;
            using System.Text;
            public static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, string name);
            }
            """,
            "Hello {{ name }}"
        );

        Assert.False(a.Equals(b));
    }

    [Fact(DisplayName = "Reordered and duplicated usings compare equal")]
    public static void ReorderedUsingsAreEqual()
    {
        var a = BuildDetails(
            """
            using System.Text;
            using System;
            public static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, string name);
            }
            """,
            "Hello {{ name }}"
        );
        var b = BuildDetails(
            """
            using System;
            using System.Text;
            using System;
            public static partial class Test
            {
                public static partial void Hello(this StringBuilder builder, string name);
            }
            """,
            "Hello {{ name }}"
        );

        Assert.True(a.Equals(b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }
}
