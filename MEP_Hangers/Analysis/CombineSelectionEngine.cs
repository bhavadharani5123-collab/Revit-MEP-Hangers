using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Analysis
{
    public class CombineSelectionEngine
    {
        private const double CosParallelThreshold = 0.985; // ~10 degrees tolerance

        /// <summary>
        /// Arranges multiple MEP elements (pipes, ducts, cable trays) into parallel service groups.
        /// Automatically identifies service direction, parallel runs, elevation, lateral spacing, and service dimensions.
        /// </summary>
        public List<CombineServiceGroup> ArrangeServices(List<MepElementInfo> elements, SupportRule rule)
        {
            var groups = new List<CombineServiceGroup>();
            if (elements == null || elements.Count == 0) return groups;

            var validElements = elements.Where(e => e.IsBoundaryValid && e.LengthMm > 0).ToList();
            if (validElements.Count == 0) return groups;

            // Partition elements into parallel clusters
            int n = validElements.Count;
            var adjacency = new List<List<int>>();
            for (int i = 0; i < n; i++) adjacency.Add(new List<int>());

            double elevTolFeet = (rule.CombineElevationToleranceMm > 0 ? rule.CombineElevationToleranceMm : 200.0) / 304.8;
            double maxSpacingFeet = (rule.CombineMaxServiceSpacingMm > 0 ? rule.CombineMaxServiceSpacingMm : 1000.0) / 304.8;

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (QualifyForCombinedSupport(validElements[i], validElements[j], elevTolFeet, maxSpacingFeet))
                    {
                        adjacency[i].Add(j);
                        adjacency[j].Add(i);
                    }
                }
            }

            var visited = new bool[n];
            int groupIndex = 1;

            for (int i = 0; i < n; i++)
            {
                if (visited[i]) continue;

                var cluster = new List<MepElementInfo>();
                var queue = new Queue<int>();
                queue.Enqueue(i);
                visited[i] = true;

                while (queue.Count > 0)
                {
                    int curr = queue.Dequeue();
                    cluster.Add(validElements[curr]);

                    foreach (int neighbor in adjacency[curr])
                    {
                        if (!visited[neighbor])
                        {
                            visited[neighbor] = true;
                            queue.Enqueue(neighbor);
                        }
                    }
                }

                var group = BuildCombineGroup(cluster, groupIndex++, rule);
                groups.Add(group);
            }

            return groups;
        }

        private bool QualifyForCombinedSupport(MepElementInfo e1, MepElementInfo e2, double elevTolFeet, double maxSpacingFeet)
        {
            // 1. Parallel Direction Check
            double dot = Math.Abs(e1.Direction.DotProduct(e2.Direction));
            if (dot < CosParallelThreshold) return false;

            // 2. Elevation check
            double avgZ1 = (e1.StartPoint.Z + e1.EndPoint.Z) * 0.5;
            double avgZ2 = (e2.StartPoint.Z + e2.EndPoint.Z) * 0.5;
            if (Math.Abs(avgZ1 - avgZ2) > elevTolFeet) return false;

            // 3. Lateral Distance check
            double distance = ComputePerpendicularDistance(e1, e2);
            if (distance > maxSpacingFeet) return false;

            // 4. Overlap check
            double overlap = ComputeLongitudinalOverlap(e1, e2);
            if (overlap <= 0.5) return false; // At least 6 inches overlap

            return true;
        }

        private double ComputePerpendicularDistance(MepElementInfo e1, MepElementInfo e2)
        {
            if (e1.CenterlineCurve == null || e2.CenterlineCurve == null) return double.MaxValue;
            XYZ mid1 = (e1.StartPoint + e1.EndPoint) * 0.5;
            XYZ v = mid1 - e2.StartPoint;
            double t = v.DotProduct(e2.Direction);
            XYZ proj = e2.StartPoint + (e2.Direction * t);
            return mid1.DistanceTo(proj);
        }

        private double ComputeLongitudinalOverlap(MepElementInfo e1, MepElementInfo e2)
        {
            XYZ refOrigin = e1.StartPoint;
            XYZ refDir = e1.Direction;

            double s1_0 = (e1.StartPoint - refOrigin).DotProduct(refDir);
            double s1_1 = (e1.EndPoint - refOrigin).DotProduct(refDir);
            double min1 = Math.Min(s1_0, s1_1);
            double max1 = Math.Max(s1_0, s1_1);

            double s2_0 = (e2.StartPoint - refOrigin).DotProduct(refDir);
            double s2_1 = (e2.EndPoint - refOrigin).DotProduct(refDir);
            double min2 = Math.Min(s2_0, s2_1);
            double max2 = Math.Max(s2_0, s2_1);

            double start = Math.Max(min1, min2);
            double end = Math.Min(max1, max2);
            return Math.Max(0.0, end - start);
        }

        private CombineServiceGroup BuildCombineGroup(List<MepElementInfo> cluster, int groupIndex, SupportRule rule)
        {
            var primary = cluster.First();
            XYZ refDir = primary.Direction;
            XYZ perpDir = new XYZ(-refDir.Y, refDir.X, 0.0);
            if (perpDir.IsZeroLength()) perpDir = XYZ.BasisY;
            perpDir = perpDir.Normalize();

            XYZ refOrigin = primary.StartPoint;

            // Sort services laterally across transverse direction
            var sorted = cluster.OrderBy(e => (e.StartPoint - refOrigin).DotProduct(perpDir)).ToList();

            double rodClearanceMm = rule.CombineRodToServiceClearanceMm > 0 ? rule.CombineRodToServiceClearanceMm : 10.0;
            double overhangMm = rule.CombineChannelOverhangMm > 0 ? rule.CombineChannelOverhangMm : 20.0;

            // Compute half widths including insulation and boundary clearance
            var lateralExtents = new List<(MepElementInfo elem, double leftMm, double rightMm, double centerMm)>();

            foreach (var elem in sorted)
            {
                double centerMm = (elem.StartPoint - refOrigin).DotProduct(perpDir) * 304.8;
                double halfWidthMm;

                if (elem.Category == MepCategory.Pipe || (elem.Category == MepCategory.Duct && elem.Shape == DuctShape.Round))
                {
                    double rad = (elem.DiameterMm / 2.0) + (rule.IncludeInsulation ? elem.InsulationThicknessMm : 0.0);
                    halfWidthMm = rad + rule.BoundaryOffsetMm;
                }
                else
                {
                    halfWidthMm = (elem.WidthMm / 2.0) + (rule.IncludeInsulation ? elem.InsulationThicknessMm : 0.0) + rule.BoundaryOffsetMm;
                }

                double left = centerMm - halfWidthMm;
                double right = centerMm + halfWidthMm;
                lateralExtents.Add((elem, left, right, centerMm));
            }

            double groupMinLeft = lateralExtents.Min(x => x.leftMm);
            double groupMaxRight = lateralExtents.Max(x => x.rightMm);
            double totalSpanMm = Math.Max(100.0, groupMaxRight - groupMinLeft);

            double frameWidthMm = totalSpanMm + (2.0 * rodClearanceMm) + (2.0 * overhangMm);
            double rodCenterSpanMm = totalSpanMm + (2.0 * rodClearanceMm);

            // Compute arranged service items
            var serviceItems = new List<CombineServiceItem>();
            var lateralSpacings = new List<double>();

            for (int i = 0; i < lateralExtents.Count; i++)
            {
                var cur = lateralExtents[i];
                double clrToNext = 0.0;
                if (i < lateralExtents.Count - 1)
                {
                    var next = lateralExtents[i + 1];
                    clrToNext = Math.Max(0.0, next.leftMm - cur.rightMm);
                    lateralSpacings.Add(clrToNext);
                }

                string dims = cur.elem.Category switch
                {
                    MepCategory.Pipe => $"Ø{cur.elem.DiameterMm:F0} mm",
                    MepCategory.CableTray => $"{cur.elem.WidthMm:F0} x {cur.elem.HeightMm:F0} mm",
                    MepCategory.Duct => cur.elem.Shape == DuctShape.Round ? $"Ø{cur.elem.DiameterMm:F0} mm" : $"{cur.elem.WidthMm:F0} x {cur.elem.HeightMm:F0} mm",
                    _ => "N/A"
                };

                serviceItems.Add(new CombineServiceItem
                {
                    ElementId = cur.elem.ElementId,
                    Category = cur.elem.Category,
                    CategoryName = cur.elem.CategoryName,
                    TypeName = cur.elem.TypeName,
                    DimensionsText = dims,
                    MiddleElevationMm = cur.elem.MiddleElevationMm,
                    BottomElevationMm = cur.elem.BottomElevationMm,
                    TopElevationMm = cur.elem.TopElevationMm,
                    InsulationThicknessMm = cur.elem.InsulationThicknessMm,
                    LateralOffsetFromLeftMm = cur.leftMm - groupMinLeft,
                    LateralOffsetFromCenterMm = cur.centerMm - ((groupMinLeft + groupMaxRight) / 2.0),
                    ClearanceToNextMm = clrToNext
                });
            }

            // Lowest bottom elevation across all services in world 3D coordinates (mm)
            // Rule:
            // 1. Cable Tray: Hanger bearer channel mapped 2 to 3 mm below tray (2.5 mm).
            // 2. Pipes & Ducts: Insulation is strictly calculated and included.
            double minBottomMm = sorted.Min(e =>
            {
                double centerZ = (e.StartPoint.Z + e.EndPoint.Z) * 0.5 * 304.8;
                double halfH = (e.HeightMm > 0 ? e.HeightMm : e.DiameterMm) / 2.0;
                double b = centerZ - halfH;
                if (rule.IncludeInsulation && e.InsulationThicknessMm > 0) b -= e.InsulationThicknessMm;
                double clearMm = e.Category == MepCategory.CableTray ? 2.5 : (rule.PipeClearanceMm >= 0 ? rule.PipeClearanceMm : 0.0);
                b -= clearMm;
                return b;
            });

            double maxTopMm = sorted.Max(e =>
            {
                double centerZ = (e.StartPoint.Z + e.EndPoint.Z) * 0.5 * 304.8;
                double halfH = (e.HeightMm > 0 ? e.HeightMm : e.DiameterMm) / 2.0;
                double t = centerZ + halfH;
                if (rule.IncludeInsulation && e.InsulationThicknessMm > 0) t += e.InsulationThicknessMm;
                t += rule.BoundaryOffsetMm;
                return t;
            });

            // Longitudinal overlap
            double overlapStart = double.MinValue;
            double overlapEnd = double.MaxValue;
            foreach (var e in sorted)
            {
                double s0 = (e.StartPoint - refOrigin).DotProduct(refDir);
                double s1 = (e.EndPoint - refOrigin).DotProduct(refDir);
                overlapStart = Math.Max(overlapStart, Math.Min(s0, s1));
                overlapEnd = Math.Min(overlapEnd, Math.Max(s0, s1));
            }

            double overlapMm = Math.Max(0.0, (overlapEnd - overlapStart) * 304.8);
            if (overlapMm <= 0) overlapMm = primary.LengthMm;

            int pipeCount = sorted.Count(e => e.Category == MepCategory.Pipe);
            int ductCount = sorted.Count(e => e.Category == MepCategory.Duct);
            int trayCount = sorted.Count(e => e.Category == MepCategory.CableTray);

            var countParts = new List<string>();
            if (pipeCount > 0) countParts.Add($"{pipeCount} Pipe{(pipeCount > 1 ? "s" : "")}");
            if (ductCount > 0) countParts.Add($"{ductCount} Duct{(ductCount > 1 ? "s" : "")}");
            if (trayCount > 0) countParts.Add($"{trayCount} Tray{(trayCount > 1 ? "s" : "")}");

            string countSummary = countParts.Count > 0 ? string.Join(", ", countParts) : $"{sorted.Count} Services";
            string spacingSummary = lateralSpacings.Count > 0 
                ? $"Clearances: {string.Join(" | ", lateralSpacings.Select(s => $"{s:F0}mm"))}" 
                : "Single Run";

            return new CombineServiceGroup
            {
                GroupId = $"CSG-{groupIndex:D4}",
                Elements = sorted,
                ElementIds = sorted.Select(e => e.ElementId).ToList(),
                Direction = refDir,
                TransverseDirection = perpDir,
                UpDirection = primary.UpDirection,
                MinBottomElevationMm = minBottomMm,
                OriginalMinBottomElevationMm = minBottomMm,
                MaxTopElevationMm = maxTopMm,
                AverageElevationMm = (minBottomMm + maxTopMm) / 2.0,
                TotalLateralSpanMm = totalSpanMm,
                FrameWidthMm = frameWidthMm,
                RodCentersSpanMm = rodCenterSpanMm,
                OverlappingLengthMm = overlapMm,
                ServiceCountSummary = countSummary,
                SpacingSummary = spacingSummary,
                ArrangedServices = serviceItems,
                LevelName = (rule != null && rule.TargetLevelIdValue > 0 && !string.IsNullOrWhiteSpace(rule.TargetLevelName))
                    ? rule.TargetLevelName
                    : primary.LevelName,
                LevelId = (rule != null && rule.TargetLevelIdValue > 0)
                    ? rule.TargetLevelIdValue.ToElementIdCompat()
                    : primary.LevelId,
                IsSloped = sorted.Any(e => e.IsSloped),
                Status = "Arranged"
            };
        }

        /// <summary>
        /// Calculates shared trapeze support candidate stations along a combined services run.
        /// Includes fitting avoidance (shifting 30 to 60 mm away from fittings, then continuing default spacing).
        /// Raytraces structural slab above to set suspension rod height directly from floor height.
        /// </summary>
        public List<SupportCandidate> CalculateCombineSupportCandidates(
            Document doc,
            CombineServiceGroup group,
            SupportRule rule,
            IStructuralFloorService floorService,
            ref int candidateCounter)
        {
            var candidates = new List<SupportCandidate>();
            if (group.Elements.Count == 0) return candidates;

            var primary = group.Elements.First();
            XYZ refOrigin = primary.StartPoint;
            XYZ refDir = group.Direction;
            XYZ perpDir = group.TransverseDirection;

            // Longitudinal bounds
            double overlapStart = double.MinValue;
            double overlapEnd = double.MaxValue;
            foreach (var e in group.Elements)
            {
                double s0 = (e.StartPoint - refOrigin).DotProduct(refDir);
                double s1 = (e.EndPoint - refOrigin).DotProduct(refDir);
                overlapStart = Math.Max(overlapStart, Math.Min(s0, s1));
                overlapEnd = Math.Min(overlapEnd, Math.Max(s0, s1));
            }

            double overlapLengthMm = Math.Max(0.0, (overlapEnd - overlapStart) * 304.8);
            if (overlapLengthMm <= 0)
            {
                overlapStart = 0.0;
                overlapEnd = primary.LengthFeet;
                overlapLengthMm = primary.LengthMm;
            }

            double firstOffsetMm = rule.CombineFirstOffsetMm > 0 ? rule.CombineFirstOffsetMm : rule.FirstOffsetMm;
            double lastOffsetMm = rule.CombineLastOffsetMm; // default 0.0
            double spacingMm = rule.CombineSupportSpacingMm > 0 ? rule.CombineSupportSpacingMm : rule.SupportSpacingMm;
            double fittingShiftMm = rule.FittingAvoidanceOffsetMm >= 30.0 ? rule.FittingAvoidanceOffsetMm : 50.0;

            // Collect any fittings on any of the group elements
            bool anyStartFitting = group.Elements.Any(e => e.HasStartFitting);
            bool anyEndFitting = group.Elements.Any(e => e.HasEndFitting);
            double maxStartBufferMm = group.Elements.Where(e => e.HasStartFitting).Select(e => e.StartFittingBufferMm).DefaultIfEmpty(0).Max();
            double maxEndBufferMm = group.Elements.Where(e => e.HasEndFitting).Select(e => e.EndFittingBufferMm).DefaultIfEmpty(0).Max();

            double startDistMm = firstOffsetMm;
            if (anyStartFitting && startDistMm < (maxStartBufferMm + fittingShiftMm))
            {
                startDistMm = maxStartBufferMm + fittingShiftMm;
            }

            double endFittingZoneStart = anyEndFitting ? (overlapLengthMm - maxEndBufferMm) : overlapLengthMm;

            var stationOffsets = new List<double>();
            double curDist = startDistMm;

            while (curDist <= (overlapLengthMm - lastOffsetMm + 0.1))
            {
                if (anyEndFitting && curDist >= endFittingZoneStart)
                {
                    double adj = endFittingZoneStart - fittingShiftMm;
                    if (adj > (stationOffsets.Count > 0 ? stationOffsets.Last() + 100.0 : 0.0))
                    {
                        stationOffsets.Add(adj);
                    }
                    break;
                }

                stationOffsets.Add(curDist);
                // Continue default distance as enrolled by user
                curDist += spacingMm;
            }

            // ── Lateral group center in WORLD coordinates ───────────────────────────────────────────
            // Project every element's midpoint onto perpDir (world) to find the true geometric center
            // of the entire combined group, independent of which element is 'primary' / refOrigin.
            double groupCenterPerpFt = 0.0;
            {
                double minPerpFt = double.MaxValue;
                double maxPerpFt = double.MinValue;
                foreach (var e in group.Elements)
                {
                    XYZ eMid = (e.StartPoint + e.EndPoint) * 0.5;
                    double halfW = (e.Category == MepCategory.Pipe || (e.Category == MepCategory.Duct && e.Shape == DuctShape.Round))
                        ? (e.DiameterMm / 2.0 + (rule.IncludeInsulation ? e.InsulationThicknessMm : 0.0)) / 304.8
                        : (e.WidthMm / 2.0 + (rule.IncludeInsulation ? e.InsulationThicknessMm : 0.0)) / 304.8;

                    double ePerpFt = eMid.DotProduct(perpDir); // world projection
                    minPerpFt = Math.Min(minPerpFt, ePerpFt - halfW);
                    maxPerpFt = Math.Max(maxPerpFt, ePerpFt + halfW);
                }
                groupCenterPerpFt = (minPerpFt + maxPerpFt) * 0.5;
            }

            foreach (var distMm in stationOffsets)
            {
                candidateCounter++;
                double sFt = (overlapStart * 304.8 + distMm) / 304.8;
                XYZ stationPt = refOrigin + (refDir * sFt);

                // Place the support center at the world-space midpoint of the entire group span (perpendicular)
                // Strip the existing perpDir component from stationPt and replace with the computed group center.
                double stationPerpFt = stationPt.DotProduct(perpDir);
                double deltaPerpFt = groupCenterPerpFt - stationPerpFt;
                XYZ centerPt = stationPt + (perpDir * deltaPerpFt);

                // ── Dynamic 3D Elevation Calculation at this Station (Handles Sloped & Flat Runs) ──
                double stationMinBottomZMm = double.MaxValue;
                double stationMaxTopZMm = double.MinValue;
                double sumCenterZ = 0.0;

                foreach (var e in group.Elements)
                {
                    XYZ ptOnElem = GetPointOnServiceAtStation(e, refOrigin, refDir, sFt);
                    double halfH = (e.HeightMm > 0 ? e.HeightMm : e.DiameterMm) / 2.0;
                    double insulMm = rule.IncludeInsulation ? e.InsulationThicknessMm : 0.0;
                    double clearMm = e.Category == MepCategory.CableTray ? 2.5 : (rule.PipeClearanceMm >= 0 ? rule.PipeClearanceMm : 0.0);

                    double elemBottomZMm = (ptOnElem.Z * 304.8) - halfH - insulMm - clearMm;
                    double elemTopZMm = (ptOnElem.Z * 304.8) + halfH + insulMm + clearMm;

                    stationMinBottomZMm = Math.Min(stationMinBottomZMm, elemBottomZMm);
                    stationMaxTopZMm = Math.Max(stationMaxTopZMm, elemTopZMm);
                    sumCenterZ += ptOnElem.Z;
                }

                if (stationMinBottomZMm == double.MaxValue)
                {
                    stationMinBottomZMm = group.MinBottomElevationMm;
                    stationMaxTopZMm = group.MaxTopElevationMm;
                    sumCenterZ = (group.AverageElevationMm / 304.8) * group.Elements.Count;
                }

                // Apply any user elevation adjustments made in the editable properties panel
                double deltaElevMm = group.MinBottomElevationMm - group.OriginalMinBottomElevationMm;
                if (Math.Abs(deltaElevMm) > 0.01)
                {
                    stationMinBottomZMm += deltaElevMm;
                    stationMaxTopZMm += deltaElevMm;
                    sumCenterZ += (deltaElevMm / 304.8) * Math.Max(1, group.Elements.Count);
                }

                double stationAvgCenterZFt = sumCenterZ / Math.Max(1, group.Elements.Count);
                double stationBottomElevFt = stationMinBottomZMm / 304.8;
                XYZ placePt = new XYZ(centerPt.X, centerPt.Y, stationBottomElevFt);
                XYZ centerlinePt = new XYZ(centerPt.X, centerPt.Y, stationAvgCenterZFt);

                double hostLevelElevationMm = 0.0;
                if (group.LevelId != ElementId.InvalidElementId)
                {
                    var lvl = doc.GetElement(group.LevelId) as Level;
                    if (lvl != null) hostLevelElevationMm = lvl.Elevation * 304.8;
                }

                var cand = new SupportCandidate
                {
                    SupportId = $"TRAP-{candidateCounter:D4}",
                    MepElementId = primary.ElementId,
                    MepCategory = primary.Category, // True primary service category
                    Position = placePt,
                    CenterlinePosition = centerlinePt,
                    Direction = refDir,
                    UpDirection = XYZ.BasisZ,
                    MepDirection = refDir,
                    IsVertical = false,

                    EffectiveWidthMm = group.FrameWidthMm,
                    EffectiveHeightMm = Math.Max(stationMaxTopZMm - stationMinBottomZMm, 150.0),
                    DistanceFromStartMm = distMm,
                    DistanceFromEndMm = overlapLengthMm - distMm,
                    ElevationMm = stationMinBottomZMm,
                    ElevationFromLevelMm = stationMinBottomZMm - hostLevelElevationMm,
                    BottomBoundaryElevationMm = stationMinBottomZMm,
                    LevelId = group.LevelId,
                    LevelName = group.LevelName,
                    RequiresSlab = rule.DetectStructuralFloor,
                    Status = SupportStatus.Clear,

                    // Combine specific properties
                    IsCombineGroup = true,
                    GroupId = group.GroupId,
                    GroupPipeCount = group.Elements.Count,
                    GroupSpanMm = group.FrameWidthMm,
                    RodCentersSpanMm = group.RodCentersSpanMm,
                    PipeToRodClearanceMm = rule.CombineRodToServiceClearanceMm,
                    ChannelOverhangMm = rule.CombineChannelOverhangMm,
                    ContainedElementIds = group.ElementIds.ToList(),
                    ContainedPipeIds = group.Elements.Where(e => e.Category == MepCategory.Pipe).Select(e => e.ElementId).ToList(),
                    CombineArrangementDetails = $"{group.ServiceCountSummary} | Frame: {group.FrameWidthMm:F0}mm | Rod Span: {group.RodCentersSpanMm:F0}mm"
                };

                // Apply selected family symbol
                if (rule.CombineSymbolIdValue > 0)
                {
                    cand.FamilySymbolId = rule.CombineSymbolIdValue.ToElementIdCompat();
                }
                else if (rule.SelectedSymbolIdValue > 0)
                {
                    cand.FamilySymbolId = rule.SelectedSymbolIdValue.ToElementIdCompat();
                }

                // Detect structural floor/slab directly above to set suspension rod length
                if (rule.DetectStructuralFloor)
                {
                    floorService.DetectFloorAndCalculateRod(doc, cand, rule);
                }

                candidates.Add(cand);
            }

            return candidates;
        }

        /// <summary>
        /// Evaluates the true 3D centerline point on an MEP element at a specific longitudinal distance along the run.
        /// Accurately preserves sloped pipe/duct/tray elevations at every support station.
        /// </summary>
        private static XYZ GetPointOnServiceAtStation(
            MepElementInfo elem, 
            XYZ refOrigin, 
            XYZ refDir, 
            double longitudinalFeet)
        {
            if (elem.CenterlineCurve != null)
            {
                XYZ stationPointOnRefAxis = refOrigin + (refDir * longitudinalFeet);
                try
                {
                    var proj = elem.CenterlineCurve.Project(stationPointOnRefAxis);
                    if (proj != null)
                    {
                        return proj.XYZPoint;
                    }
                }
                catch { }
            }

            // Linear interpolation along 3D element start to end
            double sStart = (elem.StartPoint - refOrigin).DotProduct(refDir);
            double sEnd = (elem.EndPoint - refOrigin).DotProduct(refDir);
            double span = sEnd - sStart;
            double t = Math.Abs(span) > 1e-6 ? (longitudinalFeet - sStart) / span : 0.0;
            t = Math.Min(Math.Max(t, 0.0), 1.0);
            return elem.StartPoint + ((elem.EndPoint - elem.StartPoint) * t);
        }
    }
}
