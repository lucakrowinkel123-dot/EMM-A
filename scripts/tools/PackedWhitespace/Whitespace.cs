using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Text;
public static class PackedWhitespace
{
 public static string Rewrite(string input)
 {
  var before=CSharpSyntaxTree.ParseText("class Program {\n"+input+"\n}").GetRoot();
  if(before.GetDiagnostics().Any(d=>d.Severity==DiagnosticSeverity.Error)||before.DescendantTrivia(descendIntoTrivia:true).Any(t=>t.IsDirective))throw new InvalidOperationException("Packed syntax invalid or contains directives.");
  var wrapped=before.DescendantTokens().ToArray();var tokens=wrapped.Skip(3).Take(wrapped.Length-5).ToArray();var output=new StringBuilder(input.Length);
  for(int i=0;i<tokens.Length;i++)
  {
   output.Append(tokens[i].Text);if(i+1==tokens.Length)continue;
   if(tokens[i].IsKind(SyntaxKind.InterpolatedStringTextToken)||tokens[i+1].IsKind(SyntaxKind.InterpolatedStringTextToken)
    ||tokens[i].IsKind(SyntaxKind.InterpolatedStringStartToken)||tokens[i].IsKind(SyntaxKind.InterpolatedVerbatimStringStartToken)||tokens[i+1].IsKind(SyntaxKind.InterpolatedStringEndToken))continue;
   var joined=SyntaxFactory.ParseTokens(tokens[i].Text+tokens[i+1].Text).Where(t=>t.Text.Length>0).ToArray();
   if(joined.Length!=2||joined[0].Text!=tokens[i].Text||joined[1].Text!=tokens[i+1].Text)output.Append(' ');
  }
  string result=output.ToString();var after=CSharpSyntaxTree.ParseText("class Program {\n"+result+"\n}").GetRoot();
  var a=before.DescendantTokens().Select(t=>t.RawKind+":"+t.Text);var b=after.DescendantTokens().Select(t=>t.RawKind+":"+t.Text);
  if(after.GetDiagnostics().Any(d=>d.Severity==DiagnosticSeverity.Error)||!a.SequenceEqual(b)||!SyntaxFactory.AreEquivalent(before,after))throw new InvalidOperationException("Packing changed tokens or syntax.");
  return result;
 }
}
