using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

static class HelperDefaults
{
    public static SyntaxTree Rewrite(CSharpCompilation compilation, SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var model = compilation.GetSemanticModel(tree);
        var methods = program.Members.OfType<MethodDeclarationSyntax>().ToArray();
        var candidates = methods.Where(method => method.Identifier.ValueText.StartsWith("Packed", StringComparison.Ordinal)
            && methods.Count(other => other.Identifier.ValueText == method.Identifier.ValueText) == 1
            && method.ParameterList.Parameters.Count > 0 && method.ParameterList.Parameters.Last().Default == null
            && model.GetDeclaredSymbol(method) is IMethodSymbol symbol && symbol.DeclaredAccessibility == Accessibility.Private
            && symbol.IsStatic && symbol.Parameters.Last().RefKind == RefKind.None && !symbol.Parameters.Last().IsParams);
        var defaults = new Dictionary<MethodDeclarationSyntax, ExpressionSyntax>();
        var calls = new HashSet<InvocationExpressionSyntax>();
        foreach (var method in candidates)
        {
            var symbol = model.GetDeclaredSymbol(method);
            var group = program.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(call =>
                call.ArgumentList.Arguments.Count == method.ParameterList.Parameters.Count
                && call.ArgumentList.Arguments.All(argument => argument.NameColon == null)
                && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(call).Symbol, symbol))
                .Where(call => SafeConstant(call.ArgumentList.Arguments.Last().Expression, model))
                .GroupBy(call => call.ArgumentList.Arguments.Last().Expression.ToString())
                .OrderByDescending(items => items.Count()).FirstOrDefault();
            if (group == null || group.Count() < 5) continue;
            defaults.Add(method, group.First().ArgumentList.Arguments.Last().Expression.WithoutTrivia());
            calls.UnionWith(group);
        }
        // Each helper has a unique name, so omitted trailing constants cannot
        // select another overload. Other arguments keep their evaluation order.
        var changed = root.ReplaceNodes(defaults.Keys.Cast<SyntaxNode>().Concat(calls), (original, rewritten) =>
        {
            if (original is MethodDeclarationSyntax method)
            {
                var updated = (MethodDeclarationSyntax)rewritten;
                var last = updated.ParameterList.Parameters.Last();
                return updated.WithParameterList(updated.ParameterList.WithParameters(updated.ParameterList.Parameters
                    .Replace(last, last.WithDefault(SyntaxFactory.EqualsValueClause(defaults[method])))));
            }
            var call = (InvocationExpressionSyntax)rewritten;
            return call.WithArgumentList(call.ArgumentList.WithArguments(call.ArgumentList.Arguments.RemoveAt(call.ArgumentList.Arguments.Count - 1)));
        });
        return tree.WithRootAndOptions(changed, tree.Options);
    }

    static bool SafeConstant(ExpressionSyntax expression, SemanticModel model)
    {
        if (expression is LiteralExpressionSyntax) return model.GetConstantValue(expression).HasValue;
        return expression is MemberAccessExpressionSyntax && model.GetSymbolInfo(expression).Symbol is IFieldSymbol field
            && field.IsConst && field.ContainingType.TypeKind == TypeKind.Enum && !field.Locations.Any(location => location.IsInSource);
    }
}
