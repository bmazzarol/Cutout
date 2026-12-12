# CUTOUT005 - Template file names a method that does not exist

An additional file is configured as a template, but the method it points at is
not there. The diagnostic reads,

```text
CUTOUT005: Templates/Greet.txt sets template_method to Templates.Greet, but no
decorated method has that name. Decorated methods: Templates.Wave
```

`template_method` is matched against the fully qualified name of every method
decorated with `[Cutout.FileTemplate]`. Three things usually cause this:

| Cause | Fix |
| --- | --- |
| the name is not fully qualified | write `Namespace.Type.Method`, not `Method` |
| the method was renamed or deleted | update the option, or remove it from the file |
| the method is missing the attribute | add `[Cutout.FileTemplate]` |

```ini
[Templates/Greet.txt]
template_method = Greet        # CUTOUT005
template_method = Templates.Greet  # generates
```

The candidate list in the message is the set of methods Cutout actually found,
which is usually enough to spot the typo without opening the source file. The
squiggle is drawn on the `template_method` line in the offending file.
