using System.Text;
using Cutout.Tests.Extensions;

namespace Cutout.Tests;

public static partial class CallTemplates
{
    public sealed record Product(string Title);

    private const string CallExample1 = "Some text before {% call Case2(product.Title) %}";

    [Template(CallExample1)]
    public static partial void Case1(this StringBuilder builder, Product product);

    private const string CallExample2 = "The product title is {{ title }}";

    [Template(CallExample2)]
    public static partial void Case2(this StringBuilder builder, string title);

    private const string CallExample3 = """
        This is an example with a call with leading whitespace,
        ```
            {% call Case4(product) %}
        ```
        """;

    [Template(CallExample3)]
    public static partial void Case3(this StringBuilder builder, Product product);

    private const string CallExample4 = """
        The title in two calls,
        {{ product.Title }}
        {{ product.Title.ToLowerInvariant() }}
        """;

    [Template(CallExample4)]
    public static partial void Case4(this StringBuilder builder, Product product);

    [Template(
        """
            This is an example more than one level of nesting,

                {% call Case3(product) %}
            """
    )]
    public static partial void Case5(this StringBuilder builder, Product product);

    // A plain C# helper, not a template: it appends straight into the builder,
    // and Cutout calls it without allocating the string a string returning
    // helper would hand back.
    internal static void SafeName(StringBuilder builder, string name)
    {
        for (var i = 0; i < name.Length; i++)
        {
            var character = name[i];
            builder.Append(char.IsLetterOrDigit(character) || character == '_' ? character : '_');
        }
    }

    private const string CallExample6 = "class {% call SafeName(product.Title) %}";

    [Template(CallExample6)]
    public static partial void Case6(this StringBuilder builder, Product product);

    private const string CallExample7 = """
        An indented call,
        ```
            {% call SafeName(product.Title) %}
        ```
        """;

    [Template(CallExample7)]
    public static partial void Case7(this StringBuilder builder, Product product);

    private const string CallExample8 =
        "{% if useFirst %}{% call SafeName(first) %}{% else %}{% call SafeName(second) %}{% end %}";

    [Template(CallExample8)]
    public static partial void Case8(
        this StringBuilder builder,
        bool useFirst,
        string first,
        string second
    );
}

public sealed class CallStatementTests
{
    [Fact(DisplayName = "A call statement can used")]
    public void Case1()
    {
        var builder = new StringBuilder();
        builder.Case1(new CallTemplates.Product("Awesome Shoes"));
        Assert.Equal("Some text before The product title is Awesome Shoes", builder.ToString());
    }

    [Fact(DisplayName = "Case1 produces the expected source")]
    public Task Case1a() =>
        """
            [Template("Some text before {% call Case2(product) %}")]
            public static partial void Test(this StringBuilder builder, string product);

            [Template("The product is {{ product }}")]
            public static partial void Case2(this StringBuilder builder, string product);
            """.VerifyTemplate();

    [Fact(DisplayName = "A call argument with a comma inside an interpolation hole is preserved")]
    public Task Case1b() =>
        """
            [Template("{% call Case2($\"{new { Value = \"a,b\" } }\") %}")]
            public static partial void Test(this StringBuilder builder);

            [Template("The value is {{ value }}")]
            public static partial void Case2(this StringBuilder builder, string value);
            """.VerifyTemplate();

    [Fact(DisplayName = "A call statement with leading whitespace can used")]
    public void Case2()
    {
        var builder = new StringBuilder();
        builder.Case3(new CallTemplates.Product("Awesome Shoes"));
        Assert.Equal(
            """
            This is an example with a call with leading whitespace,
            ```
                The title in two calls,
                Awesome Shoes
                awesome shoes
            ```
            """,
            builder.ToString()
        );
    }

    [Fact(DisplayName = "A nested call statement with leading whitespace can used")]
    public void Case3()
    {
        var builder = new StringBuilder();
        builder.Case5(new CallTemplates.Product("Awesome Shoes"));
        Assert.Equal(
            """
            This is an example more than one level of nesting,

                This is an example with a call with leading whitespace,
                ```
                    The title in two calls,
                    Awesome Shoes
                    awesome shoes
                ```
            """,
            builder.ToString()
        );
    }

    [Fact(DisplayName = "A plain C# helper can be called from a template")]
    public void Case6()
    {
        var builder = new StringBuilder();
        builder.Case6(new CallTemplates.Product("Awesome Shoes"));
        Assert.Equal("class Awesome_Shoes", builder.ToString());
    }

    [Fact(
        DisplayName = "A plain C# helper called with leading whitespace is not handed the whitespace"
    )]
    public void Case7()
    {
        var builder = new StringBuilder();
        builder.Case7(new CallTemplates.Product("Awesome Shoes"));
        Assert.Equal(
            """
            An indented call,
            ```
                Awesome_Shoes
            ```
            """,
            builder.ToString()
        );
    }

    [Fact(DisplayName = "A call nested in a conditional can be used")]
    public void Case8()
    {
        var builder = new StringBuilder();
        builder.Case8(true, "a b", "c d");
        Assert.Equal("a_b", builder.ToString());

        builder.Clear();
        builder.Case8(false, "a b", "c-d");
        Assert.Equal("c_d", builder.ToString());
    }

    [Fact(DisplayName = "Case6 produces the expected source")]
    public Task Case6a() =>
        """
            [Template("class {% call SafeName(product) %}")]
            public static partial void Test(this StringBuilder builder, string product);

            internal static void SafeName(StringBuilder builder, string name)
            {
                builder.Append(name);
            }
            """.VerifyTemplate();

    [Fact(
        DisplayName = "A plain helper called with leading whitespace produces the expected source"
    )]
    public Task Case7a() =>
        """
            [Template(@"An indented call,
            ```
                {% call SafeName(product) %}
            ```")]
            public static partial void Test(this StringBuilder builder, string product);

            internal static void SafeName(StringBuilder builder, string name)
            {
                builder.Append(name);
            }
            """.VerifyTemplate();

    [Fact(DisplayName = "A user method with the probe's name does not break call resolution")]
    public Task UserMethodNamedLikeProbeResolves() =>
        """
            [Template("hello {% call Helper(x) %}")]
            public static partial void Test(this StringBuilder builder, string x);

            internal static void Helper(StringBuilder builder, string x)
            {
                builder.Append(x);
            }

            // A user member that collides with the name Cutout gives its probe.
            // Resolution finds the probe by its marker, not by the name.
            internal static void __CutoutCallProbe() { }
            """.VerifyTemplate();

    [Fact(
        DisplayName = "A template overload beside a same-named helper keeps the whitespace dispatch"
    )]
    public Task TemplateOverloadKeepsWhitespaceDispatch() =>
        """
            [Template(@"hello
                {% call Foo(product) %}")]
            public static partial void Test(this StringBuilder builder, string product);

            [Template("the object is {{ value }}")]
            public static partial void Foo(this StringBuilder builder, object value);

            internal static void Foo(StringBuilder builder, string value)
            {
                builder.Append(value);
            }
            """.VerifyTemplate();

    [Fact(
        DisplayName = "A call from a template method whose receiver is named other than builder resolves"
    )]
    public Task RenamedReceiverCallResolves() =>
        """
            [Template("hello {% call Helper(x) %}")]
            public static partial void Test(this StringBuilder sb, string x);

            // The helper keeps its own parameter name; only the receiver
            // parameter of the template method carries the author's name.
            internal static void Helper(StringBuilder builder, string x)
            {
                builder.Append(x);
            }
            """.VerifyTemplate();
}
