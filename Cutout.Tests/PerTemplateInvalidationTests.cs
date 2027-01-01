using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Cutout.Tests.Extensions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Cutout.Tests;

/// <summary>
/// Pins per-template invalidation: a driver rerun re-renders only the
/// templates whose value changed. The render counts come from the compile-time
/// detective, which exists only in this build of the generator.
/// </summary>
public sealed class PerTemplateInvalidationTests
{
    private const int TemplateCount = 10;

    private static string BuildSource()
    {
        var methods = string.Concat(
            Enumerable
                .Range(0, TemplateCount)
                .Select(index =>
                    $$"""

                    [FileTemplate]
                    public static partial void M{{index}}(this StringBuilder builder, string text);
                    """
                )
        );

        return $$"""
            using System.Text;
            using Cutout;

            internal static class Test
            {
                {{methods}}
            }
            """;
    }

    private static ImmutableArray<AdditionalText> BuildFiles(
        int? editedIndex = null,
        string? editedText = null
    )
    {
        return
        [
            .. Enumerable
                .Range(0, TemplateCount)
                .Select(index => new TestAdditionalFile(
                    $"M{index}.txt",
                    SourceText.From(
                        index == editedIndex ? editedText ?? string.Empty : $"{{{{ text }}}}"
                    )
                )),
        ];
    }

    private sealed class TemplateMethodOptions : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) =>
            textFile.Path.EndsWith(".txt", StringComparison.Ordinal)
                ? new SingleOption(
                    $"Test.{System.IO.Path.GetFileNameWithoutExtension(textFile.Path)}"
                )
                : Empty;

        public override AnalyzerConfigOptions GlobalOptions => Empty;

        private static readonly AnalyzerConfigOptions Empty = new SingleOption(null);

        private sealed class SingleOption(string? method) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
            {
                if (
                    method is not null
                    && string.Equals(key, "template_method", StringComparison.Ordinal)
                )
                {
                    value = method;
                    return true;
                }

                value = null;
                return false;
            }
        }
    }

    private static CSharpCompilation BuildCompilation()
    {
        return CSharpCompilation.Create(
            "name",
            [CSharpSyntaxTree.ParseText(BuildSource())],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(TemplateAttribute).Assembly.Location),
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );
    }

    [Fact(DisplayName = "Case1: a rerun with no change renders nothing")]
    public void Case1()
    {
        var detective = new RenderDetective();
        var compilation = BuildCompilation();
        var options = new TemplateMethodOptions();
        var cancellationToken = TestContext.Current.CancellationToken;

        var driver = CSharpGeneratorDriver
            .Create(new TemplateSourceGenerator(detective))
            .AddAdditionalTexts(BuildFiles())
            .WithUpdatedAnalyzerConfigOptions(options)
            .RunGenerators(compilation, cancellationToken);

        Assert.Equal(TemplateCount, detective.Count);

        driver.RunGenerators(compilation, cancellationToken);

        Assert.Equal(TemplateCount, detective.Count);
    }

    [Fact(DisplayName = "Case2: editing one template file re-renders only that template")]
    public void Case2()
    {
        var detective = new RenderDetective();
        var compilation = BuildCompilation();
        var options = new TemplateMethodOptions();
        var cancellationToken = TestContext.Current.CancellationToken;

        var driver = CSharpGeneratorDriver
            .Create(new TemplateSourceGenerator(detective))
            .AddAdditionalTexts(BuildFiles())
            .WithUpdatedAnalyzerConfigOptions(options)
            .RunGenerators(compilation, cancellationToken);

        Assert.Equal(TemplateCount, detective.Count);

        var result = driver
            .ReplaceAdditionalTexts(BuildFiles(3, "edited {{ text }}"))
            .RunGenerators(compilation, cancellationToken);

        Assert.Equal(TemplateCount + 1, detective.Count);
        Assert.Equal("Test.M3", detective.Rendered[^1]);
        Assert.Contains(
            result.GetRunResult().Results.SelectMany(run => run.GeneratedSources),
            source => source.SourceText.ToString().Contains("edited ", StringComparison.Ordinal)
        );
    }
}
