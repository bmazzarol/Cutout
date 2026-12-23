# CUTOUT008 - Template call error

A `{% call %}` statement names a target a template cannot call. The diagnostic
reads,

```text
Templates.Render(4,13): error CUTOUT008: no method named 'SafeName' that a
template can call could be resolved
```

The generator resolves every call against the semantic model of the template
method, so the name is looked up the way the generated code will look it up:
members of the containing type, the enclosing namespace, the file's usings and
`using static` imports. A target is callable when it is a `static` method whose
first parameter is the `StringBuilder` the template writes into.

| Cause | Fix |
| --- | --- |
| no method with that name is in scope | add a using for its namespace, or qualify the name |
| the name resolves to a field, property or type | call a method |
| the method is not `static` | make it `static` |
| the first parameter is not the builder | take the `StringBuilder` as the first parameter |
| no overload accepts the arguments | match the argument list to one overload |

A template in an additional file is squiggled at the call itself; an inline
template is reported on the attribute the template was written on.

```c#
// not callable: an instance method, and no builder parameter
public void SafeName(string name) { }

// callable: static, builder first
public static void SafeName(StringBuilder builder, string name) { }
```

The rule exists because the call was emitted verbatim before. A call to a plain
C# helper compiled in the non-whitespace variant and failed with CS1501 in the
whitespace variant, where the call grew a `whitespace` argument the helper had
no overload for; a call to a name that did not exist failed in both. The
diagnostic names the problem at the call, and the renderer now hands the
whitespace argument only to a Cutout template method, the only target that grows
that overload.
