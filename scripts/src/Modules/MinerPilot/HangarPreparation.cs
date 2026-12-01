void BeginHangarStorage(string command)
{
    bool prepare = command.StartsWith("HangarPrepare|", StringComparison.OrdinalIgnoreCase);
    string[] fields = command.Split('|'); int operation = 0;
    if (prepare ? fields.Length != 2 : fields.Length != 5 && fields.Length != 6) return;
    if ((prepare || fields.Length == 6) && (!int.TryParse(fields[fields.Length - 1], out operation) || operation <= 0)) return;

    bool activeStorageOperation = hangarState == HangarState.FinalService
        || hangarState == HangarState.UndockingForStore
        || hangarState == HangarState.MovingToHangar
        || hangarState == HangarState.AwaitingStore;
    if (activeStorageOperation && hangarOperationId > 0 && operation > 0)
    {
        if (operation != hangarOperationId)
        {
            ScriptLog("Hangar: rejected a new storage operation while operation " + hangarOperationId + " is active.");
            return;
        }

        if (!prepare && hangarState == HangarState.FinalService && IsMinerDocked())
        {
            if (!TryApplyHangarPose(command)) return;
            CaptureHangarConnectorOrientation();
        }
        SendHangarProgress(hangarState == HangarState.AwaitingStore ? "store_ready" : prepare ? "prepare_accepted" : "store_accepted");
        ScriptLog("Hangar: repeated storage command acknowledged without restarting the active operation.");
        return;
    }

    if (!IsMinerDocked() && !IsMergerDocked())
    {
        ScriptLog("Hangar: storage request rejected because Miner is not docked.");
        return;
    }

    if (prepare)
    {
        if (fields.Length != 2) return;
        hangarTargetPosition = hangarTargetForward = hangarTargetUp = Vector3D.Zero;
    }
    else
    {
        if (!TryApplyHangarPose(command)) return;
        CaptureHangarConnectorOrientation();
    }
    if (operation > 0) hangarOperationId = operation;
    hangarState = HangarState.FinalService;
    hangarLaunchUndocked = false;
    hangarBroadcastTicks = 0;
    hangarPhaseElapsedTicks = 0;
    pathCompleteBroadcastTicks = 0;
    SetDrills(false);
    // A recompile while already connected can leave docked power settings unapplied.
    // Reassert them here so tanks stockpile during final service.
    ApplyDockedPowerState();
    ScheduleOreTransfer();
    fullStateDirty = true;
    SendHangarProgress(prepare ? "prepare_accepted" : "store_accepted");
    ScriptLog("Hangar: finishing service; preserving the docked Miner orientation for storage.");
}
