using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.EntityComponents;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Game.ModAPI;

using VRageMath;

namespace EMMA3.Client
{
    // The optional mod is compiled separately for each world. Resolve its implementation only
    // from its own published velocity endpoint and remove our detour when the binding ends.
    public static class CarrierGyroCompatibility
    {
        const string Owner = "EMMA3.Client.FlipAndBurn.Rotation";
        static readonly Harmony patcher = new Harmony(Owner);
        static object session;
        static MethodInfo patched, attempted;
        static int matches;
        static bool attemptedOnHost;
        static readonly Dictionary<long,Lease> leases = new Dictionary<long,Lease>();
        sealed class Lease
        {
            public MyCubeGrid Grid;
            public MyGyro LastGyro;
            public long Through;
        }

        public static string Status { get; private set; } = "unbound";
        public static long SelectionCount { get; private set; }
        public static long LastSelectedGrid { get; private set; }
        public static long LastSelectedFrame { get; private set; }

        internal static void Bind(Delegate velocity, bool workshop, IMySession current)
        {
            Bind(velocity,workshop,current,Sync.IsServer);
        }

        internal static void Bind(Delegate velocity, bool workshop, object current, bool host)
        {
            if (current == null) return;
            MethodInfo endpoint = velocity?.Method;
            if (ReferenceEquals(session,current) && attempted == endpoint && attemptedOnHost==host && Status != "unbound") return;
            Detach();
            session = current; attempted = endpoint; attemptedOnHost = host;
            if (!workshop || endpoint == null || endpoint.DeclaringType?.FullName != "FlipAndBurn.ApiBackend"
                || endpoint.Name != "GetVelocity" || !endpoint.IsStatic || !(velocity is Func<IMyCubeGrid,Vector3D>))
            { Report("unavailable: unrecognized Flip & Burn velocity endpoint"); return; }
            if (!host) { Report("unavailable: remote client has no authoritative rotation adapter"); return; }
            try
            {
                var type = endpoint.DeclaringType.Assembly.GetType("FlipAndBurn.SpeedController",false);
                var target = type?.GetMethod("UpdatePhysicsVelocity", BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.DeclaredOnly,
                    null, Type.EmptyTypes, null);
                if (target == null || target.ReturnType != typeof(Vector3D)) throw new InvalidOperationException("unknown physics method");
                Install(target);
            }
            catch (Exception error)
            {
                RemovePatch();
                Report("unavailable: "+error.GetBaseException().Message);
            }
        }

        internal static void Install(MethodInfo target)
        {
            // Preflight before changing any existing detour. Harmony will revalidate the actual
            // instruction stream after other owners' transpilers have run.
            Find(PatchProcessor.GetOriginalInstructions(target),target);
            matches = 0;
            patched = target;
            patcher.Patch(target,transpiler:new HarmonyMethod(typeof(CarrierGyroCompatibility),nameof(Transpile)));
            if (matches != 1) throw new InvalidOperationException("rotation branch installation was not confirmed");
            string sha;
            using (var hash = SHA256.Create()) sha = BitConverter.ToString(hash.ComputeHash(target.GetMethodBody().GetILAsByteArray())).Replace("-","");
            Report("installed: matches=1 sha256="+sha+" mvid="+target.Module.ModuleVersionId);
        }

        static void Report(string status)
        {
            Status = status;
            Emma3Log.Info("Flip & Burn Carrier rotation "+status);
        }

        static void RemovePatch()
        {
            var old = patched;
            patched = null;
            if (old == null) return;
            try { patcher.Unpatch(old,HarmonyPatchType.Transpiler,Owner); }
            catch (Exception error) { Emma3Log.Info("Could not remove inert Flip & Burn rotation adapter: "+error.GetBaseException().Message); }
        }

        internal static void Detach()
        {
            leases.Clear();
            session = null; attempted = null;
            SelectionCount = LastSelectedGrid = LastSelectedFrame = 0;
            Status = "unbound";
            RemovePatch();
        }

        internal static void Admit(IMyCubeGrid source, bool cleared)
        {
            var grid = source as MyCubeGrid;
            if (grid == null || patched == null) return;
            long id = grid.EntityId;
            if (!cleared || !Sync.IsServer || !ReferenceEquals(session,MyAPIGateway.Session) || grid.Closed || grid.MarkedForClose)
            { leases.Remove(id); return; }
            if (!leases.TryGetValue(id,out var item) || !ReferenceEquals(item.Grid,grid))
                leases[id] = item = new Lease { Grid=grid };
            item.Through = (long)MySession.Static.GameplayFrameCounter + 90;
        }

        internal static bool LeaseValid(bool host, bool sameWorld, bool sameGrid, long frame, long through)
        {
            return host && sameWorld && sameGrid && frame >= 0 && frame <= through && through-frame <= 90;
        }

        internal static bool WorkingIntent(bool working, bool enabled, bool functional, bool over, float power, Vector3 command)
        {
            return working && enabled && functional && over && power > 0 && command.IsValid() && command.LengthSquared() > 0;
        }

        static bool Effective(MyGyro gyro)
        {
            return gyro != null && !gyro.Closed && !gyro.MarkedForClose
                && WorkingIntent(gyro.IsWorking,gyro.Enabled,gyro.IsFunctional,gyro.GyroOverride,gyro.GyroPower,gyro.GyroOverrideVelocityGrid);
        }

        static bool SelectRotation(IMyCubeGrid source)
        {
            var grid = source as MyCubeGrid;
            if (patched == null || grid == null || !leases.TryGetValue(grid.EntityId,out var item)) return false;
            long frame = MySession.Static?.GameplayFrameCounter ?? -1;
            if (!LeaseValid(Sync.IsServer,ReferenceEquals(session,MyAPIGateway.Session),ReferenceEquals(item.Grid,grid),frame,item.Through)
                || grid.Closed || grid.MarkedForClose)
            { leases.Remove(grid.EntityId); return false; }
            var system = grid.GridSystems?.GyroSystem;
            if (system == null || system.AutopilotEnabled || !system.HasOverrideInput
                || system.ResourceSink == null || !system.ResourceSink.IsPoweredByType(MyResourceDistributorComponent.ElectricityId)) return false;
            if (!Effective(item.LastGyro) || item.LastGyro.CubeGrid != grid)
            {
                item.LastGyro = null;
                foreach (var gyro in system.Gyros)
                    if (Effective(gyro) && gyro.CubeGrid == grid) { item.LastGyro = gyro; break; }
                if (item.LastGyro == null) return false;
            }
            LastSelectedGrid = grid.EntityId; LastSelectedFrame = frame; SelectionCount++;
            return true;
        }

        static readonly MethodInfo Physics = typeof(VRage.ModAPI.IMyEntity).GetProperty("Physics").GetGetMethod();
        static readonly MethodInfo Damping = typeof(MyPhysicsComponentBase).GetProperty("AngularDamping").GetSetMethod();
        static readonly MethodInfo Angular = typeof(MyPhysicsComponentBase).GetProperty("AngularVelocity").GetGetMethod();
        static readonly MethodInfo SetAngular = typeof(MyPhysicsComponentBase).GetProperty("AngularVelocity").GetSetMethod();
        static readonly MethodInfo IsZero = typeof(Vector3).GetMethod("IsZero",new[]{typeof(Vector3),typeof(float)});
        static readonly MethodInfo HasValue = typeof(Vector3?).GetProperty("HasValue").GetGetMethod();
        static readonly MethodInfo Unequal = typeof(Vector3).GetMethod("op_Inequality",new[]{typeof(Vector3),typeof(Vector3)});
        static readonly FieldInfo Zero = typeof(Vector3).GetField("Zero");
        static readonly MethodInfo Input = typeof(VRage.Game.ModAPI.Interfaces.IMyControllableEntity).GetProperty("LastRotationIndicator").GetGetMethod();

        static bool Constant(CodeInstruction instruction,float value)
        { return instruction.opcode == OpCodes.Ldc_R4 && Equals(instruction.operand,value); }

        static int Local(CodeInstruction i)
        {
            if (i.opcode == OpCodes.Ldloc_0) return 0;
            if (i.opcode == OpCodes.Ldloc_1) return 1;
            if (i.opcode == OpCodes.Ldloc_2) return 2;
            if (i.opcode == OpCodes.Ldloc_3) return 3;
            if (i.opcode != OpCodes.Ldloc && i.opcode != OpCodes.Ldloc_S) return -1;
            return i.operand is LocalBuilder b ? b.LocalIndex : Convert.ToInt32(i.operand);
        }

        static bool BranchTo(CodeInstruction from, CodeInstruction to, OpCode full, OpCode shortForm)
        {
            return (from.opcode == full || from.opcode == shortForm) && from.operand is Label label && to.labels.Contains(label);
        }

        internal static int Find(IList<CodeInstruction> c, MethodBase method)
        {
            int match = -1;
            var locals = method.GetMethodBody().LocalVariables;
            for (int i=1;i+19<c.Count;i++)
            {
                int grid = Local(c[i]);
                if (grid<0 || grid>=locals.Count || locals[grid].LocalType!=typeof(IMyCubeGrid)
                    || !c[i+1].Calls(Physics) || !Constant(c[i+2],0) || !c[i+3].Calls(Damping)
                    || !BranchTo(c[i+4],c[i+19],OpCodes.Br,OpCodes.Br_S)
                    || Local(c[i+5])!=grid || !c[i+6].Calls(Physics) || !Constant(c[i+7],.5f) || !c[i+8].Calls(Damping)
                    || Local(c[i+9])!=grid || !c[i+10].Calls(Physics) || !c[i+11].Calls(Angular)
                    || !Constant(c[i+12],.001f) || !c[i+13].Calls(IsZero)
                    || !BranchTo(c[i+14],c[i+19],OpCodes.Brfalse,OpCodes.Brfalse_S)
                    || Local(c[i+15])!=grid || !c[i+16].Calls(Physics) || c[i+17].opcode!=OpCodes.Ldsfld
                    || !Equals(c[i+17].operand,Zero) || !c[i+18].Calls(SetAngular)
                    || !BranchTo(c[i-1],c[i+5],OpCodes.Brfalse,OpCodes.Brfalse_S)) continue;
                int input=-1;
                for(int j=Math.Max(0,i-48);j<i;j++) if(c[j].Calls(Input)) input=j;
                if(input<0) continue;
                var predicate=c.Skip(input+1).Take(i-input-2).ToList();
                if(!predicate.Any(x=>BranchTo(x,c[i+5],OpCodes.Brfalse,OpCodes.Brfalse_S))
                    || !predicate.Any(x=>x.Calls(HasValue)) || !predicate.Any(x=>x.Calls(Unequal))
                    || !predicate.Any(x=>x.opcode==OpCodes.Ldsfld && Equals(x.operand,Zero))
                    || c.Skip(i).Take(19).Any(x=>x.blocks.Count!=0)) continue;
                if(match>=0) throw new InvalidOperationException("ambiguous Flip & Burn rotation branches");
                match=i;
            }
            if(match<0) throw new InvalidOperationException("unsupported Flip & Burn rotation branch");
            return match;
        }

        internal static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase original)
        {
            var body = instructions.ToList();
            int manual = Find(body,original), idle = manual+5;
            var label = generator.DefineLabel();
            body[manual].labels.Add(label);
            var loadGrid = new CodeInstruction(body[idle].opcode,body[idle].operand);
            loadGrid.labels.AddRange(body[idle].labels);
            body[idle].labels.Clear();
            body.InsertRange(idle,new[]{loadGrid,CodeInstruction.Call(typeof(CarrierGyroCompatibility),nameof(SelectRotation)),
                new CodeInstruction(OpCodes.Brtrue,label)});
            matches=1;
            return body;
        }
    }
}
