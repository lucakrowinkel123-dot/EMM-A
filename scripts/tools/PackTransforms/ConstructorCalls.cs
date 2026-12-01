using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

static class ConstructorCalls
{
    public static SyntaxTree Rewrite(CSharpCompilation compilation, SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(type => type.Identifier.ValueText == "Program");
        if (program == null) return tree;
        var model = compilation.GetSemanticModel(tree);
        var candidates = program.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Where(creation => creation.Initializer == null && creation.ArgumentList != null
                && model.GetSymbolInfo(creation).Symbol is IMethodSymbol constructor
                && !constructor.Locations.Any(location => location.IsInSource)
                && constructor.Parameters.Length == creation.ArgumentList.Arguments.Count
                && constructor.Parameters.All(parameter => parameter.RefKind == RefKind.None && !parameter.IsParams)).ToArray();
        var names = program.DescendantTokens().Select(token => token.ValueText).ToHashSet();
        string Unique(string name) { while (!names.Add(name)) name += "_"; return name; }
        var replacements = new Dictionary<ObjectCreationExpressionSyntax,ExpressionSyntax>();
        var helpers = new List<MemberDeclarationSyntax>();
        GenericNameSyntax GenericType(TypeSyntax syntax) => syntax as GenericNameSyntax
            ?? (syntax as QualifiedNameSyntax)?.Right as GenericNameSyntax
            ?? (syntax as AliasQualifiedNameSyntax)?.Name as GenericNameSyntax;
        foreach (var definition in new[] {
            (Type: "List", Arity: 1, Parameters: "T", Overhead: 50, Saving: 7),
            (Type: "Dictionary", Arity: 2, Parameters: "K,V", Overhead: 72, Saving: 13)
        })
        {
            var sites = candidates.Where(creation => creation.ArgumentList.Arguments.Count == 0
                && model.GetTypeInfo(creation).Type is INamedTypeSymbol type
                && type.Name == definition.Type && type.Arity == definition.Arity
                && type.ContainingNamespace.ToDisplayString() == "System.Collections.Generic"
                && GenericType(creation.Type)?.TypeArgumentList.Arguments.Count == definition.Arity).ToArray();
            if (sites.Length * definition.Saving <= definition.Overhead) continue;
            string name = Unique("PackedNew" + definition.Type);
            string typeName = $"System.Collections.Generic.{definition.Type}<{definition.Parameters}>";
            helpers.Add(SyntaxFactory.ParseMemberDeclaration(
                $"static {typeName} {name}<{definition.Parameters}>(){{return new {typeName}();}}"));
            foreach (var creation in sites)
            {
                // Reuse each argument in its original lexical scope. Fully
                // qualified script names can become invalid when MDK strips it.
                var arguments = GenericType(creation.Type).TypeArgumentList;
                replacements.Add(creation, SyntaxFactory.InvocationExpression(
                    SyntaxFactory.GenericName(SyntaxFactory.Identifier(name), arguments)));
            }
        }
        var constructors = candidates.Where(creation => model.GetTypeInfo(creation).Type?.ToDisplayString()
                is "System.Text.StringBuilder" or "System.Exception" or "System.ArgumentException")
            .GroupBy(creation => model.GetSymbolInfo(creation).Symbol, SymbolEqualityComparer.Default);
        foreach (var group in constructors)
        {
            var constructor = (IMethodSymbol)group.Key;
            string typeName = constructor.ContainingType.Name;
            // A shortened factory replaces "new TypeName", while its declaration
            // still spells that framework type in its return and constructor.
            int overhead = 28 + 2 * typeName.Length
                + constructor.Parameters.Sum(parameter => parameter.Type.SpecialType == SpecialType.System_Int32 ? 6 : parameter.Type.Name.Length + 3);
            if (group.Count() * (typeName.Length + 3) <= overhead) continue;
            string name = Unique(typeName == "StringBuilder" ? "PackedNewBuilder" : "PackedNew" + typeName);
            string parameters = string.Join(",", constructor.Parameters.Select(parameter =>
                parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + " @" + parameter.Name));
            string arguments = string.Join(",", constructor.Parameters.Select(parameter => "@" + parameter.Name));
            helpers.Add(SyntaxFactory.ParseMemberDeclaration(
                $"static {constructor.ContainingType.ToDisplayString()} {name}({parameters}){{return new {constructor.ContainingType.ToDisplayString()}({arguments});}}"));
            foreach (var creation in group)
                replacements.Add(creation, SyntaxFactory.InvocationExpression(SyntaxFactory.IdentifierName(name), creation.ArgumentList));
        }
        if (replacements.Count == 0) return tree;
        var rewritten = program.ReplaceNodes(replacements.Keys, (original, updated) =>
        {
            var invocation = (InvocationExpressionSyntax)replacements[original];
            // A constructor argument can itself contain another packed constructor.
            if (updated.ArgumentList.Arguments.Count > 0) invocation = invocation.WithArgumentList(updated.ArgumentList);
            return invocation.WithTriviaFrom(updated);
        });
        return tree.WithRootAndOptions(root.ReplaceNode(program, rewritten.AddMembers(helpers.ToArray())), tree.Options);
    }
}
