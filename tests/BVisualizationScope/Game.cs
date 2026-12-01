using VRageMath;

namespace Sandbox.Game.Entities { internal class MyVoxelBase {} }
namespace Sandbox.ModAPI
{
    internal static class MyAPIGateway
    {
        internal static GameSession Session => null;
        internal static MultiplayerSession Multiplayer => null;
    }
    internal sealed class GameSession { public string Name => "test"; }
    internal sealed class MultiplayerSession { public ulong ServerId => 0; }
}
namespace VRage.Game
{
    internal static class MySimpleObjectDraw
    {
        public static int Lines;
        public static void DrawLine(Vector3D a, Vector3D b, VRage.Utils.MyStringId id, ref Vector4 color, float thickness) { Lines++; }
    }
}
namespace EMMA3.Client
{
    internal class OreSelection {}
    internal class OrganicVoxelRouter {}
    internal sealed class IceSliceProposal {}
    internal static class Emma3Log { public static void Warn(string message) => System.Console.Error.WriteLine(message); }
}
