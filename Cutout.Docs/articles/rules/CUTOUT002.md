# CUTOUT002 - Unusable template attribute

The template attribute is there, but the generator cannot read a template out of
it. The diagnostic is reported on the template method and reads,

```text
CUTOUT002: The template attribute is not usable: <reason>
```

The reasons are:

| Reason | Example |
| --- | --- |
| the attribute has no argument | `[Cutout.Template()]` |
| the argument is not a compile time constant | `[Cutout.Template(GetTemplate())]` |

The template has to be a literal, or a constant, because the generator renders it
at compile time. There is no runtime left to evaluate a method call against.

```c#
internal static class Templates
{
    private static string GetTemplate() => "hello";

    [Cutout.Template(GetTemplate())]
    public static partial void Test(this StringBuilder builder);
}
```

The rest of the file is unaffected. A method with an unusable attribute is
reported and skipped; the methods next to it are generated as usual.
