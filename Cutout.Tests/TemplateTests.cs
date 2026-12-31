using System.Diagnostics.CodeAnalysis;
using System.Text;
using Cutout.Tests.Extensions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Cutout.Tests;

public static partial class Examples
{
    [Template("This is a very simple example")]
    public static partial void Test(this StringBuilder builder);

    [Template("This is a more complex example with a parameter: {{ param }}")]
    public static partial void TestWithParameter(this StringBuilder builder, int param);

    [Template(
        "This is a more complex example with a parameter {{ param }} and a second parameter {{ param2 }}"
    )]
    public static partial void TestWithTwoParameters(
        this StringBuilder builder,
        int param,
        string param2
    );

    public readonly record struct SomeModel(int Value, string Text);

    [Template(
        "This is a more complex example with a parameter {{ model.Value }} and a second parameter {{ model.Text }}"
    )]
    public static partial void TestWithModel(this StringBuilder builder, SomeModel model);

    private const string ExampleTemplate = """
        This is an example of a template that is defined in a constant string.

        It has a conditional block,

        {% if model.Value > 0 -%}
        The result is positive.
        {%- else -%}
        The result is negative.
        {%- end -%}

        And " is escaped.
        """;

    [Template(ExampleTemplate)]
    public static partial void TestWithConstantTemplate(
        this StringBuilder builder,
        SomeModel model
    );

    [FileTemplate]
    public static partial void TestWithFileTemplate(this StringBuilder builder, string name);

    // A receiver named anything other than builder used to generate a body
    // writing to builder, which failed with CS8801 when an unrelated local
    // of that name was in scope.
    [Template("Hello, {{ name }}!")]
    public static partial void RenamedReceiver(this StringBuilder sb, string name);

    [FileTemplate]
    public static partial void RenamedFileReceiver(this StringBuilder sb, string name);
}

public class TemplateTests
{
    [Fact(DisplayName = "A simple example can be rendered into a string")]
    public void Case1()
    {
        var builder = new StringBuilder();
        builder.Test();
        Assert.Equal("This is a very simple example", builder.ToString());
    }

    [Fact(DisplayName = "Case1 produces the expected source")]
    public Task Case1a() =>
        """
            [Template("This is a very simple example")]
            public static partial void Test(this StringBuilder builder);
            """.VerifyTemplate();

    [Fact(DisplayName = "A example with a parameter can be rendered into a string")]
    public void Case2()
    {
        var builder = new StringBuilder();
        builder.TestWithParameter(42);
        Assert.Equal("This is a more complex example with a parameter: 42", builder.ToString());
    }

    [Fact(DisplayName = "Case2 produces the expected source")]
    public Task Case2a() =>
        """
            [Template("This is a more complex example with a parameter: {{ param }}")]
            public static partial void TestWithParameter(this StringBuilder builder, int param);
            """.VerifyTemplate();

    [Fact(DisplayName = "A example with two parameters can be rendered into a string")]
    public void Case3()
    {
        var builder = new StringBuilder();
        builder.TestWithTwoParameters(42, "Hello, World!");
        Assert.Equal(
            "This is a more complex example with a parameter 42 and a second parameter Hello, World!",
            builder.ToString()
        );
    }

    [Fact(DisplayName = "Case3 produces the expected source")]
    public Task Case3a() =>
        """
            [Template(
                "This is a more complex example with a parameter {{ param }} and a second parameter {{ param2 }}"
            )]
            public static partial void TestWithTwoParameters(
                this StringBuilder builder,
                int param,
                string param2
            );
            """.VerifyTemplate();

    [Fact(DisplayName = "A example with a model can be rendered into a string")]
    public void Case4()
    {
        var builder = new StringBuilder();
        builder.TestWithModel(new Examples.SomeModel(42, "Hello, World!"));
        Assert.Equal(
            "This is a more complex example with a parameter 42 and a second parameter Hello, World!",
            builder.ToString()
        );
    }

    [Fact(DisplayName = "Case4 produces the expected source")]
    public Task Case4a() =>
        """
            public readonly record struct SomeModel(int Value, string Text);

            [Template(
                "This is a more complex example with a parameter {{ model.Value }} and a second parameter {{ model.Text }}"
            )]
            public static partial void TestWithModel(this StringBuilder builder, SomeModel model);
            """.VerifyTemplate();

    [Fact(DisplayName = "A example with a constant template can be rendered into a string")]
    public void Case5()
    {
        var builder = new StringBuilder();
        builder.TestWithConstantTemplate(new Examples.SomeModel(42, "Hello, World!"));
        Assert.Equal(
            """
            This is an example of a template that is defined in a constant string.

            It has a conditional block,

            The result is positive.And " is escaped.
            """,
            builder.ToString()
        );
    }

    [Fact(DisplayName = "Case5 produces the expected source")]
    public Task Case5a() =>
        """
            private const string ExampleTemplate = @"This is an example of a template that is defined in a constant string.

            {% if model.Value > 0 -%}
            The result is positive.
            {%- else -%}
            The result is negative.
            {%- end -%}
            ";

            [Template(ExampleTemplate)]
            public static partial void TestWithConstantTemplate(
                this StringBuilder builder,
                SomeModel model
            );
            """.VerifyTemplate();

    [Fact(DisplayName = "A file template can be used")]
    public void Case6()
    {
        var builder = new StringBuilder();
        builder.TestWithFileTemplate("Ben");
        Assert.Equal(
            """
            # Hello Ben

            This is a test!

            """,
            builder.ToString()
        );
    }

    [Fact(DisplayName = "Case6 produces the expected source")]
    public Task Case6a() =>
        """
            [Template("this is a child part from {{ name }}")]
            public static partial void childPart(this StringBuilder builder, string name);

            [FileTemplate]
            public static partial void TestWithFileTemplate(this StringBuilder builder, string name);
            """.VerifyTemplate(
            [
                new TestAdditionalFile(
                    "test.txt",
                    SourceText.From(
                        """
                        {% var containsBen = name.Contains("Ben") %}
                        # Hello {{ name }}

                        This is a test!

                        {% if containsBen -%}
                        Hang in there baby!
                        {%- end -%}

                            {% call childPart(name) -%}

                        """
                    )
                ),
            ],
            generatorDriver =>
                generatorDriver.WithUpdatedAnalyzerConfigOptions(
                    new TestAnalyzerConfigOptionsProvider("Test.TestWithFileTemplate")
                )
        );

    [Fact(DisplayName = "A receiver parameter named other than builder renders into it")]
    public void Case7()
    {
        var sb = new StringBuilder();
        sb.RenamedReceiver("world");
        Assert.Equal("Hello, world!", sb.ToString());
    }

    [Fact(DisplayName = "Case7 produces the expected source")]
    public Task Case7a() =>
        """
            [Template("Hello, {{ name }}!")]
            public static partial void RenamedReceiver(this StringBuilder sb, string name);
            """.VerifyTemplate();

    [Fact(DisplayName = "A file template with a receiver named other than builder renders into it")]
    public void Case8()
    {
        var sb = new StringBuilder();
        sb.RenamedFileReceiver("Ben");
        Assert.Equal("# Renamed Ben\n", sb.ToString());
    }

    [Fact(DisplayName = "Case8 produces the expected source")]
    public Task Case8a() =>
        """
            [FileTemplate]
            public static partial void RenamedFileReceiver(this StringBuilder sb, string name);
            """.VerifyTemplate(
            [new TestAdditionalFile("renamed.txt", SourceText.From("# Renamed {{ name }}"))],
            generatorDriver =>
                generatorDriver.WithUpdatedAnalyzerConfigOptions(
                    new TestAnalyzerConfigOptionsProvider("Test.RenamedFileReceiver")
                )
        );

    private sealed class TestAnalyzerConfigOptionsProvider(string methodName)
        : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
            throw new NotSupportedException();

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) =>
            new TestAnalyzerConfigOptions(methodName);

        public override AnalyzerConfigOptions GlobalOptions => throw new NotSupportedException();

        private sealed class TestAnalyzerConfigOptions(string methodName) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
            {
                if (string.Equals(key, "template_method", StringComparison.Ordinal))
                {
                    value = methodName;
                    return true;
                }

                value = null;
                return false;
            }
        }
    }
}
