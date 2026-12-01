const string TransferSection = "StationTransfer";
const string JournalSection = "StationJournal";
readonly MyIni stationConfig = new MyIni();
readonly List<IMyTerminalBlock> blocks = new List<IMyTerminalBlock>();
readonly List<MyInventoryItem> inventoryItems = new List<MyInventoryItem>();
readonly MyItemType canister = MyItemType.MakeIngot("sdx_itemReactorFuel");
readonly Dictionary<string, TransferJob> jobs = new Dictionary<string, TransferJob>(StringComparer.Ordinal);
StationAccounting accounting;
string checkpointError = "";
int nextBerth, updates;

sealed class TransferJob
{
    public readonly Dictionary<string, long> Delivered = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, bool> GasOriginal = new Dictionary<string, bool>(StringComparer.Ordinal);
    public StationDelivery Delivery;
    public string Berth, Buffer, Dock;
    public string Position = "", Name = "", Type = "";
    public long Before, TargetBefore;
    public int RetryAt;
    public string LastNotice = "Transfer pending";
}

public Program()
{
    Runtime.UpdateFrequency = UpdateFrequency.Update10;
    accounting = new StationAccounting();
    Echo("Station Ledger 0.10.30.");
    if (string.IsNullOrEmpty(Storage)) return;
    var ini = new MyIni();
    if (!ini.TryParse(Storage) || !StationAccounting.TryRead(ini, out accounting) || !ReadTransferJournals(ini))
        checkpointError = "Station checkpoint invalid. Preserve Storage for recovery.";
}

public void Save()
{
    if (checkpointError.Length == 0) SaveStation();
}

string stationConsole = "";
void StationNotice(string text) { stationConsole = text; Echo(text); }

public void Main(string argument, UpdateType updateSource)
{
    string command = (argument ?? "").Trim();
    if (command.Equals("Help", StringComparison.OrdinalIgnoreCase))
    { StationNotice("Station commands: Status, Help. Transfers run automatically on configured berths."); return; }
    if (command.Length > 0 && !command.Equals("Status", StringComparison.OrdinalIgnoreCase))
    { StationNotice("Unknown station command. Run Status or Help."); return; }
    if (checkpointError.Length > 0) { Echo(checkpointError); return; }
    if (!stationConfig.TryParse(Me.CustomData)) { Echo("Invalid station configuration."); return; }
    if (command.Length > 0)
    {
        string name = stationConfig.Get("Station", "Name").ToString();
        if (name.Length == 0) { Echo("Set Name in the [Station] section of Custom Data."); return; }
        var view = new StringBuilder(name + " | " + jobs.Count + " active transfers (last Status)");
        for (int i = 0; i < 5; i++)
        {
            string berth = ((char)('A' + i)).ToString();
            if (stationConfig.Get("StationBerth" + berth, "Carrier").ToString().Length == 0) continue;
            TransferJob active;
            string why;
            if (jobs.TryGetValue(berth, out active)) why = active.LastNotice;
            else
            {
                IMyShipConnector port; IMyCargoContainer buffer; IMyTimerBlock ticket; StationDelivery delivery;
                if (TryDockedRequest(berth, out port, out buffer, out ticket, out delivery, out why))
                    why = accounting.Status(delivery) == "new" ? "Transfer ready to start." : accounting.Status(delivery);
            }
            view.Append("\nBerth ").Append(berth).Append(": ").Append(why);
        }
        StationNotice(view.ToString());
        return;
    }
    if (stationConsole.Length > 0) Echo(stationConsole);
    updates++;
    if (updates % 30 == 0) RenderStationReport();
    // One writer arbitrates durable receipts for up to five dedicated berths.
    for (int attempt = 0; attempt < 5; attempt++)
    {
        string slot = ((char)('A' + nextBerth)).ToString();
        nextBerth = (nextBerth + 1) % 5;
        TransferJob active;
        if (jobs.TryGetValue(slot, out active))
        {
            if (updates < active.RetryAt) continue;
            PumpStationTransfer(active);
            return;
        }
        IMyShipConnector dock;
        IMyCargoContainer destination;
        IMyTimerBlock timer;
        StationDelivery request;
        string why;
        if (!TryDockedRequest(slot, out dock, out destination, out timer, out request, out why)) continue;
        string state = accounting.Status(request);
        if (state != "new")
        {
            WriteReceipt(timer, request, state, state == "committed" ? "" : "Receipt has a different identity or has expired.");
            continue;
        }
        var job = new TransferJob { Berth = slot, Delivery = request, Dock = BlockKey(dock), Buffer = BlockKey(destination) };
        if (jobs.Values.Any(other => other.Delivery.Carrier.Equals(request.Carrier, StringComparison.OrdinalIgnoreCase)
            || other.Buffer == job.Buffer || other.Dock == job.Dock))
        {
            WriteReceipt(timer, request, "held", "Earlier transfer uses this Carrier, buffer or connector.");
            continue;
        }
        jobs.Add(slot, job);
        SaveStation();
        WriteReceipt(timer, request, "transferring", "");
        return;
    }
}

bool TryDockedRequest(string slot, out IMyShipConnector dock, out IMyCargoContainer destination,
    out IMyTimerBlock timer, out StationDelivery request, out string why)
{
    string section = "StationBerth" + slot;
    string carrier = stationConfig.Get(section, "Carrier").ToString();
    dock = FindExact<IMyShipConnector>(stationConfig.Get(section, "Connector").ToString(), Me.CubeGrid);
    destination = null;
    timer = null;
    request = null;
    why = "Check the configured berth connector.";
    if (carrier.Length == 0 || dock == null || !dock.IsWorking) return false;
    why = "Waiting for " + carrier + " to dock.";
    if (dock.Status != MyShipConnectorStatus.Connected) return false;
    var other = dock.OtherConnector;
    why = "The connected grid or connector does not match this berth.";
    if (other == null || other.CubeGrid == Me.CubeGrid || other.CustomName != carrier + " Station Connector") return false;
    destination = FindExact<IMyCargoContainer>(stationConfig.Get(section, "Buffer").ToString(), Me.CubeGrid);
    timer = FindExact<IMyTimerBlock>(carrier + " Station Transfer", other.CubeGrid);
    var ini = new MyIni();
    string station = stationConfig.Get("Station", "Name").ToString();
    why = "Verify the station name, berth buffer and Carrier Station Transfer timer.";
    if (station.Length == 0 || destination == null || !destination.IsFunctional || timer == null) return false;
    why = "Waiting for the Carrier's transfer request for this berth.";
    if (!ini.TryParse(timer.CustomData) || ini.Get(TransferSection, "station").ToString() != station
        || ini.Get(TransferSection, "berth").ToString() != slot) return false;
    request = StationDelivery.Decode(ini.Get(TransferSection, "request").ToString());
    if (request == null || request.Carrier != carrier) return false;
    var plugin = FindExact<IMyTimerBlock>(carrier + " Plugin Bridge", other.CubeGrid);
    why = "Missing or unreadable Carrier Plugin Bridge.";
    if (plugin == null || !ini.TryParse(plugin.CustomData)) return false;
    why = "Switch AM off on the docked Carrier.";
    if (ini.Get("EMMA3", "autonomousMining").ToBoolean(true)) return false;
    why = "Waiting for the Carrier plugin to confirm the transfer, station and berth.";
    if (ini.Get("EMMA3", "stationTransferTicket").ToString() != request.Encode()
        || ini.Get("EMMA3", "stationTransferStation").ToString() != station + "|" + slot
        || ini.Get("EMMA3", "homeRunActive").ToBoolean(false) && ini.Get("EMMA3", "homeRunState").ToString() != "Unloading") return false;
    why = "Waiting for confirmation that every Miner is stored.";
    int members = ini.Get("EMMA3", "fleetCount").ToInt32(-1);
    if (members < 0 || members > 4) return false;
    for (int i = 0; i < members; i++) if (!ini.Get("EMMA3", "fleetStored" + i).ToBoolean(false)) return false;
    return true;
}

void PumpStationTransfer(TransferJob job)
{
    IMyShipConnector dock;
    IMyCargoContainer destination;
    IMyTimerBlock timer;
    StationDelivery request;
    string why;
    if (!TryDockedRequest(job.Berth, out dock, out destination, out timer, out request, out why)) { HoldTransfer(job, null, why); return; }
    if (!job.Delivery.Same(request)
        || job.Dock != BlockKey(dock) || job.Buffer != BlockKey(destination))
    {
        HoldTransfer(job, null, "Restore the original Carrier, berth, buffer and receipt request.");
        return;
    }
    job.LastNotice = "Checking cargo and supplies";
    IMyInventory target = destination.GetInventory(0);
    if (target == null)
    {
        HoldTransfer(job, timer, "Station buffer is unavailable.");
        return;
    }
    if (job.Type.Length > 0)
    {
        RecoverOrTransfer(job, dock.OtherConnector.CubeGrid, timer, target);
        return;
    }

    var grid = dock.OtherConnector.CubeGrid;
    blocks.Clear();
    GridTerminalSystem.GetBlocksOfType<IMyTerminalBlock>(blocks,
        block => block is IMyCargoContainer && block.CubeGrid == grid && IsCarrierCargo(block, job.Delivery.Carrier));
    if (blocks.Count == 0) { HoldTransfer(job, timer, "No designated Carrier cargo containers."); return; }
    if (blocks.Count > 64) { HoldTransfer(job, timer, "Carrier cargo exceeds 64 containers."); return; }
    foreach (var block in blocks)
    {
        IMyInventory source = block.GetInventory(0);
        if (source == null || !block.IsFunctional) { HoldTransfer(job, timer, "Carrier cargo is unavailable."); return; }
        inventoryItems.Clear();
        source.GetItems(inventoryItems);
        foreach (MyInventoryItem item in inventoryItems)
        {
            string type = item.Type.ToString();
            if (item.Type == canister || item.Type.TypeId != "MyObjectBuilder_Ore" && item.Type.TypeId != "MyObjectBuilder_Ingot") continue;
            if (!StationAccounting.ValidType(type) || item.Amount.RawValue <= 0)
            { HoldTransfer(job, timer, "Cargo contains an unsupported ore or ingot identifier."); return; }
            if (!source.CanTransferItemTo(target, item.Type)) { HoldTransfer(job, timer, "Cargo conveyor path is closed."); return; }
            job.Position = FormatPosition(block.Position);
            job.Name = block.CustomName;
            job.Type = type;
            job.Before = source.GetItemAmount(item.Type).RawValue;
            job.TargetBefore = target.GetItemAmount(item.Type).RawValue;
            SaveStation();
            return;
        }
    }
    if (!SupplyCanisters(job, grid, timer) || !SupplyGas(job, grid, timer)) return;
    if (!accounting.Commit(job.Delivery, job.Delivered)) { HoldTransfer(job, timer, "Receipt conflicts with station accounting."); return; }
    jobs.Remove(job.Berth);
    SaveStation();
    WriteReceipt(timer, job.Delivery, "committed", "");
}

bool SupplyGas(TransferJob job, IMyCubeGrid grid, IMyTimerBlock timer)
{
    var ship = new List<IMyGasTank>();
    var sources = new List<IMyGasTank>();
    string section = "StationBerth" + job.Berth;
    foreach (string fuel in new[] { "Hydrogen", "Oxygen" })
    {
        string targetNames = stationConfig.Get(section, fuel + "Tanks").ToString();
        if (targetNames.Length == 0) continue;
        var supply = FindExact<IMyGasTank>(stationConfig.Get(section, fuel + "Supply").ToString(), Me.CubeGrid);
        if (supply == null || !supply.IsWorking)
        { HoldTransfer(job, timer, "Missing " + fuel + " supply tank."); return false; }
        foreach (string name in targetNames.Split('|'))
        {
            var tank = FindExact<IMyGasTank>(name, grid);
            if (tank == null || !tank.IsWorking || ship.Contains(tank) || ship.Count >= 16)
            { HoldTransfer(job, timer, "Verify the Carrier's " + fuel + " tank list."); return false; }
            ship.Add(tank);
            sources.Add(supply);
        }
    }

    if (job.GasOriginal.Count > 0 && (job.GasOriginal.Count != ship.Count
        || ship.Any(tank => !job.GasOriginal.ContainsKey(BlockKey(tank)))))
    { HoldTransfer(job, timer, "Restore the original Carrier tank configuration."); return false; }
    bool full = ship.All(tank => tank.FilledRatio >= 0.995);
    if (full)
    {
        if (job.GasOriginal.Count > 0)
        {
            foreach (var tank in ship) tank.Stockpile = job.GasOriginal[BlockKey(tank)];
            job.GasOriginal.Clear();
            SaveStation();
        }
        return true;
    }

    if (job.GasOriginal.Count == 0)
    {
        foreach (var tank in ship) job.GasOriginal.Add(BlockKey(tank), tank.Stockpile);
        SaveStation();
    }
    for (int i = 0; i < ship.Count; i++)
    {
        if (ship[i].FilledRatio >= 0.995) continue;
        var supply = sources[i];
        if (supply.Stockpile || supply.FilledRatio <= 0.001)
        {
            HoldTransfer(job, timer, "Gas supply unavailable at " + supply.CustomName + ".");
            return false;
        }
        ship[i].Stockpile = true;
    }
    var waiting = ship.First(tank => tank.FilledRatio < 0.995);
    job.LastNotice = "Waiting for " + waiting.CustomName + " to fill (" + Math.Floor(waiting.FilledRatio * 100) + "%).";
    WriteReceipt(timer, job.Delivery, "transferring", job.LastNotice);
    return false;
}

bool SupplyCanisters(TransferJob job, IMyCubeGrid grid, IMyTimerBlock timer)
{
    string name = stationConfig.Get("StationBerth" + job.Berth, "CanisterSupply").ToString();
    if (name.Length == 0) return true;
    var ship = FindExact<IMyCargoContainer>(job.Delivery.Carrier + " Canister Container", grid);
    var supply = FindExact<IMyCargoContainer>(name, Me.CubeGrid);
    if (ship == null || !ship.IsFunctional || supply == null || !supply.IsFunctional)
    { HoldTransfer(job, timer, "Missing a dedicated canister container."); return false; }
    var destination = ship.GetInventory(0);
    var source = supply.GetInventory(0);
    if (destination == null || source == null)
    { HoldTransfer(job, timer, "Canister inventory unavailable."); return false; }
    MyFixedPoint deficit = (MyFixedPoint)5000 - destination.GetItemAmount(canister);
    if (deficit <= (MyFixedPoint)0) return true;
    if (!source.CanTransferItemTo(destination, canister))
    { HoldTransfer(job, timer, "Canister conveyor path is closed."); return false; }
    inventoryItems.Clear();
    source.GetItems(inventoryItems);
    foreach (var item in inventoryItems)
    {
        if (item.Type != canister) continue;
        MyFixedPoint before = destination.GetItemAmount(canister);
        MyFixedPoint amount = item.Amount < deficit ? item.Amount : deficit;
        if (!destination.CanItemsBeAdded(amount, canister))
        { HoldTransfer(job, timer, "Carrier canister container lacks space."); return false; }
        source.TransferItemTo(destination, item, amount);
        if (destination.GetItemAmount(canister) <= before)
            HoldTransfer(job, timer, "Canister transfer made no progress.");
        return false;
    }
    HoldTransfer(job, timer, "Station Fusion Pellet Canisters are short.");
    return false;
}

void RecoverOrTransfer(TransferJob job, IMyCubeGrid grid, IMyTimerBlock timer, IMyInventory target)
{
    Vector3I position;
    if (!ReadPosition(job.Position, out position)) { HoldTransfer(job, timer, "Stored cargo coordinate is invalid."); return; }
    var block = grid.GetCubeBlock(position)?.FatBlock as IMyCargoContainer;
    if (block == null || !block.IsFunctional || block.CustomName != job.Name || !IsCarrierCargo(block, job.Delivery.Carrier))
    { HoldTransfer(job, timer, "Original cargo container is missing."); return; }
    IMyInventory source = block.GetInventory(0);
    if (source == null) { HoldTransfer(job, timer, "Original cargo inventory is missing."); return; }
    int slash = job.Type.IndexOf('/');
    var itemType = new MyItemType(job.Type.Substring(0, slash), job.Type.Substring(slash + 1));
    long delta = InventoryDelta(job, source, target, itemType);
    if (delta == 0)
    {
        inventoryItems.Clear();
        source.GetItems(inventoryItems);
        foreach (var item in inventoryItems)
        {
            if (item.Type != itemType) continue;
            long amount = AmountThatFits(target, item);
            if (amount <= 0) { HoldTransfer(job, timer, "Station buffer is full."); return; }
            var move = new MyFixedPoint { RawValue = amount };
            source.TransferItemTo(target, item, move);
            delta = InventoryDelta(job, source, target, itemType);
            break;
        }
    }
    if (delta < 0) { HoldTransfer(job, timer, "Source and buffer disagree. Inspect both before continuing."); return; }
    if (delta == 0) { HoldTransfer(job, timer, "Conveyor transfer made no progress."); return; }
    long total;
    job.Delivered.TryGetValue(job.Type, out total);
    if (long.MaxValue - total < delta || (job.Delivered.Count >= 64 && !job.Delivered.ContainsKey(job.Type)))
    { HoldTransfer(job, timer, "Delivery exceeds the station accounting limit."); return; }
    job.Delivered[job.Type] = total + delta;
    job.Position = job.Name = job.Type = "";
    job.Before = job.TargetBefore = 0;
    SaveStation();
    WriteReceipt(timer, job.Delivery, "transferring", "");
}

long InventoryDelta(TransferJob job, IMyInventory source, IMyInventory target, MyItemType itemType)
{
    return StationTransferDelta.Read(job.Before, job.TargetBefore,
        source.GetItemAmount(itemType).RawValue, target.GetItemAmount(itemType).RawValue);
}

long AmountThatFits(IMyInventory target, MyInventoryItem item)
{
    if (target.CanItemsBeAdded(item.Amount, item.Type)) return item.Amount.RawValue;
    long low = 0, high = item.Amount.RawValue - 1;
    for (int i = 0; low < high && i < 32; i++)
    {
        long guess = low + (high - low) / 2 + 1;
        if (target.CanItemsBeAdded(new MyFixedPoint { RawValue = guess }, item.Type)) low = guess;
        else high = guess - 1;
    }
    return low;
}

void HoldTransfer(TransferJob job, IMyTimerBlock timer, string message)
{
    job.LastNotice = message;
    Echo("Berth " + job.Berth + ": " + message);
    if (timer != null) WriteReceipt(timer, job.Delivery, "held", message);
    job.RetryAt = updates + 30;
}

void WriteReceipt(IMyTimerBlock timer, StationDelivery request, string status, string message)
{
    var receipt = new MyIni();
    if (!receipt.TryParse(timer.CustomData) || !request.Same(StationDelivery.Decode(receipt.Get(TransferSection, "request").ToString())))
        return;
    receipt.Set(TransferSection, "receipt", request.Encode());
    receipt.Set(TransferSection, "status", status);
    receipt.Set(TransferSection, "message", message);
    string text = receipt.ToString();
    if (text != timer.CustomData) timer.CustomData = text;
}

void SaveStation()
{
    var ini = new MyIni();
    accounting.Write(ini);
    foreach (var job in jobs.Values)
    {
        string section = JournalSection + job.Berth;
        ini.Set(section, "delivery", job.Delivery.Encode());
        ini.Set(section, "dock", job.Dock);
        ini.Set(section, "buffer", job.Buffer);
        ini.Set(section, "position", job.Position);
        ini.Set(section, "name", job.Name);
        ini.Set(section, "type", job.Type);
        ini.Set(section, "from", job.Before);
        ini.Set(section, "to", job.TargetBefore);
        int gas = 0;
        foreach (var tank in job.GasOriginal)
            ini.Set(section, "tank" + gas++, (tank.Value ? "1" : "0") + tank.Key);
        ini.Set(section, "gas", gas);
        StationAccounting.WriteStock(ini, "StationPending" + job.Berth, job.Delivered);
    }
    Storage = ini.ToString();
}

bool ReadTransferJournals(MyIni ini)
{
    var carriers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var docks = new HashSet<string>(StringComparer.Ordinal);
    var buffers = new HashSet<string>(StringComparer.Ordinal);
    for (char slot = 'A'; slot <= 'E'; slot++)
    {
        string section = JournalSection + slot;
        if (!ini.ContainsSection(section)) continue;
        var job = new TransferJob
        {
            Berth = slot.ToString(), Delivery = StationDelivery.Decode(ini.Get(section, "delivery").ToString()),
            Dock = ini.Get(section, "dock").ToString(), Buffer = ini.Get(section, "buffer").ToString(),
            Position = ini.Get(section, "position").ToString(), Name = ini.Get(section, "name").ToString(),
            Type = ini.Get(section, "type").ToString(), Before = ini.Get(section, "from").ToInt64(-1),
            TargetBefore = ini.Get(section, "to").ToInt64(-1)
        };
        Vector3I ignored;
        if (job.Delivery == null || accounting.Status(job.Delivery) != "new" || !carriers.Add(job.Delivery.Carrier)
            || job.Dock.Length == 0 || !docks.Add(job.Dock) || job.Buffer.Length == 0 || !buffers.Add(job.Buffer)
            || !StationAccounting.ReadStock(ini, "StationPending" + slot, job.Delivered)
            || (job.Type.Length == 0 ? job.Before != 0 || job.TargetBefore != 0
                : !StationAccounting.ValidType(job.Type) || !ReadPosition(job.Position, out ignored) || job.Name.Length == 0
                    || job.Before <= 0 || job.TargetBefore < 0)) return false;
        int gas = ini.Get(section, "gas").ToInt32(0);
        if (gas < 0 || gas > 16) return false;
        for (int i = 0; i < gas; i++)
        {
            string value = ini.Get(section, "tank" + i).ToString();
            if (value.Length < 2 || value[0] != '0' && value[0] != '1' || job.GasOriginal.ContainsKey(value.Substring(1))) return false;
            job.GasOriginal.Add(value.Substring(1), value[0] == '1');
        }
        jobs.Add(job.Berth, job);
    }
    return true;
}

T FindExact<T>(string name, IMyCubeGrid grid) where T : class, IMyTerminalBlock
{
    if (name.Length == 0) return null;
    blocks.Clear();
    GridTerminalSystem.GetBlocksOfType<IMyTerminalBlock>(blocks,
        block => block.CubeGrid == grid && block.CustomName == name && block is T);
    return blocks.Count == 1 ? blocks[0] as T : null;
}

static bool IsCarrierCargo(IMyTerminalBlock block, string carrier)
{
    string prefix = carrier + " Cargo Container";
    return block.CustomName == prefix || block.CustomName.StartsWith(prefix + " ", StringComparison.Ordinal);
}

static string FormatPosition(Vector3I p) { return p.X + ":" + p.Y + ":" + p.Z; }
static string BlockKey(IMyTerminalBlock block) { return FormatPosition(block.Position) + "|" + block.CustomName; }
static bool ReadPosition(string text, out Vector3I pos)
{
    var p = text.Split(':');
    int x, y, z;
    pos = Vector3I.Zero;
    if (p.Length != 3 || !int.TryParse(p[0], out x) || !int.TryParse(p[1], out y) || !int.TryParse(p[2], out z)) return false;
    pos = new Vector3I(x, y, z);
    return true;
}

void RenderStationReport()
{
    var display = FindExact<IMyTextPanel>(stationConfig.Get("Station", "ReportLCD").ToString(), Me.CubeGrid);
    if (display == null) return;
    display.ContentType = ContentType.TEXT_AND_IMAGE;
    var text = new StringBuilder("Station report\n");
    text.Append("Asteroids delivered  ").AppendLine(accounting.Asteroids.ToString());
    text.AppendLine(jobs.Count == 0 ? "Ready" : "Berths transferring  " + jobs.Count);
    var names = new List<string>(accounting.Stock.Keys);
    names.Sort(StringComparer.OrdinalIgnoreCase);
    int pages = Math.Max(1, (names.Count + 7) / 8);
    int page = (updates / 30 - 1) % pages;
    for (int i = 8 * page; i < Math.Min(8 * (page + 1), names.Count); i++)
    {
        string type = names[i];
        int slash = type.IndexOf('/');
        text.Append(type.Substring(slash + 1)).Append(type.StartsWith("MyObjectBuilder_Ore/") ? " ore  " : " ingot  ")
            .AppendLine((accounting.Stock[type] / 1000000.0).ToString("N2"));
    }
    display.WriteText(text.ToString());
}
