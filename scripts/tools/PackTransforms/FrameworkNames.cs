using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
static class FrameworkNames
{
    static SyntaxTree RemoveDefaultInitializers(CSharpCompilation compilation, SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var model = compilation.GetSemanticModel(tree);
        var defaults = new List<VariableDeclaratorSyntax>();
        foreach (var variable in root.DescendantNodes().OfType<VariableDeclaratorSyntax>())
        {
            if (variable.Initializer == null || model.GetDeclaredSymbol(variable) is not IFieldSymbol field
                || field.IsStatic || field.IsConst || field.IsVolatile) continue;
            var constant = model.GetConstantValue(variable.Initializer.Value);
            if (!constant.HasValue) continue;
            bool isDefault = constant.Value == null && (field.Type.IsReferenceType
                || field.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T);
            if (field.Type.SpecialType == SpecialType.System_Boolean) isDefault = Equals(constant.Value, false);
            if (field.Type.SpecialType == SpecialType.System_Char) isDefault = Equals(constant.Value, '\0');
            if (field.Type.TypeKind == TypeKind.Enum || field.Type.SpecialType is (SpecialType.System_Byte
                or SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_UInt16
                or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64
                or SpecialType.System_UInt64 or SpecialType.System_Single or SpecialType.System_Double))
                isDefault = BitConverter.DoubleToInt64Bits(Convert.ToDouble(constant.Value)) == 0;
            if (isDefault) defaults.Add(variable);
        }
        // Instance fields are zeroed before their initializers run. Static field
        // initializers retain ordering, and negative floating zero retains its bits.
        return tree.WithRootAndOptions(root.ReplaceNodes(defaults, (_, node) => node.WithInitializer(null)), tree.Options);
    }
    // Role extraction can leave legacy counters with constant writes and no
    // readers. Remove only private, nonvolatile fields with trivial initializers
    // and standalone constant writes. All other references keep the whole field.
    static SyntaxTree RemoveUnusedState(CSharpCompilation compilation, SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var model = compilation.GetSemanticModel(tree);
        var identifiers = program.DescendantNodes().OfType<IdentifierNameSyntax>().ToLookup(n => n.Identifier.ValueText);
        var removals = new List<SyntaxNode>();
        foreach (var declaration in program.Members.OfType<FieldDeclarationSyntax>())
        {
            if (declaration.Declaration.Variables.Count != 1 || declaration.AttributeLists.Count != 0) continue;
            var variable = declaration.Declaration.Variables[0];
            var field = model.GetDeclaredSymbol(variable) as IFieldSymbol;
            if (field == null || field.DeclaredAccessibility != Accessibility.Private || field.IsVolatile || field.IsConst
                || variable.Initializer != null && !model.GetConstantValue(variable.Initializer.Value).HasValue) continue;
            var writes = new List<SyntaxNode>();
            bool unused = true;
            foreach (var identifier in identifiers[field.Name])
            {
                if (!SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(identifier).Symbol, field)) continue;
                ExpressionSyntax target = identifier;
                if (identifier.Parent is MemberAccessExpressionSyntax access && access.Name == identifier)
                {
                    if (access.Expression is not ThisExpressionSyntax) { unused = false; break; }
                    target = access;
                }
                if (target.Parent is not AssignmentExpressionSyntax assignment || assignment.Left != target
                    || !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    || assignment.Parent is not ExpressionStatementSyntax statement || statement.Parent is not BlockSyntax
                    || !model.GetConstantValue(assignment.Right).HasValue) { unused = false; break; }
                writes.Add(statement);
            }
            if (!unused) continue;
            removals.Add(declaration);
            removals.AddRange(writes);
        }
        if (removals.Count == 0) return tree;
        return tree.WithRootAndOptions(root.RemoveNodes(removals, SyntaxRemoveOptions.KeepNoTrivia), tree.Options);
    }
    // A typed null is equivalent here only for built-in reference comparisons.
    static SyntaxTree PackNullComparisons(CSharpCompilation compilation, SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var model = compilation.GetSemanticModel(tree);
        var sites = program.DescendantNodes().OfType<BinaryExpressionSyntax>()
            .Where(b => b.IsKind(SyntaxKind.EqualsExpression) || b.IsKind(SyntaxKind.NotEqualsExpression))
            .Where(b => b.Right.IsKind(SyntaxKind.NullLiteralExpression) && model.GetTypeInfo(b.Left).Type is { IsReferenceType: true } type
                && type.TypeKind != TypeKind.Dynamic && model.GetOperation(b) is Microsoft.CodeAnalysis.Operations.IBinaryOperation { OperatorMethod: null })
            .Select(b => b.Right).ToArray();
        if (sites.Length < 16) return tree;
        string name = "PackedNullReference";
        var used = program.DescendantTokens().Select(t => t.ValueText).ToHashSet();
        while (used.Contains(name)) name += "_";
        var changed = program.ReplaceNodes(sites, (n, _) => SyntaxFactory.IdentifierName(name).WithTriviaFrom(n))
            .AddMembers(SyntaxFactory.ParseMemberDeclaration("const object " + name + " = null;"));
        return tree.WithRootAndOptions(root.ReplaceNode(program, changed), tree.Options);
    }
    // Forward repeated calls to the exact framework or game API overload.
    // Typed receivers retain interface dispatch and argument evaluation order.
    static SyntaxTree PackCommonCalls(CSharpCompilation compilation, SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var model = compilation.GetSemanticModel(tree);
        var groups = program.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(c => c.Expression is MemberAccessExpressionSyntax && c.ArgumentList.Arguments.All(a => a.NameColon == null)
                && model.GetSymbolInfo(c).Symbol is IMethodSymbol m && !m.IsGenericMethod && m.Parameters.Length == c.ArgumentList.Arguments.Count
                && m.Parameters.All(p => !p.IsParams && p.RefKind == RefKind.None)
                && (m.ContainingType.ToDisplayString() == "System.Math" && m.Name is ("Max" or "Min" or "Abs")
                || m.ContainingType.ToDisplayString() == "VRageMath.MathHelper" && m.Name == "Clamp"
                || m.ContainingType.ToDisplayString() == "Sandbox.ModAPI.Ingame.IMyGridTerminalSystem"
                    && m.Name is ("GetBlockWithName" or "GetBlockWithId")
                || m.ContainingType.ToDisplayString() == "Sandbox.ModAPI.Ingame.IMyIntergridCommunicationSystem"
                    && m.Name == "RegisterBroadcastListener"
                || m.Name == "ToString" && m.ContainingType.SpecialType is (SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_Double)
                    && (m.Parameters.Length == 0 || m.Parameters.Length == 1 && m.Parameters[0].Type.SpecialType == SpecialType.System_String)
                || m.ContainingType.SpecialType == SpecialType.System_Double && m.Name is ("IsNaN" or "IsInfinity")
                || m.ContainingType.ToDisplayString() == "System.Text.StringBuilder" && m.Name == "Append" && m.Parameters.Length == 1
                || m.ContainingType.ToDisplayString() is ("VRage.Game.ModAPI.Ingame.Utilities.MyIni" or "VRage.Game.ModAPI.Ingame.Utilities.MyIniValue")
                    && m.Name == "ToString" && m.Parameters.Length == 0))
            .GroupBy(c => model.GetSymbolInfo(c).Symbol, SymbolEqualityComparer.Default)
            .Where(g => g.Count() >= 8);
        var names = program.DescendantTokens().Select(t => t.ValueText).ToHashSet();
        var sites = new Dictionary<InvocationExpressionSyntax, (string name, bool instance)>();
        var helpers = new List<MemberDeclarationSyntax>();
        foreach (var group in groups)
        {
            var m = (IMethodSymbol)group.Key;
            string name = "PackedMethod" + helpers.Count;
            while (!names.Add(name)) name += "_";
            string type = m.ContainingType.ToDisplayString();
            var args = m.Parameters.Select((p, i) => "p" + i).ToArray();
            var signature = m.Parameters.Select((p, i) => p.Type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString() + " " + args[i]).ToList();
            if (!m.IsStatic) signature.Insert(0, type + " receiver");
            helpers.Add(SyntaxFactory.ParseMemberDeclaration("static " + m.ReturnType.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString() + " " + name + "(" + string.Join(",", signature)
                + "){return " + (m.IsStatic ? type : "receiver") + "." + m.Name + "(" + string.Join(",", args) + ");}"));
            foreach (var site in group) sites.Add(site,(name,!m.IsStatic));
        }
        var changed = program.ReplaceNodes(sites.Keys, (site, updated) =>
        {
            var alias = sites[site];
            var args = updated.ArgumentList.Arguments;
            if (alias.instance) args = args.Insert(0,SyntaxFactory.Argument(((MemberAccessExpressionSyntax)updated.Expression).Expression));
            return updated.WithExpression(SyntaxFactory.IdentifierName(alias.name)).WithArgumentList(updated.ArgumentList.WithArguments(args));
        });
        return tree.WithRootAndOptions(root.ReplaceNode(program, changed.AddMembers(helpers.ToArray())),tree.Options);
    }
    static SyntaxTree PackLengthReads(CSharpCompilation compilation, SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var model = compilation.GetSemanticModel(tree);
        var lengthReads = program.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(read =>
            read.Name.Identifier.ValueText == "Length"
            && model.GetSymbolInfo(read).Symbol is IPropertySymbol property
            && property.ContainingType.SpecialType is SpecialType.System_String or SpecialType.System_Array
            && !read.Ancestors().OfType<InvocationExpressionSyntax>().Any(call => call.Expression.ToString() == "nameof")
            && !(read.Parent is AnonymousObjectMemberDeclaratorSyntax member && member.NameEquals == null)).ToArray();
        if (lengthReads.Length == 0) return tree;
        string helper = "PackedLength";
        var identifiers = program.DescendantTokens().Select(token => token.ValueText).ToHashSet();
        while (identifiers.Contains(helper)) helper += "_";
        var changed = program.ReplaceNodes(lengthReads, (_, read) => SyntaxFactory.InvocationExpression(
            SyntaxFactory.IdentifierName(helper), SyntaxFactory.ArgumentList(
                SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(read.Expression)))).WithTriviaFrom(read));
        foreach (string type in new[] { "string", "System.Array" })
            changed = changed.AddMembers(SyntaxFactory.ParseMemberDeclaration("static int " + helper + "(" + type + " value){return value.Length;}"));
        return tree.WithRootAndOptions(root.ReplaceNode(program, changed), tree.Options);
    }
    static SyntaxTree PackHardwareReads(CSharpCompilation compilation, SyntaxTree tree)
    {
        var model = compilation.GetSemanticModel(tree);
        var root = tree.GetRoot();
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var sites = program.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Where(node => node.Name.Identifier.ValueText is ("EntityId" or "CustomData" or "CustomName" or "OtherConnector" or "CubeGrid" or "Source")
                && model.GetSymbolInfo(node).Symbol is IPropertySymbol p && !p.IsStatic && !p.ReturnsByRef && !p.ReturnsByRefReadonly
                && (p.ContainingType.TypeKind == TypeKind.Interface || p.ContainingType.Name == "MyIGCMessage")
                && !node.Ancestors().OfType<AssignmentExpressionSyntax>().Any(a => a.Left.Span.Contains(node.Span))
                && !node.Ancestors().OfType<ArgumentSyntax>().Any(a => a.RefKindKeyword.RawKind != 0)
                && node.Parent is not (PostfixUnaryExpressionSyntax or PrefixUnaryExpressionSyntax)
                && !p.Locations.Any(l => l.IsInSource)
                && !(node.Parent is AnonymousObjectMemberDeclaratorSyntax a && a.NameEquals == null)
                && !node.Ancestors().OfType<InvocationExpressionSyntax>().Any(call => call.Expression.ToString() == "nameof"))
            .GroupBy(node => (IPropertySymbol)model.GetSymbolInfo(node).Symbol, SymbolEqualityComparer.Default)
            .Where(group => group.Count() >= 12).ToArray();
        if (sites.Length == 0) return tree;
        var names = program.DescendantTokens().Select(t => t.ValueText).ToHashSet();
        var reads = new Dictionary<MemberAccessExpressionSyntax,string>();
        var helpers = new List<MemberDeclarationSyntax>();
        foreach (var group in sites)
        {
            var property = (IPropertySymbol)group.Key;
            string name = "PackedRead" + property.Name;
            while (!names.Add(name)) name += "_";
            foreach (var node in group) reads.Add(node,name);
            helpers.Add(SyntaxFactory.ParseMemberDeclaration("static " + property.Type.ToDisplayString() + " " + name + "(" + property.ContainingType.ToDisplayString() + " block){return block." + property.Name + ";}"));
        }
        var rewritten = program.ReplaceNodes(reads.Keys, (original, node) => SyntaxFactory.InvocationExpression(
            SyntaxFactory.IdentifierName(reads[original]), SyntaxFactory.ArgumentList(
                SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(node.Expression)))).WithTriviaFrom(node));
        return tree.WithRootAndOptions(root.ReplaceNode(program,rewritten.AddMembers(helpers.ToArray())),tree.Options);
    }
    // Alias only exact, non-variadic framework string overloads. Arguments keep their order and types.
    static SyntaxTree PackStringCalls(CSharpCompilation compilation, SyntaxTree tree)
    {
        var model = compilation.GetSemanticModel(tree);
        var root = tree.GetRoot();
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var groups = program.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(call => call.Expression is MemberAccessExpressionSyntax access &&
                access.Name.Identifier.ValueText is ("StartsWith" or "Substring" or "IndexOf" or "Trim" or "Equals") &&
                model.GetSymbolInfo(call).Symbol is IMethodSymbol method && !method.IsStatic &&
                method.ContainingType.SpecialType == SpecialType.System_String &&
                method.Parameters.Length == call.ArgumentList.Arguments.Count &&
                method.Parameters.All(p => !p.IsParams && p.RefKind == RefKind.None) &&
                call.ArgumentList.Arguments.All(a => a.NameColon == null))
            .GroupBy(call => model.GetSymbolInfo(call).Symbol, SymbolEqualityComparer.Default)
            .Where(group => group.Count() >= 8);
        var used = program.DescendantTokens().Select(t => t.ValueText).ToHashSet();
        var sites = new Dictionary<InvocationExpressionSyntax, string>();
        var helpers = new List<MemberDeclarationSyntax>();
        foreach (var group in groups)
        {
            var method = (IMethodSymbol)group.Key;
            string name = "PackedString" + helpers.Count;
            while (!used.Add(name)) name += "_";
            var args = method.Parameters.Select((p, i) => "arg" + i).ToArray();
            string signature = string.Concat(method.Parameters.Select((p, i) => "," + p.Type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString() + " " + args[i]));
            helpers.Add(SyntaxFactory.ParseMemberDeclaration("static " + method.ReturnType.ToDisplayString() + " " + name +
                "(string value" + signature + "){return value." + method.Name + "(" + string.Join(",", args) + ");}"));
            foreach (var call in group) sites.Add(call, name);
        }
        var changed = program.ReplaceNodes(sites.Keys, (source, rewritten) => rewritten
            .WithExpression(SyntaxFactory.IdentifierName(sites[source]))
            .WithArgumentList(rewritten.ArgumentList.WithArguments(rewritten.ArgumentList.Arguments.Insert(0,
                SyntaxFactory.Argument(((MemberAccessExpressionSyntax)rewritten.Expression).Expression)))));
        return tree.WithRootAndOptions(root.ReplaceNode(program, changed.AddMembers(helpers.ToArray())), tree.Options);
    }
    // Keep the exact MyIni.Set overload and evaluate the receiver, key and value in their original order.
    static SyntaxTree PackSectionWrites(CSharpCompilation compilation, SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var model = compilation.GetSemanticModel(tree);
        var groups = program.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(call => call.Expression is MemberAccessExpressionSyntax access && access.Name.Identifier.ValueText == "Set"
                && call.ArgumentList.Arguments.Count == 3 && call.ArgumentList.Arguments.All(a => a.NameColon == null)
                && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
                && model.GetSymbolInfo(call).Symbol is IMethodSymbol method && method.Parameters.Length == 3
                && method.ContainingType.ToDisplayString() == "VRage.Game.ModAPI.Ingame.Utilities.MyIni")
            .GroupBy(call => (section: ((LiteralExpressionSyntax)call.ArgumentList.Arguments[0].Expression).Token.ValueText,
                type: ((IMethodSymbol)model.GetSymbolInfo(call).Symbol).Parameters[2].Type.ToDisplayString()))
            .Where(group => group.Count() >= 8);
        var used = program.DescendantTokens().Select(t => t.ValueText).ToHashSet();
        var names = new Dictionary<InvocationExpressionSyntax,string>();
        var members = new List<MemberDeclarationSyntax>();
        foreach (var group in groups)
        {
            string name = "PackedSectionWrite" + members.Count;
            while (!used.Add(name)) name += "_";
            string section = SymbolDisplay.FormatLiteral(group.Key.section, true);
            members.Add(SyntaxFactory.ParseMemberDeclaration("static void "+name+"(MyIni ini,string key,"+group.Key.type+
                " value){ini.Set("+section+",key,value);}"));
            foreach (var site in group) names.Add(site, name);
        }
        var rewritten = program.ReplaceNodes(names.Keys, (original, call) =>
            call.WithExpression(SyntaxFactory.IdentifierName(names[original])).WithArgumentList(call.ArgumentList.WithArguments(
                call.ArgumentList.Arguments.Replace(call.ArgumentList.Arguments[0],
                    SyntaxFactory.Argument(((MemberAccessExpressionSyntax)call.Expression).Expression)))));
        return tree.WithRootAndOptions(root.ReplaceNode(program, rewritten.AddMembers(members.ToArray())), tree.Options);
    }
    // MDK merges adjacent constants of the same type into one declaration.
    // Select only repeated tokens where a one-character name pays for that entry.
    static SyntaxTree PackPrimitiveConstants(SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var sites = new Dictionary<ExpressionSyntax, string>();
        var names = program.DescendantTokens().Select(t => t.ValueText).ToHashSet();
        var helpers = new List<MemberDeclarationSyntax>();
        var groups = program.DescendantNodes().OfType<LiteralExpressionSyntax>()
            .Where(n => n.Token.Value is char or int or double)
            .Select(n => n.Token.Value is (int or double) && n.Parent is PrefixUnaryExpressionSyntax minus &&
                minus.IsKind(SyntaxKind.UnaryMinusExpression) ? (ExpressionSyntax)minus : n)
            .Where(n => !n.Ancestors().Any(a => a is TupleExpressionSyntax or EnumDeclarationSyntax or AttributeSyntax))
            .GroupBy(n => n.ToString());
        foreach (var group in groups)
        {
            var first = group.First();
            string literal = group.Key;
            if (literal.Length <= 1 || group.Count() * (literal.Length - 1) - literal.Length < 7) continue;
            string name = "PackedPrimitive" + helpers.Count;
            while (!names.Add(name)) name += "_";
            var value = first is PrefixUnaryExpressionSyntax unary ? ((LiteralExpressionSyntax)unary.Operand).Token.Value
                : ((LiteralExpressionSyntax)first).Token.Value;
            string type = value is char ? "char" : value is double ? "double" : "int";
            helpers.Add(SyntaxFactory.ParseMemberDeclaration("const " + type + " " + name + "=" + literal + ";"));
            foreach (var site in group) sites.Add(site, name);
        }
        var rewritten = program.ReplaceNodes(sites.Keys, (original, _) =>
            SyntaxFactory.IdentifierName(sites[original]).WithTriviaFrom(original)).AddMembers(helpers.ToArray());
        return tree.WithRootAndOptions(root.ReplaceNode(program, rewritten), tree.Options);
    }
    static SyntaxTree PackSplitCalls(CSharpCompilation compilation, SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var model = compilation.GetSemanticModel(tree);
        var groups = program.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(call =>
            call.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "Split"
            && call.ArgumentList.Arguments.Count == 1 && call.ArgumentList.Arguments[0].NameColon == null
            && call.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.CharacterLiteralExpression)
            && model.GetSymbolInfo(call).Symbol is IMethodSymbol method && method.ContainingType.SpecialType == SpecialType.System_String)
            .GroupBy(call => ((LiteralExpressionSyntax)call.ArgumentList.Arguments[0].Expression).Token.ValueText)
            .Where(group => group.Count() >= 5);
        var used = program.DescendantTokens().Select(t => t.ValueText).ToHashSet();
        var sites = new Dictionary<InvocationExpressionSyntax,string>();
        var helpers = new List<MemberDeclarationSyntax>();
        foreach (var group in groups)
        {
            string name = "PackedSplit" + helpers.Count;
            while (!used.Add(name)) name += "_";
            helpers.Add(SyntaxFactory.ParseMemberDeclaration("static string[] " + name
                + "(string value){return value.Split(" + SymbolDisplay.FormatLiteral(group.Key[0], true) + ");}"));
            foreach (var call in group) sites.Add(call, name);
        }
        var rewritten = program.ReplaceNodes(sites.Keys, (original, call) => call
            .WithExpression(SyntaxFactory.IdentifierName(sites[original])).WithArgumentList(
                SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(
                    ((MemberAccessExpressionSyntax)call.Expression).Expression)))));
        return tree.WithRootAndOptions(root.ReplaceNode(program, rewritten.AddMembers(helpers.ToArray())), tree.Options);
    }

    static SyntaxTree InferFrameworkLocals(CSharpCompilation compilation, SyntaxTree tree)
    {
        var root = tree.GetRoot();
        var model = compilation.GetSemanticModel(tree);
        var types = new List<TypeSyntax>();
        foreach (var local in root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
        {
            var declaration = local.Declaration;
            if (local.Modifiers.Count != 0 || declaration.Variables.Count != 1 || declaration.Type.Span.Length <= 3) continue;
            var value = declaration.Variables[0].Initializer?.Value;
            if (value == null || value.IsKind(SyntaxKind.NullLiteralExpression) || value.IsKind(SyntaxKind.DefaultLiteralExpression)) continue;
            var declared = model.GetTypeInfo(declaration.Type).Type;
            // The following INI alias pass relies on explicit types for locals
            // initialized from cached instances, rather than new expressions.
            if (declared == null || declared.TypeKind == TypeKind.Dynamic || declared.Locations.Any(l => l.IsInSource)
                || declared.ToDisplayString() == "VRage.Game.ModAPI.Ingame.Utilities.MyIni") continue;
            if (SymbolEqualityComparer.IncludeNullability.Equals(declared, model.GetTypeInfo(value).Type)) types.Add(declaration.Type);
        }
        foreach (var loop in root.DescendantNodes().OfType<ForEachStatementSyntax>())
        {
            var declared = model.GetTypeInfo(loop.Type).Type;
            if (loop.Type.Span.Length > 3 && declared != null && declared.TypeKind != TypeKind.Dynamic
                && !declared.Locations.Any(l => l.IsInSource)
                && SymbolEqualityComparer.IncludeNullability.Equals(declared, model.GetForEachStatementInfo(loop).ElementType)) types.Add(loop.Type);
        }
        var changed = root.ReplaceNodes(types, (original, _) => SyntaxFactory.IdentifierName("var").WithTriviaFrom(original));
        return tree.WithRootAndOptions(changed, tree.Options);
    }
    public static SyntaxTree Rewrite(CSharpCompilation compilation, SyntaxTree tree, bool packLengths = false)
    {
        if (packLengths)
        {
            var defaults = RemoveDefaultInitializers(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, defaults);
            tree = defaults;
            var unused = RemoveUnusedState(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, unused);
            tree = unused;
            var constructors = ConstructorCalls.Rewrite(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, constructors);
            tree = constructors;
            var calls = PackCommonCalls(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, calls);
            tree = calls;
            var nulls = PackNullComparisons(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, nulls);
            tree = nulls;
            var split = PackSplitCalls(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, split);
            tree = split;
            var inferred = InferFrameworkLocals(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, inferred);
            tree = inferred;
            var sets = PackSectionWrites(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, sets);
            tree = sets;
            var strings = PackStringCalls(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, strings);
            tree = strings;
            var ids = PackHardwareReads(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, ids);
            tree = ids;
            var shortened = PackLengthReads(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, shortened);
            tree = shortened;
            var counts = CollectionCounts.Rewrite(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, counts);
            tree = counts;
            var defaultArguments = HelperDefaults.Rewrite(compilation, tree);
            compilation = compilation.ReplaceSyntaxTree(tree, defaultArguments);
            tree = defaultArguments;
        }
        var model=compilation.GetSemanticModel(tree);var root=tree.GetRoot();
        var declared=root.DescendantNodes().Select(n=>n switch {
            BaseTypeDeclarationSyntax t=>t.Identifier.ValueText, VariableDeclaratorSyntax v=>v.Identifier.ValueText,
            ParameterSyntax p=>p.Identifier.ValueText, TypeParameterSyntax t=>t.Identifier.ValueText,
            MethodDeclarationSyntax m=>m.Identifier.ValueText, PropertyDeclarationSyntax p=>p.Identifier.ValueText,
            _=>""}).Where(n=>n.Length>0).ToHashSet(StringComparer.Ordinal);
        var replacements=new Dictionary<ExpressionSyntax,(SimpleNameSyntax Name,string Symbol,SyntaxAnnotation Mark)>();
        foreach(var node in root.DescendantNodes().OfType<ExpressionSyntax>())
        {
            SimpleNameSyntax name=node is QualifiedNameSyntax q?q.Right:node is MemberAccessExpressionSyntax m?m.Name:null;
            if(name==null||!node.ToString().StartsWith("System.",StringComparison.Ordinal))continue;
            if(declared.Contains(name.Identifier.ValueText))continue;
            if(model.GetSymbolInfo(node).Symbol is not INamedTypeSymbol type||type.Locations.Any(l=>l.IsInSource))continue;
            var option=node is QualifiedNameSyntax?SpeculativeBindingOption.BindAsTypeOrNamespace:SpeculativeBindingOption.BindAsExpression;
            var shorter=model.GetSpeculativeSymbolInfo(node.SpanStart,SyntaxFactory.ParseName(name.ToString()),option).Symbol;
            if(!SymbolEqualityComparer.Default.Equals(type,shorter))continue;
            replacements.Add(node,(name,type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),new SyntaxAnnotation("framework-name",replacements.Count.ToString())));
        }
        var changed=root.ReplaceNodes(replacements.Keys,(original,rewritten)=>
        {
            var name=rewritten is QualifiedNameSyntax q?q.Right:((MemberAccessExpressionSyntax)rewritten).Name;
            return name.WithTriviaFrom(rewritten).WithAdditionalAnnotations(replacements[original].Mark);
        });
        var next=tree.WithRootAndOptions(changed,tree.Options);var checkedCompilation=compilation.ReplaceSyntaxTree(tree,next);
        var errors=checkedCompilation.GetDiagnostics().Where(d=>d.Severity==DiagnosticSeverity.Error).ToArray();
        if(errors.Length>0)throw new InvalidOperationException("Framework-name packing did not compile: "+errors[0]);
        var checkedModel=checkedCompilation.GetSemanticModel(next);
        foreach(var item in replacements.Values)
        {
            var node=next.GetRoot().GetAnnotatedNodes(item.Mark).Single();
            if(checkedModel.GetSymbolInfo(node).Symbol is not INamedTypeSymbol type
                ||type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)!=item.Symbol)
                throw new InvalidOperationException("Framework-name packing changed a type binding.");
        }
        Console.WriteLine("Verified "+replacements.Count+" shortened framework type bindings.");
        return packLengths ? PackPrimitiveConstants(next) : next;
    }
}
