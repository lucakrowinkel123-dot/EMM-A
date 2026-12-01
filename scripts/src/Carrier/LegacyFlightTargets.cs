// The historical single-PB Carrier has no separate Pilot or operation journal.
// Its legacy build keeps the direct precision commands used before the split.
// The current ship build supplies these methods from CarrierPilot/DepartureAlignment.
void BeginOrientedLeg(Vector3D position, Vector3D forward, Vector3D up)
{
    StartPrecisionTarget(position, forward, up);
}

void BeginCarrierDeparture(int index)
{
    StartPrecisionTarget(emma3CarrierRoutePositions[index], emma3CarrierRouteForwards[index], emma3CarrierRouteUps[index]);
}
