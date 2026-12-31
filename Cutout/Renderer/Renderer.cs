using System.CodeDom.Compiler;

namespace Cutout;

internal static class Renderer
{
    internal static void WriteSyntax(
        this IndentedTextWriter writer,
        string template,
        string receiverName,
        Syntax syntax,
        Syntax? lastSyntax,
        bool includeWhitespaceReceiver
    )
    {
        switch (syntax)
        {
            case Syntax.VarStatement varStatement:
                writer.WriteLine($"var {varStatement.Assignment.ToString(template)};");
                break;
            case Syntax.CallStatement callStatement:
                writer.WriteCallStatement(
                    lastSyntax is Syntax.RawText rt && rt.TryGetLeadingWhitespace(out var wst)
                        ? wst?.ToSpan(template).ToString()
                        : null,
                    receiverName,
                    callStatement,
                    includeWhitespaceReceiver
                );
                break;
            case Syntax.IfStatement ifStatement:
                writer.WriteConditionalStatement(
                    template,
                    receiverName,
                    ifStatement,
                    "if (",
                    includeWhitespaceReceiver
                );

                foreach (var ifStatementElseIf in ifStatement.ElseIfs ?? [])
                {
                    writer.WriteConditionalStatement(
                        template,
                        receiverName,
                        ifStatementElseIf,
                        "else if (",
                        includeWhitespaceReceiver
                    );
                }

                if (ifStatement.Else != null)
                {
                    writer.WriteLine("else");
                    writer.WriteExpressions(
                        template,
                        receiverName,
                        ifStatement.Else.Expressions,
                        includeWhitespaceReceiver
                    );
                }

                break;
            case Syntax.ForStatement forStatement:
                writer.WriteConditionalStatement(
                    template,
                    receiverName,
                    forStatement,
                    "for (var ",
                    includeWhitespaceReceiver
                );
                break;
            case Syntax.ForeachStatement foreachStatement:
                writer.WriteConditionalStatement(
                    template,
                    receiverName,
                    foreachStatement,
                    "foreach (var ",
                    includeWhitespaceReceiver
                );
                break;
            case Syntax.WhileStatement whileStatement:
                writer.WriteConditionalStatement(
                    template,
                    receiverName,
                    whileStatement,
                    "while (",
                    includeWhitespaceReceiver
                );
                break;
            case Syntax.ContinueStatement:
                writer.WriteLine("continue;");
                break;
            case Syntax.BreakStatement:
                writer.WriteLine("break;");
                break;
            case Syntax.ReturnStatement:
                writer.WriteLine("return;");
                break;
            case Syntax.RawText rawText:
                writer.WriteRawText(template, receiverName, rawText, includeWhitespaceReceiver);
                break;
            case Syntax.RenderableExpression renderableExpression:
                writer.WriteRenderableExpression(
                    template,
                    receiverName,
                    renderableExpression,
                    includeWhitespaceReceiver
                );
                break;
        }
    }

    private static void WriteRawText(
        this IndentedTextWriter writer,
        string template,
        string receiverName,
        Syntax.RawText rawText,
        bool includeWhitespaceReceiver
    )
    {
        var renderable = rawText.Value.ToString(template).Replace("\"", "\"\"");
        if (includeWhitespaceReceiver && rawText.ContainsNewLine)
        {
            writer.Write($"{receiverName}.Append(Cutout.RenderUtilities.ApplyExtraWhitespace(@\"");
            writer.Write(renderable);
            writer.WriteLine("\", whitespace));");
        }
        else
        {
            writer.Write($"{receiverName}.Append(@\"");
            writer.Write(renderable);
            writer.WriteLine("\");");
        }
    }

    private static void WriteRenderableExpression(
        this IndentedTextWriter writer,
        string template,
        string receiverName,
        Syntax.RenderableExpression renderableExpression,
        bool includeWhitespaceReceiver
    )
    {
        var renderable = renderableExpression.Value.ToString(template);
        if (includeWhitespaceReceiver)
        {
            writer.Write($"{receiverName}.Append(Cutout.RenderUtilities.ApplyExtraWhitespace(");
            writer.Write(renderable);
            writer.WriteLine(", whitespace));");
        }
        else
        {
            writer.Write($"{receiverName}.Append(");
            writer.Write(renderable);
            writer.WriteLine(");");
        }
    }

    private static void WriteExpressions(
        this IndentedTextWriter writer,
        string template,
        string receiverName,
        IReadOnlyList<Syntax> expressions,
        bool includeWhitespaceReceiver
    )
    {
        writer.WriteLine("{");
        using (writer.Indent())
        {
            for (var i = 0; i < expressions.Count; i++)
            {
                var syntax = expressions[i];
                WriteSyntax(
                    writer,
                    template,
                    receiverName,
                    syntax,
                    lastSyntax: i < expressions.Count - 1 ? expressions[i + 1] : null,
                    includeWhitespaceReceiver
                );
            }
        }
        writer.WriteLine("}");
    }

    private static void WriteConditionalStatement(
        this IndentedTextWriter writer,
        string template,
        string receiverName,
        Syntax.ConditionalStatement forStatement,
        string conditionalPrefix,
        bool includeWhitespaceReceiver
    )
    {
        writer.Write(conditionalPrefix);
        writer.Write(forStatement.Condition.ToString(template));
        writer.WriteLine(")");

        WriteExpressions(
            writer,
            template,
            receiverName,
            forStatement.Expressions,
            includeWhitespaceReceiver
        );
    }

    private static void WriteCallStatement(
        this IndentedTextWriter writer,
        string? whitespace,
        string receiverName,
        Syntax.CallStatement callStatement,
        bool includeWhitespaceReceiver
    )
    {
        var resolution =
            callStatement.Resolution
            ?? throw new InvalidOperationException(
                $"The call to {callStatement.Name} was not resolved before rendering."
            );

        // Only a Cutout template method grows the whitespace receiver
        // overload, so only it can be handed the whitespace argument. A plain
        // C# helper is called with the receiver and the call's own arguments
        // in both rendered variants.
        var acceptsWhitespace = resolution.HasWhitespaceOverload;
        var hasWhitespace = whitespace?.Length > 0 && acceptsWhitespace;

        writer.Write(callStatement.Name);
        writer.Write($"({receiverName}");
        if (!string.IsNullOrEmpty(callStatement.Arguments))
        {
            writer.Write(", ");
            writer.Write(callStatement.Arguments);
        }

        if ((includeWhitespaceReceiver && acceptsWhitespace) || hasWhitespace)
        {
            writer.Write(", ");
            if (includeWhitespaceReceiver && acceptsWhitespace)
            {
                writer.Write("whitespace");
                if (hasWhitespace)
                {
                    writer.Write(" + ");
                }
            }

            if (hasWhitespace)
            {
                writer.Write("\"");
                writer.Write(whitespace);
                writer.Write("\"");
            }
        }
        writer.WriteLine(");");
    }
}
