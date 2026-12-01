using Microsoft.CodeAnalysis;using Microsoft.CodeAnalysis.CSharp;using Microsoft.CodeAnalysis.CSharp.Syntax;
static class TextPacking{    public static string PackText(string source, bool shareBooleanLiterals = false)
    {
        var root=CSharpSyntaxTree.ParseText(source).GetRoot();
        if (shareBooleanLiterals) root = ShareBooleanLiterals(root);
        var shortText=new ShortTextPacker(root, shareBooleanLiterals);
        var packer=new TextPacker();var changed=packer.Visit(shortText.Visit(root));
        var program=changed.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c=>c.Identifier.ValueText=="Program");
        var helpers=packer.Helpers();
        if (shareBooleanLiterals) helpers=packer.PreferPairGrammar(helpers);
        var members=CSharpSyntaxTree.ParseText("class X{"+shortText.Helpers()+helpers+"}").GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First().Members;
        return changed.ReplaceNode(program,program.AddMembers(members.ToArray())).ToFullString();
    }
    static SyntaxNode ShareBooleanLiterals(SyntaxNode root)
    {
        var program = root.DescendantNodes().OfType<ClassDeclarationSyntax>().First(c => c.Identifier.ValueText == "Program");
        var used = root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText).ToHashSet();
        var updated = program;
        foreach (bool flag in new[] { false, true })
        {
            var kind = flag ? SyntaxKind.TrueLiteralExpression : SyntaxKind.FalseLiteralExpression;
            var sites = updated.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(n => n.IsKind(kind)).ToArray();
            if (sites.Length == 0) continue;
            string name = flag ? "PackedTrue" : "PackedFalse";
            while (!used.Add(name)) name += "_";
            updated = updated.ReplaceNodes(sites, (literal, _) => SyntaxFactory.IdentifierName(name).WithTriviaFrom(literal));
            updated = updated.AddMembers(SyntaxFactory.ParseMemberDeclaration("const bool " + name + " = " + (flag ? "true" : "false") + ";"));
        }
        return root.ReplaceNode(program, updated);
    }
    class ShortTextPacker : CSharpSyntaxRewriter
    {
        readonly Dictionary<string,string> names=new(StringComparer.Ordinal);
        public ShortTextPacker(SyntaxNode root, bool includeDelimiters)
        {
            var used=root.DescendantTokens().Where(t=>t.IsKind(SyntaxKind.IdentifierToken)).Select(t=>t.ValueText).ToHashSet();
            var values=root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(n=>n.IsKind(SyntaxKind.StringLiteralExpression)).Select(n=>n.Token.ValueText)
                .Where(s=>(includeDelimiters || s.Length>=3)&&s.Length<=40&&s.All(c=>c>=32&&c<=126))
                .GroupBy(s=>s,StringComparer.Ordinal)
                .Where(g=>includeDelimiters
                    ? g.Key.Length<12 ? g.Count()>=2 && (g.Key.Length+1)*g.Count()>g.Key.Length+5 : g.Count()*5>g.Key.Length*.75+5
                    : g.Key.Length<12 ? g.Count()>=3 && (g.Key.Length+1)*g.Count()>g.Key.Length+16 : g.Count()*5>g.Key.Length/2.0+16)
                .OrderByDescending(g=>g.Key.Length*g.Count()).ThenBy(g=>g.Key,StringComparer.Ordinal).Take(includeDelimiters?512:256);
            int serial=0;
            foreach(var group in values)
            {
                string name;do{name="PackedShortText"+(serial++);}while(used.Contains(name));
                used.Add(name);names.Add(group.Key,name);
            }
        }
        public override SyntaxNode VisitLiteralExpression(LiteralExpressionSyntax node)
        {
            return node.IsKind(SyntaxKind.StringLiteralExpression)&&names.TryGetValue(node.Token.ValueText,out string name)
                ?SyntaxFactory.IdentifierName(name).WithTriviaFrom(node):base.VisitLiteralExpression(node);
        }
        public string Helpers()=>string.Concat(names.Select(p=>"const string "+p.Value+"="+SymbolDisplay.FormatLiteral(p.Key,true)+";"));
    }
    class TextPacker : CSharpSyntaxRewriter
    {
        public List<string> Values=new();Dictionary<string,int> indexes=new();
        public string PreferPairGrammar(string fallback)
        {
            if (Values.Count < 128 || Values.Sum(s=>s.Length) < 4000) return fallback;
            var texts = Values.Select(s=>s.Select(c=>(int)c).ToArray()).ToArray();
            var rules = new List<int>();
            var depth = new int[1024];
            var length = Enumerable.Repeat(1,1024).ToArray();
            string best = fallback;
            List<int> bestRules=null;
            int bestWidth=0;
            for (int symbol=128; symbol<1024; symbol++)
            {
                var counts = new Dictionary<int,int>();
                foreach (var text in texts)
                    for (int j=1;j<text.Length;j++)
                    {
                        int left=text[j-1], right=text[j];
                        if (Math.Max(depth[left],depth[right])>=9 || length[left]+length[right]>128) continue;
                        int pair=(left<<10)|right;
                        counts.TryGetValue(pair,out int count);
                        counts[pair]=count+1;
                    }
                if (counts.Count==0) break;
                var selected=counts.OrderByDescending(p=>p.Value).ThenBy(p=>p.Key).First();
                if (selected.Value<2) break;
                int a=selected.Key>>10, b=selected.Key&1023;
                rules.Add(a);
                rules.Add(b);
                depth[symbol]=Math.Max(depth[a],depth[b])+1;
                length[symbol]=length[a]+length[b];
                for (int i=0;i<texts.Length;i++)
                {
                    var text=texts[i];
                    int n=0;
                    for (int j=0;j<text.Length;j++)
                        if (text[j]==a && j+1<text.Length && text[j+1]==b) {text[n++]=symbol;j++;}
                        else text[n++]=text[j];
                    if (n!=text.Length) Array.Resize(ref texts[i],n);
                }
                if ((symbol+1)%32!=0) continue;
                int width=symbol<256?8:symbol<512?9:10;
                var candidate=GrammarHelpers(texts,rules,width);
                if (candidate!=null && candidate.Length<best.Length)
                {
                    best=candidate;
                    bestRules=new List<int>(rules);
                    bestWidth=width;
                }
            }
            if (bestRules!=null)
            {
                var phrases=Enumerable.Range(0,128).Select(c=>((char)c).ToString()).ToList();
                for (int i=0;i<bestRules.Count;i+=2) phrases.Add(phrases[bestRules[i]]+phrases[bestRules[i+1]]);
                var byFirst=Enumerable.Range(128,bestRules.Count/2).ToLookup(i=>phrases[i][0]);
                // Greedy replacements learn the rules. The final parse can reuse any
                // rule, including one crossing two former replacement boundaries.
                int[] Segment(string value)
                {
                    var costs=new int[value.Length+1];
                    var choice=new int[value.Length];
                    for (int j=value.Length-1;j>=0;j--)
                    {
                        choice[j]=value[j]; costs[j]=1+costs[j+1];
                        foreach (int code in byFirst[value[j]])
                        {
                            string phrase=phrases[code];
                            int end=j+phrase.Length;
                            if (end<=value.Length && 1+costs[end]<costs[j] && string.CompareOrdinal(value,j,phrase,0,phrase.Length)==0)
                            {choice[j]=code; costs[j]=1+costs[end];}
                        }
                    }
                    var tokens=new List<int>(costs[0]);
                    for (int j=0;j<value.Length;j+=phrases[choice[j]].Length) tokens.Add(choice[j]);
                    return tokens.ToArray();
                }
                string optimal=GrammarHelpers(Values.Select(Segment).ToArray(),bestRules,bestWidth);
                if (optimal!=null && optimal.Length<best.Length) best=optimal;
            }
            if (best!=fallback) Console.WriteLine("Pair grammar saves "+(fallback.Length-best.Length)+" additional source characters.");
            return best;
        }

        // Each message has independent token offsets. A request expands only its own
        // binary trees, with at most nine nested rules and two visits per output char.
        string GrammarHelpers(int[][] texts,List<int> rules,int width)
        {
            int total=rules.Count+texts.Sum(t=>t.Length);
            if (total>32767) return null;
            var offsets=new System.Text.StringBuilder();
            int start=rules.Count;
            foreach (var text in texts) {offsets.Append((char)(16384+start));start+=text.Length;}
            offsets.Append((char)(16384+start));
            var bits=new System.Text.StringBuilder();
            int buffer=0, used=0;
            foreach(int token in rules.Concat(texts.SelectMany(t=>t)))
            {
                buffer|=token<<used;
                used+=width;
                if(used>=15) {bits.Append((char)(16384+(buffer&32767)));buffer>>=15;used-=15;}
            }
            if(used>0) bits.Append((char)(16384+buffer));
            bits.Append((char)16384); // Allow a cross-word read of the final token.
            int ReadToken(int index)
            {
                int position=index*width, word=position/15;
                int window=(bits[word]-16384)|((bits[word+1]-16384)<<15);
                return (window>>(position%15))&((1<<width)-1);
            }
            void AppendToken(System.Text.StringBuilder output,int symbol)
            {
                if (symbol<128) {output.Append((char)symbol);return;}
                int pair=(symbol-128)*2;
                AppendToken(output,ReadToken(pair));
                AppendToken(output,ReadToken(pair+1));
            }
            for (int i=0;i<Values.Count;i++)
            {
                var decoded=new System.Text.StringBuilder();
                for (int j=offsets[i]-16384;j<offsets[i+1]-16384;j++) AppendToken(decoded,ReadToken(j));
                if (!string.Equals(decoded.ToString(),Values[i],StringComparison.Ordinal))
                    throw new InvalidOperationException("Carrier grammar roundtrip failed at text "+i);
            }
            return "const string PackedGrammar="+SymbolDisplay.FormatLiteral(bits.ToString(),true)+",PackedOffsets="+SymbolDisplay.FormatLiteral(offsets.ToString(),true)+";"
                +"static readonly string[] DecodedText=new string["+texts.Length+"];"
                +"static int PackedToken(int p){p*="+width+";int i=p/15;return ((PackedGrammar[i]-16384|(PackedGrammar[i+1]-16384)<<15)>>(p%15))&"+((1<<width)-1)+";}"
                +"static void PackedExpand(System.Text.StringBuilder s,int t){if(t<128)s.Append((char)t);else{int p=(t-128)*2;PackedExpand(s,PackedToken(p));PackedExpand(s,PackedToken(p+1));}}"
                +"static string DecodeText(int n){if(DecodedText[n]!=null)return DecodedText[n];var s=new System.Text.StringBuilder();for(int p=PackedOffsets[n]-16384;p<PackedOffsets[n+1]-16384;p++)PackedExpand(s,PackedToken(p));return DecodedText[n]=s.ToString();}";
        }
        public override SyntaxNode VisitLiteralExpression(LiteralExpressionSyntax node)
        {
            if(!node.IsKind(SyntaxKind.StringLiteralExpression))return base.VisitLiteralExpression(node);
            string value=node.Token.ValueText;
            if(value.Length<12 || value.Any(c=>c>127) || node.Ancestors().Any(a=> a is ParameterSyntax || a is SwitchLabelSyntax || a is AttributeSyntax || a is ConstantPatternSyntax || a is FieldDeclarationSyntax f && f.Modifiers.Any(SyntaxKind.ConstKeyword) || a is LocalDeclarationStatementSyntax l && l.Modifiers.Any(SyntaxKind.ConstKeyword)))return base.VisitLiteralExpression(node);
            if(!indexes.TryGetValue(value,out int index)){index=Values.Count;indexes[value]=index;Values.Add(value);}
            return SyntaxFactory.ParseExpression("DecodeText("+index+")").WithTriviaFrom(node);
        }
        public string Helpers()
        {
            string Encode(string s){var b=new System.Text.StringBuilder();b.Append((char)(0x4000+s.Length%2));for(int i=0;i<s.Length;i+=2)b.Append((char)(0x4000+s[i]*128+(i+1<s.Length?s[i+1]:0)));return b.ToString();}
            foreach(string s in Values){string e=Encode(s);var a=new char[(e.Length-1)*2-(e[0]&1)];for(int i=0;i<a.Length;i++)a[i]=(char)(((e[i/2+1]-16384)>>(i%2==0?7:0))&127);if(new string(a)!=s)throw new Exception("Text roundtrip failed");}
            // Encode emits only characters above ASCII, so this delimiter
            // cannot occur in any encoded entry, including original pipe text.
            string Pool(IEnumerable<string> entries)
            {
                var encoded = entries.Select(Encode).ToArray();
                return encoded.Length < 12
                    ? "{" + string.Join(",", encoded.Select(value => SymbolDisplay.FormatLiteral(value, true))) + "}"
                    : SymbolDisplay.FormatLiteral(string.Join("|", encoded), true) + ".Split('|')";
            }
            var coded=Values.ToArray(); var words=new Dictionary<int,string>(); double saving=0;
            foreach(int code in Enumerable.Range(1,31).Where(code=>Values.All(value=>!value.Contains((char)code))))
            {
                var counts=new Dictionary<string,int>(StringComparer.Ordinal);
                foreach(string value in coded)
                {
                    var matches=System.Text.RegularExpressions.Regex.Matches(value,@"[A-Za-z_][A-Za-z0-9_]*");
                    for(int start=0;start<matches.Count;start++)
                    for(int end=start;end<matches.Count&&end<start+5;end++)
                    {
                        int length=matches[end].Index+matches[end].Length-matches[start].Index;
                        if(length>64)break;
                        string phrase=value.Substring(matches[start].Index,length);
                        if(phrase.Any(c=>c<32))break;
                        if(length<4)continue;
                        counts.TryGetValue(phrase,out int count);counts[phrase]=count+1;
                    }
                }
                var choice=counts.Select(pair=>new{Word=pair.Key,Score=pair.Value*(pair.Key.Length-1)*.5-pair.Key.Length-5})
                    .OrderByDescending(pair=>pair.Score).ThenBy(pair=>pair.Word,StringComparer.Ordinal).FirstOrDefault();
                if(choice==null||choice.Score<=0)break;
                words[code]=choice.Word;saving+=choice.Score;
                for(int i=0;i<coded.Length;i++)coded[i]=coded[i].Replace(choice.Word,((char)code).ToString());
            }
            if(saving>250)
            {
                for(int i=0;i<coded.Length;i++)
                {
                    string expanded=string.Concat(coded[i].Select(c=>words.TryGetValue(c,out string word)?word:c.ToString()));
                    if(expanded!=Values[i])throw new Exception("Shared-word text roundtrip failed");
                }
                return PreferFragments("static readonly string[] PackedText="+Pool(coded)+";static readonly string[] PackedWords={"
                    +string.Join(",",Enumerable.Range(0,words.Keys.Max()+1).Select(code=>words.TryGetValue(code,out string word)?SymbolDisplay.FormatLiteral(word,true):"null"))
                    +"};static readonly string[] DecodedText=new string["+Values.Count+"];static string DecodeText(int n){if(DecodedText[n]!=null)return DecodedText[n];string s=PackedText[n];int length=(s.Length-1)*2-(s[0]&1);var text=new System.Text.StringBuilder(length);for(int i=0;i<length;i++){char c=(char)(((s[i/2+1]-16384)>>(i%2==0?7:0))&127);if(c<PackedWords.Length&&PackedWords[c]!=null)text.Append(PackedWords[c]);else text.Append(c);}return DecodedText[n]=text.ToString();}");
            }
            return PreferFragments("static readonly string[] PackedText="+Pool(Values)+";static readonly string[] DecodedText=new string["+Values.Count+"];static string DecodeText(int n){if(DecodedText[n]!=null)return DecodedText[n];string s=PackedText[n];char[] a=new char[(s.Length-1)*2-(s[0]&1)];for(int i=0;i<a.Length;i++)a[i]=(char)(((s[i/2+1]-16384)>>(i%2==0?7:0))&127);return DecodedText[n]=new string(a);}");
        }

        // A bounded, lazy fragment dictionary also shares substrings inside long
        // checkpoint keys. Entries reference only earlier fragments, never callers.
        // The old codec remains the fallback unless this saves substantial source.
        string PreferFragments(string fallback)
        {
            if(Values.Count<12||Values.Sum(s=>s.Length)<4000||Values.Count+192>=0x5800)return fallback;
            var coded=Values.ToArray();var fragments=new List<string>();var depths=new List<int>();var expandedLengths=new List<int>();
            int Cost(string text)
            {int cost=0,run=0;foreach(char c in text){if(c<128)run++;else{cost+=(run+1)/2+1;run=0;}}return cost+(run+1)/2;}
            for(int round=0;round<192;round++)
            {
                var counts=new Dictionary<string,int>(StringComparer.Ordinal);
                foreach(string text in coded)
                    for(int start=0;start<text.Length-3;start++)
                        for(int length=4;length<=48&&start+length<=text.Length;length++)
                        {string part=text.Substring(start,length);counts.TryGetValue(part,out int count);counts[part]=count+1;}
                string choice=null;double best=0;int choiceDepth=0,choiceLength=0;
                foreach(var pair in counts)
                {
                    if(pair.Value<2)continue;
                    int weight=0,depth=1,expanded=0;
                    foreach(char c in pair.Key)
                        if(c<128){weight++;expanded++;}
                        else{int index=c-0x8000-Values.Count;weight+=2;depth=Math.Max(depth,depths[index]+1);expanded+=expandedLengths[index];}
                    if(depth>4||expanded>256)continue;
                    double score=pair.Value*(weight*.5-1)-Cost(pair.Key)-1;
                    if(score>best||score==best&&score>0&&StringComparer.Ordinal.Compare(pair.Key,choice)<0)
                    {choice=pair.Key;best=score;choiceDepth=depth;choiceLength=expanded;}
                }
                if(choice==null)break;
                string token=((char)(0x8000+Values.Count+fragments.Count)).ToString();
                var next=coded.Select(s=>s.Replace(choice,token)).ToArray();
                if(coded.Sum(Cost)-next.Sum(Cost)<=Cost(choice)+1)break;
                coded=next;fragments.Add(choice);depths.Add(choiceDepth);expandedLengths.Add(choiceLength);
            }
            string EncodeFragment(string text)
            {
                var output=new System.Text.StringBuilder();
                for(int i=0;i<text.Length;i++)
                    if(text[i]>=128)output.Append(text[i]);
                    else if(i+1<text.Length&&text[i+1]<128){output.Append((char)(0x4000+text[i]*128+text[i+1]));i++;}
                    else output.Append((char)(256+text[i]));
                return output.ToString();
            }
            var packed=coded.Concat(fragments).Select(EncodeFragment).ToArray();var cache=new string[packed.Length];
            string Decode(int index)
            {
                if(cache[index]!=null)return cache[index];var text=new System.Text.StringBuilder();
                foreach(char c in packed[index])
                    if(c>=0x8000)text.Append(Decode(c-0x8000));
                    else if(c>=0x4000){text.Append((char)((c-0x4000)/128));text.Append((char)(c%128));}
                    else text.Append((char)(c-256));
                return cache[index]=text.ToString();
            }
            for(int i=0;i<Values.Count;i++)if(Decode(i)!=Values[i])throw new Exception("Fragment text roundtrip failed");
            // Both a pair and an odd tail emit their low seven bits last.
            // Pair headers occupy bit 14; masking the shifted value removes it.
            string candidate="static readonly string[] PackedText="+SymbolDisplay.FormatLiteral(string.Join("|",packed),true)+".Split('|');static readonly string[] DecodedText=new string["+packed.Length+"];static string DecodeText(int n){if(DecodedText[n]!=null)return DecodedText[n];var text=new System.Text.StringBuilder();foreach(char c in PackedText[n])if(c>=32768)text.Append(DecodeText(c-32768));else{if(c>=16384)text.Append((char)(c>>7&127));text.Append((char)(c&127));}return DecodedText[n]=text.ToString();}";
            if(candidate.Length>=fallback.Length-512)return fallback;
            Console.WriteLine("Fragment text packing saves "+(fallback.Length-candidate.Length)+" source characters with "+fragments.Count+" fragments (maximum depth "+depths.DefaultIfEmpty(0).Max()+").");
            return candidate;
        }
    }
}
