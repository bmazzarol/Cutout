# CUTOUT007 - Template attribute on a method that cannot be a template

A method carries `[Cutout.Template]` or `[Cutout.FileTemplate]`, but the method
is not shaped like a template. Cutout can only generate a body for a method that
is `static`, returns `void`, is `partial`, and takes the receiver as a `this`
parameter. The diagnostic reads,

```text
Templates.Greet(7,5): error CUTOUT007: Templates.Greet is decorated with
[Template], but a Cutout template is a static void partial method whose first
parameter is this: it does not return void
```

The squiggle is drawn on the attribute itself, because that is the part the
author wrote and expected to do something.

The rule exists because the generator used to filter these methods out. The
attribute was there, the template was written, and nothing was generated - the
method stayed `partial` and the compiler complained about a missing body a
dozen lines later.

| Cause | Fix |
| --- | --- |
| the method returns something | return `void` and write into the receiver |
| the method is not `partial` | mark it `partial` and let Cutout write the body |
| the method is not `static` | make it `static` |
| there is no `this` parameter | add one as the first parameter |
| `this` is not the first parameter | move it to the front |

```c#
// not a template: Cutout has nowhere to put the rendered text
[Template("hello {{ name }}")]
public static partial string Greet(string name);

// a template
[Template("hello {{ name }}")]
public static partial void Greet(this StringBuilder builder, string name);
```
