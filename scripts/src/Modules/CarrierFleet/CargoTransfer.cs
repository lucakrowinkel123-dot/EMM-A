string MoveFleetCargo(MyIni request)
{
    const string section = "Cargo";
    if (carrierConnector == null || carrierConnector.Closed || carrierConnector.CubeGrid != Me.CubeGrid
        || carrierConnector.CustomName != carrierConnectorName || carrierConnector.Status != MyShipConnectorStatus.Connected
        || request.Get(section, "carrier").ToInt64(0) != carrierConnector.EntityId) return "";
    var miner = carrierConnector.OtherConnector as IMyShipConnector;
    if (miner == null || miner.Closed || miner.Status != MyShipConnectorStatus.Connected
        || miner.EntityId != request.Get(section, "miner").ToInt64(0)
        || miner.OtherConnector != carrierConnector) return "";
    string[] slot = request.Get(section, "source").ToString("").Split('|');
    long sourceId;
    int index;
    if (slot.Length != 2 || !long.TryParse(slot[0], out sourceId)
        || !int.TryParse(slot[1], out index) || index < 0 || index >= 16) return "";
    var origin = GridTerminalSystem.GetBlockWithId(sourceId);
    var target = GridTerminalSystem.GetBlockWithId(request.Get(section, "target").ToInt64(0));
    if (origin == null || origin.Closed || !origin.HasInventory || index >= origin.InventoryCount
        || !origin.IsSameConstructAs(miner) || origin.IsSameConstructAs(Me)
        || !shipNames.TaggedMinerBlock(origin.CustomName,"")
        || origin is IMyConveyorSorter
        || origin is IMyShipConnector && shipNames.TaggedMinerBlock(origin.CustomName,"Ejector")
        || target == null || target.Closed || !target.HasInventory || !target.IsSameConstructAs(Me)
        || target.CustomName.IndexOf(Ca("Cargo Container"), StringComparison.OrdinalIgnoreCase) < 0) return "";
    var source = origin.GetInventory(index);
    var destination = target.GetInventory(0);
    long id = request.Get(section, "item").ToInt64(-1);
    if (source == null || destination == null || destination == source || id < 0 || id > uint.MaxValue) return "";
    var stack = source.GetItemByID((uint)id);
    if (!stack.HasValue || (double)stack.Value.Amount != request.Get(section, "amount").ToDouble(-1)) return "";
    destination.TransferItemFrom(source, stack.Value);
    return "attempted";
}
