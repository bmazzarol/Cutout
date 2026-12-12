# CUTOUT003 - Template method could not be resolved

The generator found a template attribute, but the semantic model had no method
symbol behind it.

To generate a method, Cutout needs the symbol for it: the name, the containing
type, the namespace. When the semantic model returns nothing for a declaration
that carries the attribute, the generator reports CUTOUT003 on that declaration
and skips it, rather than emitting code for a method it cannot name.

This is a guard. It exists so a bad declaration produces a diagnostic on the
declaration instead of an `AD0001` on the whole compilation. If you get
CUTOUT003 on a declaration that looks correct, that is a Cutout bug: open an
issue with the declaration and its template.
