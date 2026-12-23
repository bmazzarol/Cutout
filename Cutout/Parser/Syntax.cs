namespace Cutout;

internal abstract record Syntax
{
    private Syntax() { }

    internal sealed record RawText(TokenList Value) : Syntax
    {
        public bool ContainsNewLine => Value.Exists(static x => x.Type == TokenType.Newline);

        /// <summary>
        /// Returns the leading whitespace if it exists and the previous token is a newline
        /// </summary>
        /// <param name="leadingWhitespace">leading whitespace token if it exists</param>
        /// <returns>>true if leading whitespace exists, otherwise false</returns>
        public bool TryGetLeadingWhitespace(out Token? leadingWhitespace)
        {
            leadingWhitespace = null;
            var count = Value.Count;
            if (count == 0 || Value[count - 1].Type != TokenType.Whitespace)
            {
                return false;
            }

            if (count < 2 || Value[count - 2].Type != TokenType.Newline)
            {
                return false;
            }

            leadingWhitespace = Value[count - 1];
            return true;
        }
    }

    internal sealed record RenderableExpression(TokenList Value) : Syntax;

    internal abstract record WrappingExpressionsStatement(IReadOnlyList<Syntax> Expressions)
        : Syntax;

    internal abstract record ConditionalStatement(
        TokenList Condition,
        IReadOnlyList<Syntax> Expressions
    ) : WrappingExpressionsStatement(Expressions);

    internal sealed record IfStatement(
        TokenList Condition,
        IReadOnlyList<Syntax> Expressions,
        IReadOnlyList<ElseIfStatement>? ElseIfs = null,
        ElseStatement? Else = null
    ) : ConditionalStatement(Condition, Expressions);

    internal sealed record ElseIfStatement(TokenList Condition, IReadOnlyList<Syntax> Expressions)
        : ConditionalStatement(Condition, Expressions);

    internal sealed record ElseStatement(IReadOnlyList<Syntax> Expressions)
        : WrappingExpressionsStatement(Expressions);

    internal sealed record ForStatement(TokenList Condition, IReadOnlyList<Syntax> Expressions)
        : ConditionalStatement(Condition, Expressions);

    internal sealed record ForeachStatement(TokenList Condition, IReadOnlyList<Syntax> Expressions)
        : ConditionalStatement(Condition, Expressions);

    internal sealed record WhileStatement(TokenList Condition, IReadOnlyList<Syntax> Expressions)
        : ConditionalStatement(Condition, Expressions);

    internal sealed record VarStatement(TokenList Assignment) : Syntax;

    /// <summary>
    /// A <c>{% call %}</c> statement. The offsets locate the call inside the
    /// template text so a resolution failure can be reported at the call itself
    /// when the template lives in a file.
    /// </summary>
    internal sealed record CallStatement(string Name, string Arguments, int Start, int End) : Syntax
    {
        /// <summary>
        /// What resolving the call target against the semantic model taught the
        /// generator. Set when the template is built, read when it is emitted.
        /// </summary>
        internal ResolvedCall? Resolution { get; set; }
    }

    /// <summary>
    /// The outcome of resolving a <c>{% call %}</c> target. A Cutout template
    /// method is the only callee that grows a whitespace receiver overload, so
    /// only it can be handed the <c>whitespace</c> argument.
    /// </summary>
    /// <param name="HasWhitespaceOverload">
    /// True when the callee is a Cutout template method and therefore has a
    /// generated whitespace receiver overload to receive the argument.
    /// </param>
    internal sealed record ResolvedCall(bool HasWhitespaceOverload);

    internal sealed record BreakStatement : Syntax
    {
        private BreakStatement() { }

        internal static BreakStatement Instance { get; } = new();
    }

    internal sealed record ContinueStatement : Syntax
    {
        private ContinueStatement() { }

        internal static ContinueStatement Instance { get; } = new();
    }

    internal sealed record ReturnStatement : Syntax
    {
        private ReturnStatement() { }

        internal static ReturnStatement Instance { get; } = new();
    }

    internal sealed record NoOp : Syntax
    {
        private NoOp() { }

        internal static NoOp Instance { get; } = new();
    }
}
