using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Analysis
{
    public class ChilledWaterGroupingEngine
    {
        private const double CosParallelThreshold = 0.995; // ~5.7 degrees tolerance

        /// <summary>
        /// Groups chilled water pipes based on parallel direction, elevation tolerance, and maximum pipe-to-pipe spacing.
        /// </summary>
        public List<ChilledWaterPipeGroup> GroupPipes(List<MepElementInfo> pipes, SupportRule rule)
        {
            var groups = new List<ChilledWaterPipeGroup>();
            if (pipes == null || pipes.Count == 0) return groups;

            // If grouping is disabled, wrap each pipe in an individual group
            if (!rule.GroupParallelPipes)
            {
                int singleIdx = 1;
                foreach (var pipe in pipes)
                {
                    var singleGroup = new ChilledWaterPipeGroup
                    {
                        GroupId = $"CWG-{singleIdx:D4}",
                        SystemName = string.IsNullOrWhiteSpace(pipe.SystemName) ? "Chilled Water" : pipe.SystemName,
                        Pipes = new List<MepElementInfo> { pipe },
                        PipeIds = new List<ElementId> { pipe.ElementId },
                        Direction = pipe.Direction,
                        UpDirection = pipe.UpDirection,
                        AverageElevationMm = pipe.StartPoint.Z * 304.8,
                        MinBottomElevationMm = (pipe.StartPoint.Z * 304.8) - (pipe.DiameterMm / 2.0) - pipe.InsulationThicknessMm,
                        MaxTopElevationMm = (pipe.StartPoint.Z * 304.8) + (pipe.DiameterMm / 2.0) + pipe.InsulationThicknessMm,
                        TransverseSpanMm = pipe.EffectiveDiameterMm,
                        TotalBoundingSpanMm = pipe.EffectiveDiameterMm + (2 * rule.ChilledWaterBoundaryOffsetMm),
                        TotalLengthMm = pipe.LengthMm,
                        IsSloped = pipe.IsSloped,
                        LevelName = pipe.LevelName,
                        LevelId = pipe.LevelId,
                        SpacingSummary = "Single Pipe"
                    };
                    groups.Add(singleGroup);
                    singleIdx++;
                }
                return groups;
            }

            // Build adjacency graph of qualifying parallel pipes
            int n = pipes.Count;
            var adjacency = new List<List<int>>();
            for (int i = 0; i < n; i++) adjacency.Add(new List<int>());

            double elevTolFeet = rule.ChilledWaterElevationToleranceMm / 304.8;
            double maxSpacingFeet = rule.ChilledWaterMaxPipeSpacingMm / 304.8;

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (QualifyForCommonSupport(pipes[i], pipes[j], rule, elevTolFeet, maxSpacingFeet))
                    {
                        adjacency[i].Add(j);
                        adjacency[j].Add(i);
                    }
                }
            }

            // Find connected components (pipe clusters)
            var visited = new bool[n];
            int groupIndex = 1;

            for (int i = 0; i < n; i++)
            {
                if (visited[i]) continue;

                var clusterIndices = new List<int>();
                var queue = new Queue<int>();
                queue.Enqueue(i);
                visited[i] = true;

                while (queue.Count > 0)
                {
                    int curr = queue.Dequeue();
                    clusterIndices.Add(curr);

                    foreach (int neighbor in adjacency[curr])
                    {
                        if (!visited[neighbor])
                        {
                            visited[neighbor] = true;
                            queue.Enqueue(neighbor);
                        }
                    }
                }

                var clusterPipes = clusterIndices.Select(idx => pipes[idx]).ToList();
                var group = BuildGroupFromCluster(clusterPipes, groupIndex++, rule);
                groups.Add(group);
            }

            return groups;
        }

        private bool QualifyForCommonSupport(
            MepElementInfo p1, 
            MepElementInfo p2, 
            SupportRule rule, 
            double elevTolFeet, 
            double maxSpacingFeet)
        {
            // 1. Parallel Direction Check
            XYZ d1 = p1.Direction;
            XYZ d2 = p2.Direction;
            double dot = d1.DotProduct(d2);

            if (rule.SameDirection)
            {
                if (dot < CosParallelThreshold) return false;
            }
            else
            {
                if (Math.Abs(dot) < CosParallelThreshold) return false;
            }

            // 2. Elevation Check
            if (rule.SameElevation)
            {
                double avgZ1 = (p1.StartPoint.Z + p1.EndPoint.Z) * 0.5;
                double avgZ2 = (p2.StartPoint.Z + p2.EndPoint.Z) * 0.5;
                if (Math.Abs(avgZ1 - avgZ2) > elevTolFeet) return false;
            }

            // 3. Lateral / Transverse Distance Check
            // Calculate perpendicular distance between the two pipe line segments in XY / 3D
            double distance = ComputePerpendicularDistance(p1, p2);
            if (distance > maxSpacingFeet) return false;

            // 4. Longitudinal Overlap Check
            double overlap = ComputeLongitudinalOverlap(p1, p2);
            if (overlap <= 1.0) // At least 1 foot of parallel overlap
            {
                return false;
            }

            return true;
        }

        private double ComputePerpendicularDistance(MepElementInfo p1, MepElementInfo p2)
        {
            if (p1.CenterlineCurve == null || p2.CenterlineCurve == null) return double.MaxValue;

            XYZ mid1 = (p1.StartPoint + p1.EndPoint) * 0.5;
            XYZ dir = p1.Direction;

            // Project mid1 onto p2's line
            XYZ v = mid1 - p2.StartPoint;
            double t = v.DotProduct(p2.Direction);
            XYZ proj = p2.StartPoint + (p2.Direction * t);

            return mid1.DistanceTo(proj);
        }

        private double ComputeLongitudinalOverlap(MepElementInfo p1, MepElementInfo p2)
        {
            XYZ refOrigin = p1.StartPoint;
            XYZ refDir = p1.Direction;

            double s1_start = 0.0;
            double s1_end = (p1.EndPoint - refOrigin).DotProduct(refDir);
            double min1 = Math.Min(s1_start, s1_end);
            double max1 = Math.Max(s1_start, s1_end);

            double s2_start = (p2.StartPoint - refOrigin).DotProduct(refDir);
            double s2_end = (p2.EndPoint - refOrigin).DotProduct(refDir);
            double min2 = Math.Min(s2_start, s2_end);
            double max2 = Math.Max(s2_start, s2_end);

            double overlapStart = Math.Max(min1, min2);
            double overlapEnd = Math.Min(max1, max2);

            return Math.Max(0.0, overlapEnd - overlapStart);
        }

        private ChilledWaterPipeGroup BuildGroupFromCluster(
            List<MepElementInfo> clusterPipes, 
            int groupIndex, 
            SupportRule rule)
        {
            var primary = clusterPipes.First();
            XYZ refDir = primary.Direction;
            XYZ perpDir = new XYZ(-refDir.Y, refDir.X, 0.0);
            if (perpDir.IsZeroLength()) perpDir = XYZ.BasisY;
            perpDir = perpDir.Normalize();

            // Sort pipes laterally across the transverse direction
            XYZ refOrigin = primary.StartPoint;
            var sortedPipes = clusterPipes.OrderBy(p => (p.StartPoint - refOrigin).DotProduct(perpDir)).ToList();

            // Compute pipe-to-pipe lateral spacings
            var spacings = new List<double>();
            for (int i = 0; i < sortedPipes.Count - 1; i++)
            {
                double lat1 = (sortedPipes[i].StartPoint - refOrigin).DotProduct(perpDir);
                double lat2 = (sortedPipes[i + 1].StartPoint - refOrigin).DotProduct(perpDir);
                double c2cMm = Math.Abs(lat2 - lat1) * 304.8;
                spacings.Add(c2cMm);
            }

            string spacingSummary = spacings.Count > 0 
                ? $"C-C: {string.Join(" / ", spacings.Select(s => $"{s:F0}mm"))}" 
                : "Single Pipe";

            // Total group bounding span calculation across all pipes
            double minLat = sortedPipes.Min(p => 
                (p.StartPoint - refOrigin).DotProduct(perpDir) - (((p.DiameterMm / 2.0) + p.InsulationThicknessMm) / 304.8));
            double maxLat = sortedPipes.Max(p => 
                (p.StartPoint - refOrigin).DotProduct(perpDir) + (((p.DiameterMm / 2.0) + p.InsulationThicknessMm) / 304.8));

            double rawSpanMm = Math.Abs(maxLat - minLat) * 304.8;
            double totalSpanMm = rawSpanMm + (2.0 * rule.ChilledWaterBoundaryOffsetMm);

            double avgElevMm = sortedPipes.Average(p => (p.StartPoint.Z + p.EndPoint.Z) * 0.5) * 304.8;
            double minBottomElevMm = sortedPipes.Min(p => (Math.Min(p.StartPoint.Z, p.EndPoint.Z) * 304.8) - (p.DiameterMm / 2.0) - p.InsulationThicknessMm);
            double maxTopElevMm = sortedPipes.Max(p => (Math.Max(p.StartPoint.Z, p.EndPoint.Z) * 304.8) + (p.DiameterMm / 2.0) + p.InsulationThicknessMm);

            double totalLengthMm = sortedPipes.Max(p => p.LengthMm);
            bool isSloped = sortedPipes.Any(p => p.IsSloped);

            return new ChilledWaterPipeGroup
            {
                GroupId = $"CWG-{groupIndex:D4}",
                SystemName = string.IsNullOrWhiteSpace(primary.SystemName) ? "Chilled Water" : primary.SystemName,
                Pipes = sortedPipes,
                PipeIds = sortedPipes.Select(p => p.ElementId).ToList(),
                Direction = refDir,
                UpDirection = primary.UpDirection,
                TransverseDirection = perpDir,
                AverageElevationMm = avgElevMm,
                MinBottomElevationMm = minBottomElevMm,
                MaxTopElevationMm = maxTopElevMm,
                TransverseSpanMm = rawSpanMm,
                TotalBoundingSpanMm = totalSpanMm,
                TotalLengthMm = totalLengthMm,
                IsSloped = isSloped,
                LevelName = (rule != null && rule.TargetLevelIdValue > 0 && !string.IsNullOrWhiteSpace(rule.TargetLevelName))
                    ? rule.TargetLevelName
                    : primary.LevelName,
                LevelId = (rule != null && rule.TargetLevelIdValue > 0)
                    ? rule.TargetLevelIdValue.ToElementIdCompat()
                    : primary.LevelId,
                SpacingSummary = spacingSummary,
                Status = "Grouped"
            };
        }

        /// <summary>
        /// Calculates common support candidates along the overlapping span of a chilled water pipe group.
        /// Centerline position, bottom elevation, and geometric group center are strictly computed in 3D.
        /// </summary>
        public List<SupportCandidate> CalculateGroupSupportCandidates(
            ChilledWaterPipeGroup group, 
            SupportRule rule, 
            ref int candidateCounter)
        {
            var candidates = new List<SupportCandidate>();
            if (group.Pipes.Count == 0) return candidates;

            var primaryPipe = group.Pipes.First();
            XYZ refOrigin = primaryPipe.StartPoint;
            XYZ refDir = group.Direction;
            XYZ perpDir = group.TransverseDirection;

            // Determine overlapping longitudinal interval [s_start, s_end] along refDir
            double overlapStart = double.MinValue;
            double overlapEnd = double.MaxValue;

            foreach (var pipe in group.Pipes)
            {
                double s0 = (pipe.StartPoint - refOrigin).DotProduct(refDir);
                double s1 = (pipe.EndPoint - refOrigin).DotProduct(refDir);
                double pMin = Math.Min(s0, s1);
                double pMax = Math.Max(s0, s1);

                overlapStart = Math.Max(overlapStart, pMin);
                overlapEnd = Math.Min(overlapEnd, pMax);
            }

            double overlapLengthMm = Math.Max(0.0, (overlapEnd - overlapStart) * 304.8);
            if (overlapLengthMm <= 0)
            {
                // If overlap is tiny, use primary pipe length bounds
                overlapStart = 0.0;
                overlapEnd = primaryPipe.LengthFeet;
                overlapLengthMm = primaryPipe.LengthMm;
            }

            double firstOffsetMm = rule.ChilledWaterFirstOffsetMm > 0 ? rule.ChilledWaterFirstOffsetMm : rule.FirstOffsetMm;
            double spacingMm = rule.ChilledWaterSupportSpacingMm > 0 ? rule.ChilledWaterSupportSpacingMm : rule.SupportSpacingMm;
            double boundaryOffsetMm = rule.ChilledWaterBoundaryOffsetMm > 0 ? rule.ChilledWaterBoundaryOffsetMm : rule.BoundaryOffsetMm;

            var stationOffsets = new List<double>();
            if (firstOffsetMm >= overlapLengthMm)
            {
                stationOffsets.Add(overlapLengthMm * 0.5);
            }
            else
            {
                double curr = firstOffsetMm;
                while (curr <= (overlapLengthMm - firstOffsetMm + 0.1))
                {
                    stationOffsets.Add(curr);
                    curr += spacingMm;
                }

                if (rule.PlaceNearBothEnds && stationOffsets.Count > 0)
                {
                    double lastTarget = overlapLengthMm - firstOffsetMm;
                    double lastActual = stationOffsets.Last();
                    if (Math.Abs(lastActual - lastTarget) > 50.0 && lastTarget > lastActual)
                    {
                        stationOffsets.Add(lastTarget);
                    }
                }
            }

            foreach (double stationMm in stationOffsets)
            {
                double stationFeet = stationMm / 304.8;
                double longitudinalParam = overlapStart + stationFeet;


                double pipeToRodClearanceMm = rule.ChilledWaterPipeToRodClearanceMm > 0 ? rule.ChilledWaterPipeToRodClearanceMm : 10.0;
                double channelOverhangMm = rule.ChilledWaterChannelOverhangMm > 0 ? rule.ChilledWaterChannelOverhangMm : 20.0;
                double bottomClearanceMm = rule.ChilledWaterBottomClearanceMm;
                double ringClearanceMm = rule.ChilledWaterRingClearanceMm;
                double rodRadiusMm = 8.0; // ~16mm diameter (M12/M16 rod)

                double pipeToRodClearanceFeet = pipeToRodClearanceMm / 304.8;
                double channelOverhangFeet = channelOverhangMm / 304.8;
                double rodRadiusFeet = rodRadiusMm / 304.8;

                // Sort group pipes transversely from left to right along perpDir
                var sortedPipes = group.Pipes
                    .OrderBy(p => (p.StartPoint - refOrigin).DotProduct(perpDir))
                    .ToList();

                // For each pipe in the group, evaluate its 3D position at this station
                var pipe3DPoints = new List<XYZ>();
                var pipeBottomElevsMm = new List<double>();
                var pipeTransverseCoords = new List<double>();
                var pipeEffectiveRadiiFeet = new List<double>();
                var pipeDiametersMm = new List<double>();
                var ringInnerDiametersMm = new List<double>();
                var ringInnerRadiiMm = new List<double>();

                foreach (var pipe in sortedPipes)
                {
                    XYZ ptOnPipe = GetPointOnPipeAtStation(pipe, refOrigin, refDir, longitudinalParam, rule.FollowSlopedPipes);
                    pipe3DPoints.Add(ptOnPipe);

                    double pipeOdMm = pipe.DiameterMm;
                    double insulationMm = pipe.InsulationThicknessMm > 0 
                        ? pipe.InsulationThicknessMm 
                        : (rule.IncludeInsulation ? rule.ChilledWaterDefaultInsulationThicknessMm : 0.0);

                    // Calculation:
                    // 1. Outer diameter including insulation = Pipe OD + (Insulation * 2)
                    double outerDiaInclInsulationMm = pipeOdMm + (insulationMm * 2.0);
                    // 2. Required ring inner diameter = Outer diameter including insulation + (Ring clearance * 2)
                    double requiredRingInnerDiaMm = outerDiaInclInsulationMm + (ringClearanceMm * 2.0);
                    // 3. Required ring inner radius = Outer radius including insulation + Ring clearance
                    double requiredRingInnerRadiusMm = requiredRingInnerDiaMm / 2.0;

                    pipeDiametersMm.Add(outerDiaInclInsulationMm);
                    ringInnerDiametersMm.Add(requiredRingInnerDiaMm);
                    ringInnerRadiiMm.Add(requiredRingInnerRadiusMm);

                    double radiusFeet = requiredRingInnerRadiusMm / 304.8;
                    pipeEffectiveRadiiFeet.Add(radiusFeet);

                    // Elevation at bottom of pipe/insulation resting on channel top (+ optional bottom clearance)
                    double outerRadiusInclInsulationMm = outerDiaInclInsulationMm * 0.5;
                    double bottomZMm = (ptOnPipe.Z * 304.8) - outerRadiusInclInsulationMm - bottomClearanceMm;
                    pipeBottomElevsMm.Add(bottomZMm);

                    double tCoord = (ptOnPipe - refOrigin).DotProduct(perpDir);
                    pipeTransverseCoords.Add(tCoord);
                }

                // Lowest bottom elevation across all pipes at this station (where channel sits)
                double minBottomElevMm = pipeBottomElevsMm.Min();
                double minBottomElevFeet = minBottomElevMm / 304.8;

                // Transverse bounding of outer pipe+insulation boundaries
                double minPipesTFeet = double.MaxValue;
                double maxPipesTFeet = double.MinValue;

                for (int i = 0; i < sortedPipes.Count; i++)
                {
                    double t = pipeTransverseCoords[i];
                    double r = (pipeDiametersMm[i] * 0.5) / 304.8;
                    minPipesTFeet = Math.Min(minPipesTFeet, t - r);
                    maxPipesTFeet = Math.Max(maxPipesTFeet, t + r);
                }

                // Rod Centers: placed with exact pipe-to-rod clearance from outer pipe/insulation edge
                double rodLeftTFeet = minPipesTFeet - (pipeToRodClearanceFeet + rodRadiusFeet);
                double rodRightTFeet = maxPipesTFeet + (pipeToRodClearanceFeet + rodRadiusFeet);
                double rodCentersSpanFeet = rodRightTFeet - rodLeftTFeet;
                double rodCentersSpanMm = rodCentersSpanFeet * 304.8;

                // Channel Ends: extending past the rods by channelOverhang
                double channelLeftTFeet = rodLeftTFeet - channelOverhangFeet;
                double channelRightTFeet = rodRightTFeet + channelOverhangFeet;
                double totalChannelSpanFeet = channelRightTFeet - channelLeftTFeet;
                double totalChannelSpanMm = totalChannelSpanFeet * 304.8;

                // Center support on pipe group
                double centerTFeet = rule.CenterSupportOnPipeGroup ? (channelLeftTFeet + channelRightTFeet) * 0.5 : pipeTransverseCoords.Average();

                // Compute exact pipe-to-pipe spacings (between consecutive pipes)
                var pipeSpacingsMm = new List<double>();
                for (int i = 0; i < pipeTransverseCoords.Count - 1; i++)
                {
                    double p2pDistMm = Math.Abs(pipeTransverseCoords[i + 1] - pipeTransverseCoords[i]) * 304.8;
                    pipeSpacingsMm.Add(p2pDistMm);
                }


                // Compute exact offsets from left channel edge and from support center
                var pipeOffsetsFromLeftMm = new List<double>();
                var pipeOffsetsFromCenterMm = new List<double>();
                for (int i = 0; i < pipeTransverseCoords.Count; i++)
                {
                    double offsetFromLeftMm = (pipeTransverseCoords[i] - channelLeftTFeet) * 304.8;
                    double offsetFromCenterMm = (pipeTransverseCoords[i] - centerTFeet) * 304.8;
                    pipeOffsetsFromLeftMm.Add(offsetFromLeftMm);
                    pipeOffsetsFromCenterMm.Add(offsetFromCenterMm);
                }

                // Compute exact 3D group center point
                XYZ baseStationCenterlinePt = refOrigin + (refDir * longitudinalParam);
                XYZ groupCenter3D = baseStationCenterlinePt + (perpDir * centerTFeet);
                XYZ supportPlacementPos = new XYZ(groupCenter3D.X, groupCenter3D.Y, minBottomElevFeet);
                XYZ groupCenterlinePos = new XYZ(groupCenter3D.X, groupCenter3D.Y, pipe3DPoints.Average(p => p.Z));

                var candidate = new SupportCandidate
                {
                    SupportId = $"CWS-{candidateCounter++:D4}",
                    MepElementId = primaryPipe.ElementId,
                    MepCategory = MepCategory.Pipe,
                    Position = supportPlacementPos,
                    CenterlinePosition = groupCenterlinePos,
                    BottomOffsetMm = (groupCenterlinePos.Z * 304.8) - minBottomElevMm,
                    BottomBoundaryElevationMm = minBottomElevMm,
                    Direction = refDir,
                    UpDirection = XYZ.BasisZ,
                    MepDirection = refDir,
                    IsVertical = false,
                    EffectiveWidthMm = totalChannelSpanMm,
                    EffectiveHeightMm = sortedPipes.Max(p => p.DiameterMm + (2 * (p.InsulationThicknessMm > 0 ? p.InsulationThicknessMm : rule.ChilledWaterDefaultInsulationThicknessMm))),
                    EffectiveDiameterMm = pipeDiametersMm.Count > 0 ? pipeDiametersMm.Max() : 0.0,
                    DistanceFromStartMm = stationMm,
                    DistanceFromEndMm = overlapLengthMm - stationMm,
                    ElevationMm = minBottomElevMm,
                    ElevationFromLevelMm = minBottomElevMm - primaryPipe.LevelElevationMm,
                    LevelId = group.LevelId,
                    LevelName = group.LevelName,
                    RequiresSlab = rule.DetectStructuralFloor,
                    Status = SupportStatus.Clear,

                    // Chilled Water Group Specifics & Ring Clearances
                    IsChilledWaterGroup = true,
                    GroupId = group.GroupId,
                    GroupPipeCount = group.PipeCount,
                    GroupSpanMm = totalChannelSpanMm,
                    RodCentersSpanMm = rodCentersSpanMm,
                    PipeToRodClearanceMm = pipeToRodClearanceMm,
                    ChannelOverhangMm = channelOverhangMm,
                    RingClearanceMm = ringClearanceMm,
                    GroupCenterPosition = supportPlacementPos,
                    PipeSpacingDetails = group.SpacingSummary,
                    ContainedPipeIds = sortedPipes.Select(p => p.ElementId).ToList(),
                    PipeCenterPoints = pipe3DPoints,
                    PipeDiametersMm = pipeDiametersMm,
                    RingInnerDiametersMm = ringInnerDiametersMm,
                    RingInnerRadiiMm = ringInnerRadiiMm,
                    PipeSpacingsMm = pipeSpacingsMm,
                    PipeOffsetsFromLeftMm = pipeOffsetsFromLeftMm,
                    PipeOffsetsFromCenterMm = pipeOffsetsFromCenterMm,
                    LayerDetails = $"Group {group.GroupId}: {group.PipeCount} Pipes | Ring ID: {string.Join("/", ringInnerDiametersMm.Select(d => $"{d:F1}mm"))} | Beam: {totalChannelSpanMm:F0}mm"
                };


                candidates.Add(candidate);
            }


            return candidates;
        }


        private XYZ GetPointOnPipeAtStation(
            MepElementInfo pipe, 
            XYZ refOrigin, 
            XYZ refDir, 
            double longitudinalFeet, 
            bool followSlope)
        {
            if (pipe.CenterlineCurve != null)
            {
                try
                {
                    // Target station along direction
                    XYZ targetPoint = refOrigin + (refDir * longitudinalFeet);
                    IntersectionResult? proj = pipe.CenterlineCurve.Project(targetPoint);
                    if (proj != null)
                    {
                        return followSlope ? proj.XYZPoint : new XYZ(proj.XYZPoint.X, proj.XYZPoint.Y, pipe.StartPoint.Z);
                    }
                }
                catch { }
            }

            // Linear interpolation fallback along the pipe's own curve
            double pipeProjStart = (pipe.StartPoint - refOrigin).DotProduct(refDir);
            double pipeProjEnd = (pipe.EndPoint - refOrigin).DotProduct(refDir);
            double range = pipeProjEnd - pipeProjStart;

            double tNorm = Math.Abs(range) > 0.001 
                ? (longitudinalFeet - pipeProjStart) / range 
                : 0.5;
            tNorm = Math.Min(Math.Max(tNorm, 0.0), 1.0);

            XYZ interp = pipe.StartPoint + ((pipe.EndPoint - pipe.StartPoint) * tNorm);
            return followSlope ? interp : new XYZ(interp.X, interp.Y, pipe.StartPoint.Z);
        }
    }
}
