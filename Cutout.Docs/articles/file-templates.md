# Templates in external files

A template in an attribute is convenient until it is long. Cutout can render a
template from an additional file instead, which keeps the template readable and
leaves the C# file alone.

Mark the method with `[Cutout.FileTemplate]`, ship the template as an
`AdditionalFiles` item, and point the file at the method in `.editorconfig`:

```csharp
using Cutout;

public static partial class Templates
{
    [Cutout.FileTemplate]
    public static partial void Greet(this StringBuilder builder, string name);
}
```

```xml
<ItemGroup>
  <AdditionalFiles Include="Templates/Greet.txt" />
</ItemGroup>
```

```ini
[Templates/Greet.txt]
template_method = Templates.Greet
```

The name in `template_method` is the fully qualified method name: namespace,
type, method. The template sees the method's parameters exactly the same way an
inline template does.

## When the pairing is wrong

The two halves have to match. Cutout reports the mismatch instead of quietly
generating nothing:

- [CUTOUT005](rules/CUTOUT005.md) - the file names a method that is not
  decorated with `[Cutout.FileTemplate]`
- [CUTOUT006](rules/CUTOUT006.md) - the method is decorated, but no file has
  `template_method` set to it

Additional files that say nothing about `template_method` are ignored. Additional
files are shared with every generator in the compilation, so a file belonging to
another generator is not a cutout template and is not reported.
