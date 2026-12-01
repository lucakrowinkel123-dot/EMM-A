"""Verify that each production ingress and publication site obeys the material range contract."""
from pathlib import Path
import re
import sys

root = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parents[2] / "plugin" / "src"
def read(name):
    return (root / (name + ".cs")).read_text(encoding="utf-8-sig")

planning = read("Emma3Controller.Planning")
background = read("Emma3Controller.BackgroundScanning")
controller = read("Emma3Controller")
survey = read("Emma3Controller.Survey")
departure = read("Emma3Controller.Departure")
bridge = read("Emma3Controller.Bridge")
all_sources = "\n".join(p.read_text(encoding="utf-8-sig") for p in root.glob("*.cs"))
checks = {
    "all ore scan callers pass an explicit sphere": sorted(re.findall(r"(?i)\bscanner\.Begin\((.*?)\);", all_sources)) == ["voxel, coverage"] * 2,
    "explicit and automatic scans require live coverage": all("blocks.TryGetScanSphere(out var coverage)" in source and "DetectorScanPolicy.Overlaps(coverage.Center" in source for source in (planning, background)),
    "inactivity cancels the worker before a seat-loss early return": 0 <= controller.find("!blocks.CanPublishMap(scanner.Current)") < controller.find("if (!blocks.IsCarrierPilot ||"),
    "idle survey pulse follows detector availability": bool(re.search(r"bool surveying =[^;]*blocks.TryGetScanSphere",bridge)),
    "only equally covered maps may be reused": "SameCoverage(map.ScanSphere, coverage" in planning and "SameCoverage(previous, coverage" in background,
    "pending route publication revalidates the map": 0 <= planning.find("!blocks.CanPublishMap(job.Map)") < planning.find("PublishPlan(bridge, activePlan"),
    "ore publication and UI revalidate": "blocks.CanPublishMap(map)" in survey and "blocks.CanPublishMap(planningOre)" in controller,
    "departure maps are geometry only": "job.Scanner.BeginGeometry(voxel)" in departure and "RecordCompletedScan(" not in departure,
    "visualization and recovery distinguish scoped output": "B-SCOPED" in read("VisualizationSnapshotStore") and "fleet-routes-scoped" in read("Emma3Controller.FleetPublication") and "planner-replies-scoped" in read("Emma3Controller.PlanRequests"),
    "partial Ice coverage cannot enable whole-body slicing": "ScanSphere.Contains(EntityBox) == ContainmentType.Contains" in read("Models") and ".IsWholeIce" in read("RoutePlanner.Fleet"),
}
for message, passed in checks.items():
    print(("PASS " if passed else "FAIL ") + message)
sys.exit(0 if all(checks.values()) else 1)
