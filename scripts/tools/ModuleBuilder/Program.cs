using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.Json;

// Offline only. Emit explicit role sources from reviewed entry points/adapters and
// the existing navigation/mission library. Never transmit generated code at runtime.
if (args.Length != 2) throw new Exception("Usage: ModuleBuilder <scripts directory> <CarrierCommander|CarrierPilot|CarrierLcd|CarrierFleet|MinerCommander|MinerPilot>");
string root = Path.GetFullPath(args[0]), role = args[1];
string ship = role.StartsWith("Carrier") ? "Carrier" : "Miner";
var manifest = JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(Path.Combine(root, "modules.json")));
bool fleetRole = role == "CarrierFleet";
var sourceFiles = manifest[ship];
var baseline = sourceFiles.SelectMany(f => ReadMembers(File.ReadAllText(Path.Combine(root, f)))).ToList();
if (role.EndsWith("Inventory", StringComparison.Ordinal))
{
    Directory.CreateDirectory(Path.Combine(root, "generated"));
    File.WriteAllText(Path.Combine(root, "generated", ship + ".library.json"), JsonSerializer.Serialize(baseline.Select(m => new { name = Name(m), source = m.ToFullString() }), new JsonSerializerOptions { WriteIndented = true }));
    return;
}
var adapters = Directory.GetFiles(Path.Combine(root, "src", "Modules", role), "*.cs").Where(f => Path.GetFileName(f) != "RoleBoundary.cs").OrderBy(f => f, StringComparer.Ordinal)
    .SelectMany(f => ReadMembers(File.ReadAllText(f))).ToList();
if (fleetRole)
{
    foreach (string part in new[] { "FleetRegistration", "FleetTrafficMessages", "FleetRoutes", "FleetRecovery", "FleetBays",
        "FleetInspection", "FleetResume", "FleetEvents", "FleetMission", "FleetBorders", "HangarRecheck", "EnableGate", "RegistrationStore" })
        adapters.InsertRange(0, ReadMembers(File.ReadAllText(Path.Combine(root, "src", "Modules", "CarrierCommander", part + ".cs"))));
}
if (role == "CarrierCommander")
{
    var haul = ReadMembers(File.ReadAllText(Path.Combine(root, "hauling", "EntryPoints.cs"))).ToList();
    var implemented = adapters.Select(Name).ToHashSet(StringComparer.Ordinal);
    adapters.AddRange(haul.Where(member => !implemented.Contains(Name(member)) && Name(member) != "Save"));
}
adapters.AddRange(ReadMembers(File.ReadAllText(Path.Combine(root, "src", "Modules", "OperationJournal.cs"))));
adapters.AddRange(Directory.GetFiles(Path.Combine(root, "src", "Modules", "Shared"), "*.cs").OrderBy(f => f, StringComparer.Ordinal).SelectMany(f => ReadMembers(File.ReadAllText(f))));
if (fleetRole || role == "CarrierCommander")
{
    // Role adapters can replace shared implementations and fleet entry points.
    var overrides = ReadMembers(File.ReadAllText(Path.Combine(root, "src", "Modules", role, "RoleBoundary.cs"))).ToList();
    var names = overrides.Select(Name).ToHashSet(StringComparer.Ordinal);
    adapters = adapters.Where(m => !names.Contains(Name(m))).Concat(overrides).ToList();
}
var replaced = new HashSet<string>(adapters.Select(Name), StringComparer.Ordinal);
var members = baseline.Where(m => !replaced.Contains(Name(m))).Concat(adapters).ToList();
// The coordinator query is an offline-model convenience; game grants use the
// persisted owner journal directly. A new caller will fail compilation visibly.
if (role == "CarrierCommander")
    members = members.Select(member => member is ClassDeclarationSyntax type && type.Identifier.ValueText is "FleetCoordinator" or "FleetTraffic"
        ? type.WithMembers(SyntaxFactory.List(type.Members.Where(part => part is not MethodDeclarationSyntax method
            || !(method.Identifier.ValueText == "Granted" || method.Identifier.ValueText == "Grant" && method.ParameterList.Parameters.Count == 1))))
        : member).ToList();
if (role == "MinerPilot") members = members.Select(TrimMinerPilotLibrary).ToList();
// Identifier reachability is intentionally conservative: overloads and nested
// helpers stay together. Every emitted result is compiled against game DLLs.
var byName = members.GroupBy(Name).ToDictionary(g => g.Key, g => g.ToList());
var keep = new HashSet<string>(StringComparer.Ordinal);
var pending = new Queue<string>(new[] { "Program", "Main", "Save" });
while (pending.Count > 0)
{
    string name = pending.Dequeue();
    if (!keep.Add(name) || !byName.ContainsKey(name)) continue;
    foreach (var member in byName[name])
    {
        var localNames = member is ClassDeclarationSyntax nested
            ? nested.Members.SelectMany(m => m is FieldDeclarationSyntax f ? f.Declaration.Variables.Select(v => v.Identifier.ValueText) : new[] { Name(m) }).ToHashSet()
            : new HashSet<string>();
        foreach (var id in member.DescendantNodes().OfType<SimpleNameSyntax>())
            if (byName.ContainsKey(id.Identifier.ValueText) && (!localNames.Contains(id.Identifier.ValueText)
                || id.Parent is MemberAccessExpressionSyntax access && access.Expression.ToString() == "uiHost")) pending.Enqueue(id.Identifier.ValueText);
    }
}
var chosen = members.Where(m => keep.Contains(Name(m))).ToList();
string output = "// EMM-A 0.10.30 " + role + " -- generated from scripts/src; edit the modules.\n" + string.Join("\n", chosen.Select(m => m.ToFullString()));
Directory.CreateDirectory(Path.Combine(root, "generated"));
File.WriteAllText(Path.Combine(root, "generated", role + ".cs"), output, new System.Text.UTF8Encoding(false));
File.WriteAllText(Path.Combine(root, "generated", role + ".members.json"), JsonSerializer.Serialize(chosen.Select(m => new { name = Name(m), characters = m.ToFullString().Length }), new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(role + ": " + chosen.Count + "/" + members.Count + " members, " + output.Length + " source characters");

static IEnumerable<MemberDeclarationSyntax> ReadMembers(string source)
{
    var tree = CSharpSyntaxTree.ParseText("class Program {\n" + source + "\n}");
    var errors = tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length != 0) throw new Exception(string.Join("\n", errors.Select(e => e.ToString())));
    foreach (var member in ((ClassDeclarationSyntax)tree.GetCompilationUnitRoot().Members[0]).Members)
    {
        if (member is FieldDeclarationSyntax field && field.Declaration.Variables.Count > 1)
        {
            foreach (var variable in field.Declaration.Variables)
                yield return field.WithDeclaration(field.Declaration.WithVariables(SyntaxFactory.SingletonSeparatedList(variable)));
        }
        else yield return member;
    }
}

static string Name(MemberDeclarationSyntax member)
{
    if (member is MethodDeclarationSyntax method) return method.Identifier.ValueText;
    if (member is ConstructorDeclarationSyntax ctor) return ctor.Identifier.ValueText;
    if (member is BaseTypeDeclarationSyntax type) return type.Identifier.ValueText;
    if (member is FieldDeclarationSyntax field) return field.Declaration.Variables[0].Identifier.ValueText;
    if (member is PropertyDeclarationSyntax property) return property.Identifier.ValueText;
    throw new Exception("Unsupported declaration: " + member.Kind());
}

static MemberDeclarationSyntax TrimMinerPilotLibrary(MemberDeclarationSyntax member)
{
    if (member is not ClassDeclarationSyntax type) return member;
    // These legacy overloads have no Miner Pilot caller. Keep the readable
    // library intact; every generated role is compiled so a future caller fails
    // visibly instead of silently losing an active controller path.
    var unused = type.Members.OfType<MethodDeclarationSyntax>().Where(method =>
        type.Identifier.ValueText == "GyroControl" && (method.Identifier.ValueText is "GetAngles2" or "FaceVectors2"
            || method.Identifier.ValueText == "FaceVectors" && method.ParameterList.Parameters.Count == 2)
        || type.Identifier.ValueText == "ThrusterControl" && method.Identifier.ValueText == "ControlPosition"
        || type.Identifier.ValueText == "FlightDataCache" && method.Identifier.ValueText == "SetThrustRefreshInterval"
        || type.Identifier.ValueText == "LowAllocationText" && method.Identifier.ValueText == "AppendPluginLcd"
        || type.Identifier.ValueText == "FleetDockGeometry" && method.Identifier.ValueText == "OuterPoint"
        || type.Identifier.ValueText == "PID" && method.Identifier.ValueText == "Control" && method.ParameterList.Parameters.Count == 2).Cast<SyntaxNode>().ToList();
    string list = type.Identifier.ValueText == "GyroControl" ? "gyros" : type.Identifier.ValueText == "ThrusterControl" ? "thrusters" : "";
    if (list.Length > 0)
    {
        unused.AddRange(type.Members.OfType<FieldDeclarationSyntax>().Where(field => field.Declaration.Variables.Count == 1 && field.Declaration.Variables[0].Identifier.ValueText == list));
        unused.AddRange(type.DescendantNodes().OfType<ExpressionStatementSyntax>().Where(statement => statement.Expression is AssignmentExpressionSyntax assignment && assignment.Left.ToString() == "this." + list));
    }
    return unused.Count == 0 ? member : type.RemoveNodes(unused, SyntaxRemoveOptions.KeepNoTrivia)!;
}
