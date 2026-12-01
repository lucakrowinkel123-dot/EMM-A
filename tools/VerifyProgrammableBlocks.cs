using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using SpaceEngineers.Game;
using VRage.Scripting;

internal static class VerifyProgrammableBlocks
{
    static int Main(string[] args)
    {
        var bin = Path.GetFullPath(args[0]);
        AppDomain.CurrentDomain.AssemblyResolve += (sender, eventArgs) =>
        {
            var name = new AssemblyName(eventArgs.Name).Name;
            var path = Path.Combine(bin, name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        return Verify(bin, args.Skip(1));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Verify(string bin, IEnumerable<string> files)
    {
        var compiler = MyScriptCompiler.Static;
        var assemblies = new[] { "netstandard", "Sandbox.Game", "Sandbox.Common", "Sandbox.Graphics",
            "VRage", "VRage.Library", "VRage.Math", "VRage.Game", "VRage.Render", "VRage.Input",
            "SpaceEngineers.ObjectBuilders", "SpaceEngineers.Game", "System.Collections.Immutable", "ProtoBuf.Net.Core" };
        compiler.AddReferencedAssemblies(assemblies.Select(name => Path.Combine(bin, name + ".dll")).ToArray());
        // The game normally installs these rules through its running platform. Use its installed
        // rule definitions directly so the release check can run without a game or world.
        using (var batch = compiler.Whitelist.OpenBatch())
            foreach (var name in new[] { "AllowDefaultNamespaces", "AllowSandboxNamespaces", "AllowSpaceEngineersNamespaces" })
                typeof(MySpaceGameDefaultIlChecker).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { batch });
        using (var blacklist = compiler.Whitelist.OpenIngameBlacklistBatch())
        {
            blacklist.AddMembers(typeof(Path), "GetTempFileName");
            blacklist.AddMembers(typeof(CultureInfo), "DefaultThreadCurrentCulture", "DefaultThreadCurrentUICulture");
            blacklist.AddMembers(typeof(Encoding), "RegisterProvider");
            blacklist.AddMembers(typeof(Regex), "CacheSize");
        }

        var messages = new List<Message>();
        const string probe = "class Program { System.IFormatProvider provider; }";
        if (Compile(compiler, probe, messages) || !messages.Any(m => m.IsError && m.Text.Contains("IFormatProvider")))
            throw new InvalidOperationException("The installed PB compiler did not reject the prohibited IFormatProvider control.");
        var ok = true;
        foreach (var path in files)
        {
            messages.Clear();
            if (Compile(compiler, File.ReadAllText(path), messages))
                Console.WriteLine(Path.GetFileName(path) + " passed the game PB compiler.");
            else
            {
                ok = false;
                foreach (var diagnostic in messages.Where(m => m.IsError))
                    Console.Error.WriteLine(Path.GetFileName(path) + " " + diagnostic.Text);
            }
        }
        return ok ? 0 : 1;
    }

    static bool Compile(MyScriptCompiler compiler, string source, List<Message> messages)
    {
        var script = new Script("Program", source);
        return compiler.Compile(MyApiTarget.Ingame, "Release_" + Guid.NewGuid().ToString("N"),
            new[] { script }, messages, "EMM-A release check").GetAwaiter().GetResult() != null;
    }
}
