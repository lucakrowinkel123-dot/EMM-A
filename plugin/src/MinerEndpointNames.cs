using System;
using IMyProgrammableBlock = Sandbox.ModAPI.Ingame.IMyProgrammableBlock;

namespace EMMA3.Client
{
    internal static class MinerEndpointNames
    {
        internal static ShipNames Read(ShipNames fleet, IMyProgrammableBlock commander)
        {
            if (commander == null || !fleet.MatchesMinerBlock(commander.CustomName, "Prog. Block (Commander)")) return null;
            try
            {
                var names = ShipNames.Read(commander.CustomData, false);
                return names.Carrier == fleet.Carrier && names.Miner == fleet.Miner && names.Pair == fleet.Pair
                    && commander.CustomName == names.Mi("Prog. Block (Commander)") ? names : null;
            }
            catch (ArgumentException) { return null; }
        }
    }
}
