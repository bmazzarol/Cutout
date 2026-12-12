# CUTOUT004 - Generator failure

A stage of the generator threw something it should not have. The diagnostic is
reported on the template method and reads,

```text
CUTOUT004: The Cutout generator failed while rendering Templates.Test: <reason>
```

Before the generator ran on a template method, an exception anywhere in the
pipeline became `AD0001 The generator ... failed with an uncaught exception`,
with no location and no way to tell which method caused it. Now the failing
method is named, the location is the method itself, and the other methods in the
file still generate.

There is nothing in your code to fix here. CUTOUT004 is Cutout telling you it
has a bug: open an issue with the template that triggered it.
