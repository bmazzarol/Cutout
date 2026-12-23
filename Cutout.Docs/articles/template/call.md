# Call Statement

`call` invokes another template method or a plain C# helper. The arguments are
ordinary C# expressions.

## Syntax

```c#
{% call MethodName(arg1, arg2) %}
```

## Example

```c#
[Cutout.Template("Some text before {% call Inner(title) %}")]
public static partial void Outer(this StringBuilder builder, string title);

[Cutout.Template("The product title is {{ title }}")]
public static partial void Inner(this StringBuilder builder, string title);
```

With `title` set to `Awesome Shoes` the builder contains,

```text
Some text before The product title is Awesome Shoes
```

## Plain C# helpers

The target does not have to be a template method. Any `static` method whose
first parameter is the `StringBuilder` the template writes into can be called,
so a helper that renders into the builder directly needs no template of its own
and allocates no intermediate string:

```c#
public static void SafeName(StringBuilder builder, string name)
{
    // appends straight into builder
}
```

```c#
[Cutout.Template("file static class {% call SafeName(target.TypeName) %}")]
public static partial void Render(this StringBuilder builder, Target target);
```

The generated method calls `SafeName(builder, target.TypeName)`.

The whitespace argument is only handed to a Cutout template method, because only
a template method grows the whitespace receiver overload. A plain helper writes
what it writes, and the call site's indentation is not applied to its output;
if the helper must honour the surrounding indentation, make it a template
method.

A target that cannot be called is reported as
[(CUTOUT008)](../rules/CUTOUT008.md) at the call, rather than emitted as a call
the consumer's compiler rejects.

## Nested calls

Calls can nest, and the indentation of the surrounding template is preserved,

```c#
[Cutout.Template("""
    This is an example with a call with leading whitespace,
    ```
        {% call Title(product) %}
    ```
    """)]
public static partial void Outer(this StringBuilder builder, Product product);

[Cutout.Template("""
    The title in two calls,
    {{ product.Title }}
    {{ product.Title.ToLowerInvariant() }}
    """)]
public static partial void Title(this StringBuilder builder, Product product);
```

renders,

````text
This is an example with a call with leading whitespace,
```
    The title in two calls,
    Awesome Shoes
    awesome shoes
```
````
