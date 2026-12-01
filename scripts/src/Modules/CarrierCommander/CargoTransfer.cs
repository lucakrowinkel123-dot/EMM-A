void TransferCarrierCargo(IMyInventory destination, IMyInventory source, MyInventoryItem item)
{
    const string section = "Cargo";
    var packet = new MyIni();
    packet.Set(section, "carrier", carrierUnloadRequest.CarrierConnector);
    packet.Set(section, "miner", carrierUnloadRequest.MinerConnector);
    packet.Set(section, "source", carrierUnloadSlots[carrierUnloadSourceIndex]);
    packet.Set(section, "target", carrierUnloadTargets[carrierUnloadTargetIndex].EntityId);
    packet.Set(section, "item", (long)item.ItemId);
    packet.Set(section, "amount", (double)item.Amount);
    if (CarrierServiceReady()) servicePeer.TryRun("EMMA-CARRIER-CARGO/1\n" + packet.ToString());
}
