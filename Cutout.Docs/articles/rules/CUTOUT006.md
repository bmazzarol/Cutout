# CUTOUT006 - Decorated method has no template file

A method is decorated with `[Cutout.FileTemplate]`, but no additional file names
it. The diagnostic is reported on the method and reads,

```text
CUTOUT006: Templates.Greet is decorated with [FileTemplateAttribute] but no
additional file has template_method set to it
```

The method generates nothing, which before this rule was silent: the attribute
was there, the template was not, and the missing method body simply never
appeared.

Fix it by supplying the template, or by dropping the attribute:

```xml
<ItemGroup>
  <AdditionalFiles Include="Templates/Greet.txt" />
</ItemGroup>
```

```ini
[Templates/Greet.txt]
template_method = Templates.Greet
```

The rule is a warning rather than an error, because a decorated method with no
template is sometimes work in progress rather than a mistake.
