readonly List<IMyReactor> serviceReactors = new List<IMyReactor>();
readonly List<IMyTerminalBlock> serviceFuelCargo = new List<IMyTerminalBlock>();
readonly List<MyItemType> serviceFuelTypes = new List<MyItemType>();
readonly List<MyInventoryItem> serviceFuelItems = new List<MyInventoryItem>();
long serviceFuelDock, serviceFuelGeneration;
int serviceFuelReactor, serviceFuelSource, serviceFuelNext, serviceFuelVerified = -10000;
int serviceFuelStep, serviceFuelDiscovery;
int serviceCanisterSources;
bool serviceFuelTypeKnown;
MyItemType serviceFuelType;
bool serviceFuelWalking, serviceFuelPassReady, serviceFuelReady;
string serviceFuelMessage = "";
string CarrierCanisterName { get { return shipNames.Ca("Canister Container"); } }

bool IsExcludedMinerCargoInventory(IMyTerminalBlock block)
{
    return block is IMyReactor || block is IMyConveyorSorter
        || block is IMyShipConnector && block.CustomName.IndexOf(minerEjectorTag, StringComparison.OrdinalIgnoreCase) >= 0;
}

bool ReactorServiceContext()
{
    return !scriptPaused && ModuleReady() && !pilotRecoveryBlocked && minerDockPowerReady && CanConfirmFinalUnload()
        && pilotDockGeneration > 0 && IsMinerDocked() && minerConnector.OtherConnector != null
        && minerConnector.OtherConnector.EntityId == pilotDockOther
        && minerConnector.OtherConnector.CubeGrid != Me.CubeGrid;
}
bool ReactorServiceReady()
{
    return serviceFuelReady && ReactorServiceContext() && serviceFuelDock == pilotDockOther
        && serviceFuelGeneration == pilotDockGeneration && runtime - serviceFuelVerified <= 600 + serviceReactors.Count * 30;
}
void FinishReactorServicePass()
{
    serviceFuelWalking = false; serviceFuelReady = serviceFuelPassReady;
    serviceFuelVerified = runtime; serviceFuelNext = runtime + (serviceFuelReady ? 300 : 1800);
    string message = serviceFuelReady ? "Reactor service ready: fuel reserve checked (10 per reactor)."
        : "Reactor service waiting: check the Carrier Canister Container or uranium supply and conveyors.";
    if (message != serviceFuelMessage) { serviceFuelMessage = message; ScriptLog(message); }
}
void UpdateCommanderReactorFuel()
{
    if (!ReactorServiceContext()) { serviceFuelReady = serviceFuelWalking = false; serviceFuelNext = serviceFuelDiscovery = serviceFuelStep = 0; return; }
    if (serviceFuelDock != pilotDockOther || serviceFuelGeneration != pilotDockGeneration)
    {
        serviceFuelDock = pilotDockOther; serviceFuelGeneration = pilotDockGeneration;
        serviceFuelReady = serviceFuelWalking = false; serviceFuelNext = serviceFuelDiscovery = serviceFuelStep = 0;
    }
    if (!serviceFuelWalking)
    {
        if (runtime < serviceFuelNext) return;
        if (runtime >= serviceFuelDiscovery)
        {
            GridTerminalSystem.GetBlocksOfType(serviceReactors, r => !r.Closed && r.CubeGrid == Me.CubeGrid);
            GridTerminalSystem.GetBlocksOfType(serviceFuelCargo, c => !c.Closed && c.CubeGrid == minerConnector.OtherConnector.CubeGrid
                && (c is IMyCargoContainer || c is IMyReactor));
            serviceFuelCargo.Sort((a,b) => (a is IMyReactor ? 1 : 0).CompareTo(b is IMyReactor ? 1 : 0));
            serviceCanisterSources = 0;
            foreach (var sourceBlock in serviceFuelCargo)
                if (sourceBlock is IMyCargoContainer && sourceBlock.CustomName == CarrierCanisterName) serviceCanisterSources++;
            serviceFuelDiscovery = runtime + 1800;
        }
        serviceFuelReactor = serviceFuelSource = 0; serviceFuelPassReady = serviceFuelWalking = true;
        serviceFuelTypeKnown = false;
    }
    if (runtime < serviceFuelStep) return;
    serviceFuelStep = runtime + 30;
    if (serviceFuelReactor >= serviceReactors.Count) { FinishReactorServicePass(); return; }
    IMyReactor reactor = serviceReactors[serviceFuelReactor];
    if (reactor.Closed || !reactor.IsFunctional || reactor.CubeGrid != Me.CubeGrid)
    { serviceFuelPassReady = false; AdvanceFuelReactor(); return; }
    var destination = reactor.GetInventory();
    if (!serviceFuelTypeKnown)
    {
        serviceFuelTypes.Clear(); destination.GetAcceptedItems(serviceFuelTypes);
        serviceFuelType = MyItemType.MakeIngot("Uranium");
        if (!serviceFuelTypes.Contains(serviceFuelType)) serviceFuelType = MyItemType.MakeIngot("sdx_itemReactorFuel");
        if (!serviceFuelTypes.Contains(serviceFuelType))
        { serviceFuelPassReady = false; AdvanceFuelReactor(); return; }
        serviceFuelTypeKnown = true;
    }
    MyItemType fuel = serviceFuelType;
    MyFixedPoint missing = (MyFixedPoint)10 - destination.GetItemAmount(fuel);
    if (missing <= (MyFixedPoint)0) { AdvanceFuelReactor(); return; }
    serviceFuelReady = false;
    bool canisters = fuel.SubtypeId == "sdx_itemReactorFuel";
    if (serviceFuelSource >= serviceFuelCargo.Count || canisters && serviceCanisterSources != 1)
    { serviceFuelPassReady = false; AdvanceFuelReactor(); return; }
    IMyTerminalBlock cargo = serviceFuelCargo[serviceFuelSource++];
    if (cargo.Closed || !cargo.IsFunctional || cargo.CubeGrid != minerConnector.OtherConnector.CubeGrid
        || canisters && (!(cargo is IMyCargoContainer) || cargo.CustomName != CarrierCanisterName)) return;
    var source = cargo.GetInventory();
    MyFixedPoint available = source.GetItemAmount(fuel) - (MyFixedPoint)(cargo is IMyReactor ? 10 : 0);
    if (available <= (MyFixedPoint)0) return;
    if (missing > available) missing = available;
    if (!source.CanTransferItemTo(destination, fuel)) return;
    serviceFuelItems.Clear(); source.GetItems(serviceFuelItems);
    for (int i = 0; i < serviceFuelItems.Count; i++) if (serviceFuelItems[i].Type == fuel)
    {
        source.TransferItemTo(destination, i, null, true, missing);
        if (destination.GetItemAmount(fuel) >= (MyFixedPoint)10) AdvanceFuelReactor();
        return;
    }
}
void AdvanceFuelReactor()
{
    serviceFuelReactor++; serviceFuelSource = 0; serviceFuelTypeKnown = false;
}
