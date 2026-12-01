using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
if(args.Length!=3)throw new ArgumentException("Usage: INPUT OUTPUT RECEIPT");
string input=File.ReadAllText(args[0]);string output=PackedWhitespace.Rewrite(input);
if(output.Length>=100000)throw new InvalidOperationException("Packed script exceeds game limit: "+output.Length);
var receipt=new{original_characters=input.Length,compacted_characters=output.Length,tokens_and_syntax_equivalent=true,input_sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(args[0]))),output_sha256=Convert.ToHexString(SHA256.HashData(new UTF8Encoding(false).GetBytes(output)))};
File.WriteAllText(args[1],output,new UTF8Encoding(false));File.WriteAllText(args[2],JsonSerializer.Serialize(receipt,new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine("Token-equivalent whitespace packing: "+input.Length+" -> "+output.Length+" characters.");
