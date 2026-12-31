using Microsoft.CodeAnalysis;

namespace Cutout;

/// <summary>
/// Every diagnostic Cutout can report, so a template that cannot be generated
/// points at the code that caused it instead of crashing the generator with
/// AD0001.
/// </summary>
internal static class Descriptors
{
    private const string Category = "Cutout";

    /// <summary>
    /// The template could not be lexed or parsed.
    /// </summary>
    internal static readonly DiagnosticDescriptor TemplateParseFailure = new(
        "CUTOUT001",
        "Template parsing error",
        "Failed to parse the template for {0}.{1}: {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// The template attribute is missing, has no argument, or the argument is
    /// not a compile time constant.
    /// </summary>
    internal static readonly DiagnosticDescriptor TemplateAttributeFailure = new(
        "CUTOUT002",
        "Template attribute error",
        "The template attribute is not usable: {0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// The declared symbol of a template method could not be resolved.
    /// </summary>
    internal static readonly DiagnosticDescriptor MethodResolutionFailure = new(
        "CUTOUT003",
        "Template method resolution error",
        "Could not resolve the method behind the template attribute",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// A stage of the generator threw something it should not have.
    /// </summary>
    internal static readonly DiagnosticDescriptor GeneratorFailure = new(
        "CUTOUT004",
        "Generator failure",
        "The Cutout generator failed while rendering {0}.{1}: {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// An additional file sets <c>template_method</c> to a method that is not
    /// decorated with <c>FileTemplateAttribute</c>.
    /// </summary>
    internal static readonly DiagnosticDescriptor TemplateConfigFailure = new(
        "CUTOUT005",
        "Template configuration error",
        "{0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// A method decorated with <c>FileTemplateAttribute</c> has no additional
    /// file configured to supply its template.
    /// </summary>
    internal static readonly DiagnosticDescriptor MissingTemplateFile = new(
        "CUTOUT006",
        "Missing template file",
        "{0}",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    /// <summary>
    /// A method decorated with a Cutout template attribute is not the shape a
    /// template can be generated from.
    /// </summary>
    internal static readonly DiagnosticDescriptor TemplateMethodShapeFailure = new(
        "CUTOUT007",
        "Template attribute on a method that cannot be a template",
        "{0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// A <c>{% call %}</c> statement names a target a template cannot call:
    /// the name resolves to nothing, to something that is not a method, or to
    /// a method that is not static or does not take the builder first.
    /// </summary>
    internal static readonly DiagnosticDescriptor TemplateCallFailure = new(
        "CUTOUT008",
        "Template call error",
        "{0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );
}
