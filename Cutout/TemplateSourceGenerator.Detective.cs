#if CUTOUT_DETECTIVE

namespace Cutout;

public sealed partial class TemplateSourceGenerator
{
    private readonly RenderDetective? _detective;

    /// <summary>
    /// Constructs the generator without a detective, the shape the compiler
    /// instantiates from the [Generator] attribute.
    /// </summary>
    public TemplateSourceGenerator() { }

    internal TemplateSourceGenerator(RenderDetective detective)
    {
        _detective = detective;
    }
}

/// <summary>
/// Names and counts the templates the generator renders, so a driver run can
/// be pinned to the templates it actually re-rendered. An observation covers
/// every template the driver asked the generator to render, including a
/// duplicate whose source is suppressed. The whole type is compiled out of
/// every build that does not define CUTOUT_DETECTIVE: only the test project
/// turns it on, and user-facing generator use carries none of the plumbing.
/// </summary>
internal sealed class RenderDetective
{
    private readonly List<string> _rendered = [];

    /// <summary>
    /// How many templates have been rendered, across every driver run of the
    /// generator instance observing them.
    /// </summary>
    public int Count => _rendered.Count;

    /// <summary>
    /// The class-and-method names of the rendered templates, in render order.
    /// </summary>
    public IReadOnlyList<string> Rendered => _rendered;

    internal void Observe(string classNameAndMethodName)
    {
        _rendered.Add(classNameAndMethodName);
    }
}

#endif
