using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

static class ApiAliases
{
    public static void Run(string input, string output)
    {
        SyntaxNode root = CSharpSyntaxTree.ParseText(File.ReadAllText(input)).GetRoot();
        var constants = new Dictionary<string, string> {
            {"Vector3D.Zero", "PackedZeroVector"},
            {"long.MaxValue", "PackedLongMax"}, {"long.MinValue", "PackedLongMin"},
            {"DateTime.UtcNow.Ticks", "PackedUtcTicks"},
            {"MyShipConnectorStatus.Connected", "PackedConnected"},
            {"StringComparison.OrdinalIgnoreCase", "PackedIgnoreCase"},
            {"StringComparison.Ordinal", "PackedExactCase"},
            {"System.StringComparison.OrdinalIgnoreCase", "PackedIgnoreCase"},
            {"System.StringComparison.Ordinal", "PackedExactCase"},
            {"System.Globalization.CultureInfo.InvariantCulture", "PackedInvariantNumbers"},
            {"CultureInfo.InvariantCulture", "PackedInvariantNumbers"}
        };
        var calls = new Dictionary<string, (string Name, int Arity)> {
            {"Vector3D.Normalize", ("PackedNormalize", 1)},
            {"Vector3D.Dot", ("PackedDot", 2)},
            {"string.IsNullOrWhiteSpace", ("PackedWhiteSpace", 1)},
            {"string.IsNullOrEmpty", ("PackedNullOrEmpty", 1)}
        };
        // Base64 appears in several independent recovery and route paths. A
        // shared helper saves space only when there are enough call sites.
        int base64Calls = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(n =>
            n.Expression.ToString() == "System.Convert.ToBase64String" && n.ArgumentList.Arguments.Count == 1);
        if (base64Calls >= 3) calls.Add("System.Convert.ToBase64String", ("PackedBase64", 1));
        var nativeNames=new[]{"PackedTerminalSystem","PackedSelfId","PackedSelfGrid"};
        var reserved = constants.Values.Concat(calls.Values.Select(v => v.Name)).Append("PackedIniString").Append("PackedIniInt32").Append("PackedIniBoolean").Append("PackedIniInt64").Append("PackedIniDouble").Append("PackedNewIni").Append("PackedParseIni").Concat(nativeNames).ToHashSet();
        if (root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v => reserved.Contains(v.Identifier.ValueText))
            || root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(v => reserved.Contains(v.Identifier.ValueText)))
            throw new InvalidOperationException("API aliases already present or helper name collision.");
        // Only the zero vector (whose default struct value is zero) and enum consts
        // may be used before the generated fields' initialization order reaches them.
        var nodes = root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(n =>
            constants.ContainsKey(n.ToString()) && (n.ToString() == "Vector3D.Zero" || n.ToString() == "MyShipConnectorStatus.Connected"
                || !n.Ancestors().Any(a => a is FieldDeclarationSyntax))).ToArray();
        root = root.ReplaceNodes(nodes, (n, _) => SyntaxFactory.IdentifierName(constants[n.ToString()]).WithTriviaFrom(n));
        var invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(n =>
            calls.TryGetValue(n.Expression.ToString(), out var call) && n.ArgumentList.Arguments.Count == call.Arity
            && n.ArgumentList.Arguments.All(a => a.RefKindKeyword.IsKind(SyntaxKind.None))).ToArray();
        root = root.ReplaceNodes(invocations, (n, rewritten) => rewritten.WithExpression(SyntaxFactory.IdentifierName(calls[n.Expression.ToString()].Name)));
        // Preserve the exact MyIni.Get(...).ToString("") behavior while sharing
        // the repetitive call syntax. Only explicitly identified MyIni locals,
        // fields and parameters are considered, and each argument is evaluated once.
        int iniStrings = AliasIniConversion(ref root, "ToString", "PackedIniString",
            expression => expression.IsKind(SyntaxKind.StringLiteralExpression),
            expression => expression is LiteralExpressionSyntax literal && literal.Token.ValueText == "",
            allowNoFallback: false);
        int iniInts = AliasIniConversion(ref root, "ToInt32", "PackedIniInt32", IsInt32Literal,
            expression => expression is LiteralExpressionSyntax integer && integer.Token.Value is int zero && zero == 0);
        int iniFlags = AliasIniConversion(ref root, "ToBoolean", "PackedIniBoolean",
            expression => expression.IsKind(SyntaxKind.TrueLiteralExpression) || expression.IsKind(SyntaxKind.FalseLiteralExpression),
            expression => expression.IsKind(SyntaxKind.FalseLiteralExpression));
        int iniLongs = AliasIniConversion(ref root, "ToInt64", "PackedIniInt64",
            expression => IsInt32Literal(expression) || NumericLiteralValue(expression) is long,
            expression => expression is LiteralExpressionSyntax number && (Equals(number.Token.Value, 0) || Equals(number.Token.Value, 0L)));
        int iniDoubles = AliasIniConversion(ref root, "ToDouble", "PackedIniDouble",
            expression => IsInt32Literal(expression) || NumericLiteralValue(expression) is double,
            expression => expression is LiteralExpressionSyntax number && Equals(number.Token.Value, 0));
        // Keep the default MyIni parser and its return value, including failed parses.
        bool shareParse = Path.GetFileName(Path.GetDirectoryName(input)) == "CarrierCommander";
        if (shareParse)
        {
            var parses = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(call =>
                call.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "TryParse"
                && member.Expression is IdentifierNameSyntax receiver && IsUnambiguousIni(receiver)
                && call.ArgumentList.Arguments.Count == 1 && call.ArgumentList.Arguments[0].NameColon == null).ToArray();
            shareParse = parses.Length >= 12;
            if (shareParse) root = root.ReplaceNodes(parses, (_, call) => {
                var receiver = ((MemberAccessExpressionSyntax)call.Expression).Expression;
                return call.WithExpression(SyntaxFactory.IdentifierName("PackedParseIni"))
                    .WithArgumentList(call.ArgumentList.WithArguments(call.ArgumentList.Arguments.Insert(0,SyntaxFactory.Argument(receiver))));
            });
        }
        var iniConstructors = root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Where(n =>
            n.Type is IdentifierNameSyntax name && name.Identifier.ValueText == "MyIni"
            && n.ArgumentList?.Arguments.Count == 0 && n.Initializer == null
            && n.Ancestors().OfType<ClassDeclarationSyntax>().Count() == 1
            && n.Ancestors().OfType<ClassDeclarationSyntax>().First().Identifier.ValueText == "Program").ToArray();
        if (iniConstructors.Length >= 4)
            root = root.ReplaceNodes(iniConstructors, (_, rewritten) =>
                SyntaxFactory.InvocationExpression(SyntaxFactory.IdentifierName("PackedNewIni")).WithTriviaFrom(rewritten));
        string nativeHelpers="";
        var nativeProgram=root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c=>c.Identifier.ValueText=="Program");
        if(nativeProgram.BaseList?.Types.Any(t=>t.Type.ToString()=="MyGridProgram")==true
            && !nativeProgram.Members.Any(m=>m is FieldDeclarationSyntax f&&f.Declaration.Variables.Any(v=>v.Identifier.ValueText is "Me" or "GridTerminalSystem")
                ||m is PropertyDeclarationSyntax p&&p.Identifier.ValueText is "Me" or "GridTerminalSystem"))
        {
            foreach(var pair in new[]{("GridTerminalSystem","PackedTerminalSystem","IMyGridTerminalSystem"),("Me.EntityId","PackedSelfId","long"),("Me.CubeGrid","PackedSelfGrid","IMyCubeGrid")})
            {
                var sites=root.DescendantNodes().OfType<ExpressionSyntax>().Where(n=>n.ToString()==pair.Item1
                    && !(n is IdentifierNameSyntax id && id.Parent is MemberAccessExpressionSyntax access && access.Name==id)
                    && n.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText=="Program"
                    && !n.Ancestors().OfType<InvocationExpressionSyntax>().Any(i=>i.Expression.ToString()=="nameof")
                    && NativeReceiverUnshadowed(n,pair.Item1.Split('.')[0])).ToArray();
                if(sites.Length<5)continue;
                root=root.ReplaceNodes(sites,(_,rewritten)=>SyntaxFactory.IdentifierName(pair.Item2).WithTriviaFrom(rewritten));
                nativeHelpers+=pair.Item3+" "+pair.Item2+"{get{return "+pair.Item1+";}}";
            }
        }
        // Reuse the native grid lookup at Carrier Commander call sites. Pass the
        // receiver first so it is still evaluated before the block name.
        if (Path.GetFileName(Path.GetDirectoryName(input)) == "CarrierCommander")
        {
            var lookups = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(call =>
                call.Expression.ToString() == "PackedTerminalSystem.GetBlockWithName" && call.ArgumentList.Arguments.Count == 1).ToArray();
            if (lookups.Length > 8)
            {
                root = root.ReplaceNodes(lookups, (_, call) => call.WithExpression(SyntaxFactory.IdentifierName("PackedNamedBlock"))
                    .WithArgumentList(call.ArgumentList.WithArguments(call.ArgumentList.Arguments.Insert(0,
                        SyntaxFactory.Argument(SyntaxFactory.IdentifierName("PackedTerminalSystem"))))));
                nativeHelpers += "static IMyTerminalBlock PackedNamedBlock(IMyGridTerminalSystem grid,string name){return grid.GetBlockWithName(name);}";
                var timers = root.DescendantNodes().OfType<BinaryExpressionSyntax>().Where(cast =>
                    cast.IsKind(SyntaxKind.AsExpression) && cast.Right.ToString() == "IMyTimerBlock"
                    && cast.Left is InvocationExpressionSyntax lookup && lookup.Expression.ToString() == "PackedNamedBlock").ToArray();
                if (timers.Length >= 8)
                {
                    root = root.ReplaceNodes(timers, (_, cast) => ((InvocationExpressionSyntax)cast.Left)
                        .WithExpression(SyntaxFactory.IdentifierName("PackedNamedTimer")).WithTriviaFrom(cast));
                    nativeHelpers += "static IMyTimerBlock PackedNamedTimer(IMyGridTerminalSystem grid,string name){return PackedNamedBlock(grid,name) as IMyTimerBlock;}";
                }
            }
            var listeners = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(call =>
                call.Expression.ToString() == "IGC.RegisterBroadcastListener" && call.ArgumentList.Arguments.Count == 1
                && call.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText == "Program"
                && NativeReceiverUnshadowed(call, "IGC")).ToArray();
            if (listeners.Length >= 6)
            {
                root = root.ReplaceNodes(listeners, (_, call) => call.WithExpression(SyntaxFactory.IdentifierName("PackedListen"))
                    .WithArgumentList(call.ArgumentList.WithArguments(call.ArgumentList.Arguments.Insert(0,
                        SyntaxFactory.Argument(SyntaxFactory.IdentifierName("IGC"))))));
                nativeHelpers += "static IMyBroadcastListener PackedListen(IMyIntergridCommunicationSystem igc,string tag){return igc.RegisterBroadcastListener(tag);}";
            }
            var ids = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(call =>
                call.Expression.ToString() == "long.TryParse" && call.ArgumentList.Arguments.Count == 2
                && call.ArgumentList.Arguments[1].RefKindKeyword.IsKind(SyntaxKind.OutKeyword)
                && call.ArgumentList.Arguments.All(arg => arg.NameColon == null)).ToArray();
            if (ids.Length >= 6)
            {
                root = root.ReplaceNodes(ids, (_, call) => call.WithExpression(SyntaxFactory.IdentifierName("PackedTryLong")));
                nativeHelpers += "static bool PackedTryLong(string text,out long value){return long.TryParse(text,out value);}";
            }
        }
        string helpers = """
static readonly Vector3D PackedZeroVector=Vector3D.Zero;
const MyShipConnectorStatus PackedConnected=MyShipConnectorStatus.Connected;
const StringComparison PackedIgnoreCase=StringComparison.OrdinalIgnoreCase,PackedExactCase=StringComparison.Ordinal;
static readonly System.Globalization.CultureInfo PackedInvariantNumbers=System.Globalization.CultureInfo.InvariantCulture;
static Vector3D PackedNormalize(Vector3D value){return Vector3D.Normalize(value);}
static double PackedDot(Vector3D left,Vector3D right){return Vector3D.Dot(left,right);}
static bool PackedWhiteSpace(string value){return string.IsNullOrWhiteSpace(value);}
static bool PackedNullOrEmpty(string value){return string.IsNullOrEmpty(value);}
""";
        helpers += "const long PackedLongMax=long.MaxValue,PackedLongMin=long.MinValue;static long PackedUtcTicks{get{return DateTime.UtcNow.Ticks;}}";
        helpers+=nativeHelpers;
        // The generated MyIni readers have one typed overload each. Bind their common section once.
        var sectionSites = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(c => c.Expression is IdentifierNameSyntax id && new[] {"PackedIniString","PackedIniInt32","PackedIniInt64","PackedIniBoolean","PackedIniDouble"}.Contains(id.Identifier.ValueText)
                && c.ArgumentList.Arguments.Count >= 3 && c.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax s && s.IsKind(SyntaxKind.StringLiteralExpression))
            .GroupBy(c => (method: c.Expression.ToString(), section: c.ArgumentList.Arguments[1].Expression.ToString()))
            .Where(g => g.Count() >= 12).ToArray();
        var sections = new Dictionary<InvocationExpressionSyntax,string>();
        foreach (var group in sectionSites)
        {
            string name = "PackedReadSection" + sections.Count;
            while (root.DescendantTokens().Any(t => t.ValueText == name)) name += "_";
            string type = group.Key.method switch { "PackedIniString" => "string", "PackedIniBoolean" => "bool", "PackedIniInt64" => "long", "PackedIniDouble" => "double", _ => "int" };
            string fallback = type == "string" ? "\"\"" : type == "bool" ? "false" : "0";
            helpers += "static " + type + " " + name + "(MyIni ini,string key," + type + " fallback=" + fallback + "){return " + group.Key.method
                + "(ini," + group.Key.section + ",key,fallback);}";
            foreach (var site in group) sections.Add(site,name);
        }
        root = root.ReplaceNodes(sections.Keys, (site, updated) => updated.WithExpression(SyntaxFactory.IdentifierName(sections[site]))
            .WithArgumentList(updated.ArgumentList.WithArguments(updated.ArgumentList.Arguments.RemoveAt(1))));
        if (shareParse) helpers += "static bool PackedParseIni(MyIni ini,string text){return ini.TryParse(text);}";
        if (base64Calls >= 3) helpers += "\nstatic string PackedBase64(byte[] value){return System.Convert.ToBase64String(value);}\n";
        if (iniStrings > 0) helpers += "\nstatic string PackedIniString(MyIni value,string section,string key,string fallback=\"\"){return value.Get(section,key).ToString(fallback);}\n";
        if (iniInts > 0) helpers += "\nstatic int PackedIniInt32(MyIni value,string section,string key,int fallback=0){return value.Get(section,key).ToInt32(fallback);}\n";
        if (iniFlags > 0) helpers += "\nstatic bool PackedIniBoolean(MyIni value,string section,string key,bool fallback=false){return value.Get(section,key).ToBoolean(fallback);}\n";
        if (iniLongs > 0) helpers += "\nstatic long PackedIniInt64(MyIni value,string section,string key,long fallback=0){return value.Get(section,key).ToInt64(fallback);}\n";
        if (iniDoubles > 0) helpers += "\nstatic double PackedIniDouble(MyIni value,string section,string key,double fallback=0){return value.Get(section,key).ToDouble(fallback);}\n";
        if (iniConstructors.Length >= 4) helpers += "\nstatic MyIni PackedNewIni(){return new MyIni();}\n";
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var members = CSharpSyntaxTree.ParseText("class X{" + helpers + "}").GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First().Members;
        File.WriteAllText(output, root.ReplaceNode(program, program.AddMembers(members.ToArray())).ToFullString());
        Console.WriteLine("Aliased " + nodes.Length + " constants, " + invocations.Length + " API calls and " + (iniStrings + iniInts + iniFlags + iniLongs + iniDoubles) + " MyIni reads");
    }

    static bool NativeReceiverUnshadowed(ExpressionSyntax node,string name)
    {
        var method=node.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault();
        if(method==null)return false;
        return !method.DescendantNodes().Any(n=>n is VariableDeclaratorSyntax v&&v.Identifier.ValueText==name
            ||n is ParameterSyntax p&&p.Identifier.ValueText==name||n is ForEachStatementSyntax f&&f.Identifier.ValueText==name
            ||n is CatchDeclarationSyntax c&&c.Identifier.ValueText==name||n is SingleVariableDesignationSyntax d&&d.Identifier.ValueText==name);
    }
    // MyIni.Get cannot change a plain primitive local, parameter or nonvolatile
    // field. Such reads can move across Get; properties and expressions cannot.
    static int AliasIniConversion(ref SyntaxNode root, string method, string alias,
        Func<ExpressionSyntax, bool> isLiteral, Func<ExpressionSyntax, bool> isDefault, bool allowNoFallback = true)
    {
        var reads = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(n =>
            n.Expression is MemberAccessExpressionSyntax conversion && conversion.Name.Identifier.ValueText == method
            && (allowNoFallback && n.ArgumentList.Arguments.Count == 0 || n.ArgumentList.Arguments.Count == 1
                && n.ArgumentList.Arguments[0].NameColon == null && n.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.None)
                && (isLiteral(n.ArgumentList.Arguments[0].Expression) || IsSimpleIniFallback(n.ArgumentList.Arguments[0].Expression, method)))
            && conversion.Expression is InvocationExpressionSyntax get && get.Expression is MemberAccessExpressionSyntax access
            && access.Name.Identifier.ValueText == "Get" && access.Expression is IdentifierNameSyntax receiver
            && IsUnambiguousIni(receiver) && get.ArgumentList.Arguments.Count == 2
            && get.ArgumentList.Arguments.All(a => a.NameColon == null && a.RefKindKeyword.IsKind(SyntaxKind.None))).ToArray();
        if (reads.Length < 3) return 0;
        root = root.ReplaceNodes(reads, (original, rewritten) => {
            var get = (InvocationExpressionSyntax)((MemberAccessExpressionSyntax)rewritten.Expression).Expression;
            var access = (MemberAccessExpressionSyntax)get.Expression;
            var args = new List<ArgumentSyntax> { SyntaxFactory.Argument(access.Expression), get.ArgumentList.Arguments[0], get.ArgumentList.Arguments[1] };
            if (rewritten.ArgumentList.Arguments.Count == 1 && !isDefault(rewritten.ArgumentList.Arguments[0].Expression))
                args.Add(rewritten.ArgumentList.Arguments[0]);
            return SyntaxFactory.InvocationExpression(SyntaxFactory.IdentifierName(alias), SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(args))).WithTriviaFrom(rewritten);
        });
        return reads.Length;
    }
    static bool IsSimpleIniFallback(ExpressionSyntax expression, string conversion)
    {
        if (expression is not IdentifierNameSyntax identifier) return false;
        string expected = conversion switch {
            "ToString" => "string", "ToBoolean" => "bool", "ToInt32" => "int",
            "ToInt64" => "long", "ToDouble" => "double", _ => ""
        };
        var method = identifier.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault();
        if (method == null || expected.Length == 0) return false;
        if (identifier.Ancestors().TakeWhile(node => node != method)
            .Any(node => node is AnonymousFunctionExpressionSyntax || node is LocalFunctionStatementSyntax)) return false;
        string name = identifier.Identifier.ValueText;
        if (method.DescendantNodes().Any(node => node is ForEachStatementSyntax loop && loop.Identifier.ValueText == name
            || node is CatchDeclarationSyntax caught && caught.Identifier.ValueText == name
            || node is SingleVariableDesignationSyntax pattern && pattern.Identifier.ValueText == name)) return false;
        var locals = method.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Where(variable => variable.Identifier.ValueText == name).ToArray();
        if (locals.Length > 0)
        {
            // A declaration in a sibling scope must not disguise a property read.
            return locals.Length == 1 && locals[0].Parent is VariableDeclarationSyntax declaration
                && declaration.Type is PredefinedTypeSyntax localType && localType.Keyword.ValueText == expected
                && declaration.Parent is LocalDeclarationStatementSyntax statement
                && statement.Parent is BlockSyntax block && block.Span.Contains(identifier.Span)
                && statement.SpanStart < identifier.SpanStart;
        }
        var parameters = method.ParameterList.Parameters.Where(parameter => parameter.Identifier.ValueText == name).ToArray();
        if (parameters.Length > 0)
            return parameters.Length == 1 && parameters[0].Modifiers.Count == 0
                && parameters[0].Type is PredefinedTypeSyntax parameterType && parameterType.Keyword.ValueText == expected;
        var type = identifier.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault();
        if (type == null) return false;
        var fields = type.Members.OfType<FieldDeclarationSyntax>()
            .Where(field => field.Declaration.Variables.Any(variable => variable.Identifier.ValueText == name)).ToArray();
        return fields.Length == 1 && !fields[0].Modifiers.Any(SyntaxKind.VolatileKeyword)
            && fields[0].Declaration.Type is PredefinedTypeSyntax fieldType && fieldType.Keyword.ValueText == expected;
    }
    static bool IsInt32Literal(ExpressionSyntax expression)
    {
        return NumericLiteralValue(expression) is int;
    }
    static object NumericLiteralValue(ExpressionSyntax expression)
    {
        if (expression is PrefixUnaryExpressionSyntax unary
            && (unary.IsKind(SyntaxKind.UnaryMinusExpression) || unary.IsKind(SyntaxKind.UnaryPlusExpression)))
            expression = unary.Operand;
        return expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.NumericLiteralExpression)
            ? literal.Token.Value : null;
    }
    static bool IsUnambiguousIni(IdentifierNameSyntax receiver)
    {
        var method = receiver.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault();
        if (method == null) return false;
        string name = receiver.Identifier.ValueText;
        if (method.DescendantNodes().OfType<ForEachStatementSyntax>().Any(n => n.Identifier.ValueText == name)
            || method.DescendantNodes().OfType<CatchDeclarationSyntax>().Any(n => n.Identifier.ValueText == name)
            || method.DescendantNodes().OfType<SingleVariableDesignationSyntax>().Any(n => n.Identifier.ValueText == name)) return false;
        var declarations = method.DescendantNodes().OfType<VariableDeclarationSyntax>()
            .SelectMany(d => d.Variables.Where(v => v.Identifier.ValueText == name).Select(v => (Declaration: d, Variable: v))).ToArray();
        var parameters = method.DescendantNodes().OfType<ParameterSyntax>().Where(p => p.Identifier.ValueText == name).ToArray();
        if (declarations.Length + parameters.Length > 0)
            return declarations.All(pair => pair.Declaration.Type.ToString() == "MyIni" || pair.Declaration.Type.IsVar && pair.Variable.Initializer?.Value is ObjectCreationExpressionSyntax create && create.Type.ToString() == "MyIni")
                && parameters.All(p => p.Type?.ToString() == "MyIni");
        var type = receiver.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault();
        if (type == null) return false;
        var fields = type.Members.OfType<FieldDeclarationSyntax>().SelectMany(f => f.Declaration.Variables
            .Where(v => v.Identifier.ValueText == name).Select(v => f.Declaration.Type.ToString())).ToArray();
        return fields.Length > 0 && fields.All(t => t == "MyIni");
    }
}
