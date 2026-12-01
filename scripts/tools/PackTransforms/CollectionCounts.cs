using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

static class CollectionCounts
{
    public static SyntaxTree Rewrite(CSharpCompilation compilation, SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var model = compilation.GetSemanticModel(tree);
        var groups = program.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(read =>
            read.Name.Identifier.ValueText == "Count" && model.GetSymbolInfo(read).Symbol is IPropertySymbol property
            && !property.Locations.Any(location => location.IsInSource)
            && property.ContainingType.OriginalDefinition.ToDisplayString() is ("System.Collections.Generic.List<T>"
                or "System.Collections.Generic.Dictionary<TKey, TValue>" or "System.Collections.Generic.HashSet<T>"
                or "System.Collections.Generic.Queue<T>")
            && !(read.Parent is AnonymousObjectMemberDeclaratorSyntax member && member.NameEquals == null)
            && !read.Ancestors().OfType<InvocationExpressionSyntax>().Any(call => call.Expression.ToString() == "nameof"))
            .GroupBy(read => ((IPropertySymbol)model.GetSymbolInfo(read).Symbol).ContainingType.OriginalDefinition,
                SymbolEqualityComparer.Default).Where(group => group.Count() >= 16);
        var names = program.DescendantTokens().Select(token => token.ValueText).ToHashSet();
        var replacements = new Dictionary<MemberAccessExpressionSyntax, string>();
        var helpers = new List<MemberDeclarationSyntax>();
        foreach (var group in groups)
        {
            var type = (INamedTypeSymbol)group.Key;
            string name = "PackedCount";
            while (!names.Add(name)) name += "_";
            string parameters = string.Join(",", type.TypeParameters.Select(parameter => parameter.Name));
            // Retain the concrete property binding. An interface cast could
            // dispatch to a different Count implementation on a derived class.
            helpers.Add(SyntaxFactory.ParseMemberDeclaration("static int " + name + "<" + parameters + ">(" 
                + type.ToDisplayString() + " value){return value.Count;}"));
            foreach (var read in group) replacements.Add(read, name);
        }
        var rewritten = program.ReplaceNodes(replacements.Keys, (original, read) =>
            SyntaxFactory.InvocationExpression(SyntaxFactory.IdentifierName(replacements[original]),
                SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(read.Expression))))
                .WithTriviaFrom(read));
        return tree.WithRootAndOptions(root.ReplaceNode(program, rewritten.AddMembers(helpers.ToArray())), tree.Options);
    }
}
