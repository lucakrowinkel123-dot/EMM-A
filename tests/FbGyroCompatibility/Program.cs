using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRageMath;
using EMMA3.Client;

namespace EMMA3.Client { static class Emma3Log { public static void Info(string s){ Console.WriteLine(s); } } }
namespace FlipAndBurn { static class ApiBackend { public static Vector3D GetVelocity(IMyCubeGrid grid) => Vector3D.Zero; } }

// Compiled even on vanilla build machines. For workshop installations the second target
// is the installed mod's actual method, generated into obj using the real game interfaces.
class BranchFixture
{
    readonly List<IMyCubeGrid> grids=new List<IMyCubeGrid>();
    public void AddGrid(IMyCubeGrid grid) { grids.Add(grid); }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private Vector3D UpdatePhysicsVelocity()
    {
        foreach (var grid in grids)
        {
            if (grid.Physics==null) continue;
            var rotation=grid.ControlSystem?.CurrentShipController?.LastRotationIndicator;
            if (rotation.HasValue && rotation!=Vector3.Zero) grid.Physics.AngularDamping=0;
            else
            {
                grid.Physics.AngularDamping=.5f;
                if(Vector3.IsZero(grid.Physics.AngularVelocity,.001f)) grid.Physics.AngularVelocity=Vector3.Zero;
            }
        }
        return Vector3D.Zero;
    }
}

static class Program
{
    const string TestOwner="EMMA.fixture.physical-blocks";
    static int count,selected;
    static bool lease,working;
    static Vector3 manual,command;
    static readonly Vector3 small=new Vector3(.00076f,.00074f,0);
    static void Check(bool ok,string message) { count++; if(!ok)throw new Exception(message); }
    static int Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve+=(s,a)=>{
            var path=Path.Combine(Environment.GetEnvironmentVariable("SpaceEngineersBin64")??"",new AssemblyName(a.Name).Name+".dll");
            return File.Exists(path)?Assembly.LoadFrom(path):null;
        };
        try { return Run(); } catch(Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    class Body
    {
        public Vector3 AngularVelocity {get;set;}
        public Vector3 LinearVelocity {get;set;}
        public float AngularDamping {get;set;}
    }
    class Controller { public Vector3 LastRotationIndicator => manual; }
    class Controls { public Controller CurrentShipController => new Controller(); }
    static Body body=new Body();
    static Body Physics(IMyCubeGrid unused) => body;
    static Controls ControlSystem(IMyCubeGrid unused) => new Controls();
    static bool TestIntent(IMyCubeGrid unused)
    {
        if (!CarrierGyroCompatibility.LeaseValid(lease,true,true,7,97)
            || !CarrierGyroCompatibility.WorkingIntent(working,true,true,true,1,command)) return false;
        selected++;
        return true;
    }

    // Swap only observed block/world reads and writes for a counted in-memory body.
    // All branches, nullable cockpit check, numeric constants and actual IsZero call remain native.
    static IEnumerable<CodeInstruction> PhysicalBlocks(IEnumerable<CodeInstruction> stream)
    {
        foreach(var c in stream)
        {
            if(c.operand is MethodInfo method)
            {
                if (method.DeclaringType==typeof(VRage.ModAPI.IMyEntity) && method.Name=="get_Physics") SetCall(c,nameof(Physics));
                else if (method.DeclaringType==typeof(IMyCubeGrid) && method.Name=="get_ControlSystem") SetCall(c,nameof(ControlSystem));
                else if (method.DeclaringType==typeof(IMyGridControlSystem) && method.Name=="get_CurrentShipController")
                    c.operand=typeof(Controls).GetProperty("CurrentShipController").GetGetMethod();
                else if (method.DeclaringType==typeof(VRage.Game.ModAPI.Interfaces.IMyControllableEntity) && method.Name=="get_LastRotationIndicator")
                    c.operand=typeof(Controller).GetProperty("LastRotationIndicator").GetGetMethod();
                else if (method.DeclaringType==typeof(MyPhysicsComponentBase))
                    c.operand=typeof(Body).GetMethod(method.Name)??throw new Exception("Unexpected physics call "+method);
                else if (method.DeclaringType==typeof(CarrierGyroCompatibility) && method.Name=="SelectRotation") SetCall(c,nameof(TestIntent));
            }
            yield return c;
        }
    }
    static void SetCall(CodeInstruction c,string name) { c.opcode=OpCodes.Call;c.operand=AccessTools.Method(typeof(Program),name); }

    static void Exercise(Type type)
    {
        var target=AccessTools.Method(type,"UpdatePhysicsVelocity");
        var original=PatchProcessor.GetOriginalInstructions(target);
        int at=CarrierGyroCompatibility.Find(original,target);
        var changed=original.Select(x=>new CodeInstruction(x)).ToList();
        changed[at+7].operand=.4f;
        bool rejected=false;
        try{ CarrierGyroCompatibility.Find(changed,target); }catch(InvalidOperationException){rejected=true;}
        Check(rejected,"unknown damping branch must stay untouched");
        rejected=false;
        try{ CarrierGyroCompatibility.Find(original.Concat(original).ToList(),target); }catch(InvalidOperationException){rejected=true;}
        Check(rejected,"ambiguous rotation branches must stay untouched");

        changed=original.Select(x=>new CodeInstruction(x)).ToList();
        var comparison=changed.Take(at).Last(x=>(x.operand as MethodInfo)?.Name=="op_Inequality");
        comparison.operand=typeof(Vector3).GetMethod("op_Equality");
        rejected=false;
        try{ CarrierGyroCompatibility.Find(changed,target); }catch(InvalidOperationException){rejected=true;}
        Check(rejected,"modified cockpit intent comparison must remain untouched");

        var harness=new Harmony(TestOwner);
        var io=new HarmonyMethod(typeof(Program),nameof(PhysicalBlocks)){after=new[]{"EMMA3.Client.FlipAndBurn.Rotation"}};
        var instance=Activator.CreateInstance(type);
        type.GetMethod("AddGrid").Invoke(instance,new object[]{null});
        void tick() { body.AngularVelocity=small;body.AngularDamping=9;target.Invoke(instance,null); }
        try
        {
            harness.Patch(target,transpiler:io);
            lease=working=true; manual=Vector3.Zero;command=Vector3.UnitX;
            tick();
            Check(body.AngularVelocity==Vector3.Zero && body.AngularDamping==.5f,"stock method suppresses the actual small impulse");
            CarrierGyroCompatibility.Install(target);
            Check(CarrierGyroCompatibility.Status.StartsWith("installed: matches=1 sha256="),"unique installed branch has an original-body receipt");
            selected=0;tick();
            Check(selected==1 && body.AngularVelocity==small && body.AngularDamping==0,"real override selects original rotation arm without modifying angular velocity");
            manual=Vector3.UnitX;tick();
            Check(selected==1 && body.AngularDamping==0 && body.AngularVelocity==small,"manual cockpit branch remains first");
            manual=Vector3.Zero;working=false;tick();
            Check(body.AngularDamping==.5f && body.AngularVelocity==Vector3.Zero,"unpowered hardware retains stock damping");
            working=true;command=Vector3.Zero;tick();
            Check(body.AngularDamping==.5f && body.AngularVelocity==Vector3.Zero,"zero gyro target retains stock damping");
            command=Vector3.UnitY;lease=false;tick();
            Check(body.AngularDamping==.5f && body.AngularVelocity==Vector3.Zero,"non-admitted Carrier retains stock damping");
            CarrierGyroCompatibility.Detach();lease=true;tick();
            Check(body.AngularDamping==.5f && body.AngularVelocity==Vector3.Zero,"world detach removes only product patch and restores original branch");
            Console.WriteLine("Executed "+type.FullName+" stock, admitted, idle, unpowered, manual, other grid and detach.");
        }
        finally { CarrierGyroCompatibility.Detach();harness.Unpatch(target,HarmonyPatchType.Transpiler,TestOwner); }
    }

    static void ExerciseGameCompiler()
    {
        using(var stream=typeof(Program).Assembly.GetManifestResourceStream("StockMethod.cs"))
        using(var reader=new StreamReader(stream))
        {
            var tree=CSharpSyntaxTree.ParseText(reader.ReadToEnd(),new CSharpParseOptions(LanguageVersion.CSharp6));
            var game=Path.GetDirectoryName(typeof(Sandbox.Game.Entities.MyCubeGrid).Assembly.Location);
            var assemblies=new[]{typeof(object).Assembly.Location,typeof(Enumerable).Assembly.Location,typeof(Uri).Assembly.Location,Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location),"netstandard.dll")}
                .Concat(new[]{"Sandbox.Game","VRage.Scripting","VRage.Game","VRage.Math","VRage","VRage.Library"}
                .Select(name=>Path.Combine(game,name+".dll")));
            var compilation=CSharpCompilation.Create("StockGameCompilerFixture",new[]{tree},
                assemblies.Select(path=>MetadataReference.CreateFromFile(path)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,optimizationLevel:OptimizationLevel.Release));
            var injector=typeof(VRage.Scripting.CompilerMethods.ModPerfCounter).Assembly.GetType("VRage.Scripting.MyScriptCompiler")
                .GetMethod("InjectMod",BindingFlags.Static|BindingFlags.NonPublic);
            var instrumented=(SyntaxTree)injector.Invoke(null,new object[]{compilation,tree,0});
            using(var binary=new MemoryStream())
            {
                var emitted=compilation.ReplaceSyntaxTree(tree,instrumented).Emit(binary);
                if(!emitted.Success) throw new Exception(string.Join(Environment.NewLine,emitted.Diagnostics));
                var type=Assembly.Load(binary.ToArray()).GetType("FlipAndBurn.SpeedController",true);
                var target=AccessTools.Method(type,"UpdatePhysicsVelocity");
                var instructions=PatchProcessor.GetOriginalInstructions(target);
                Check(instructions.Any(i=>(i.operand as MethodInfo)?.Name=="EnterMethod"),"game mod instrumentation is present");
                CarrierGyroCompatibility.Install(target);
                Check(CarrierGyroCompatibility.Status.StartsWith("installed: matches=1 sha256="),"installed game compiler and mod instrumentation match exactly once");
                CarrierGyroCompatibility.Detach();
                Console.WriteLine("Validated installed game compiler "+typeof(CSharpCompilation).Assembly.GetName().Version
                    +" and actual InjectMod instrumentation on the Workshop physics method.");
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Run()
    {
        var endpoint=new Func<IMyCubeGrid,Vector3D>(FlipAndBurn.ApiBackend.GetVelocity);
        CarrierGyroCompatibility.Bind(endpoint,true,new object(),false);
        Check(CarrierGyroCompatibility.Status.Contains("remote client"),"remote client cannot claim a server-side patch");
        CarrierGyroCompatibility.Bind(endpoint,false,new object(),true);
        Check(CarrierGyroCompatibility.Status.Contains("unrecognized"),"unlisted mod cannot install this patch");
        CarrierGyroCompatibility.Detach();
        Check(!CarrierGyroCompatibility.LeaseValid(false,true,true,20,30)
            && !CarrierGyroCompatibility.LeaseValid(true,false,true,20,30)
            && !CarrierGyroCompatibility.LeaseValid(true,true,false,20,30)
            && !CarrierGyroCompatibility.LeaseValid(true,true,true,31,30)
            && !CarrierGyroCompatibility.LeaseValid(true,true,true,0,300),"host, grid, session, expiry and frame rollback scope the clearance lease");
        Check(!CarrierGyroCompatibility.WorkingIntent(true,true,false,true,1,Vector3.One)
            && !CarrierGyroCompatibility.WorkingIntent(true,false,true,true,1,Vector3.One)
            && !CarrierGyroCompatibility.WorkingIntent(true,true,true,false,1,Vector3.One)
            && !CarrierGyroCompatibility.WorkingIntent(true,true,true,true,0,Vector3.One)
            && !CarrierGyroCompatibility.WorkingIntent(true,true,true,true,1,new Vector3(float.NaN,0,0)),"disabled, broken, zero power and invalid commands cannot select rotation");
        Exercise(typeof(BranchFixture));
        var stock=typeof(Program).Assembly.GetType("FlipAndBurn.SpeedController");
        if(stock!=null) { Exercise(stock); ExerciseGameCompiler(); }
        Console.WriteLine("PASS "+count+" F&B gyro compatibility checks");
        return 0;
    }
}
