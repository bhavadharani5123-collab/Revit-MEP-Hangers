using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Analysis
{
    public class SpacingEngine : ISpacingEngine
    {
        private readonly IMepGeometryService _geometryService;
        private readonly IMepBoundaryService _boundaryService;

        public SpacingEngine(IMepGeometryService? geometryService = null, IMepBoundaryService? boundaryService = null)
        {
            _geometryService = geometryService ?? new MepGeometryService();
            _boundaryService = boundaryService ?? new MepBoundaryService();
        }

        public List<SupportCandidate> CalculateSupportPositions(MepElementInfo mepElement, SupportRule rule)
        {
            var candidates = new List<SupportCandidate>();
            if (mepElement == null || mepElement.CenterlineCurve == null || mepElement.LengthMm <= 0) 
                return candidates;

            // Reject unsupported elements / invalid geometry boundaries
            if (!mepElement.IsBoundaryValid || !mepElement.IsSupported)
            {
                return candidates;
            }

            double curveLengthMm = mepElement.LengthMm;
            double firstOffsetMm = rule.FirstOffsetMm;
            double lastOffsetMm = rule.LastOffsetMm; // Default is 0.0 per requirements
            double spacingMm = rule.SupportSpacingMm > 0 ? rule.SupportSpacingMm : 1200.0;
            double fittingShiftMm = rule.FittingAvoidanceOffsetMm >= 30.0 ? rule.FittingAvoidanceOffsetMm : 50.0;

            if (firstOffsetMm + lastOffsetMm >= curveLengthMm)
            {
                // Element is shorter than combined offsets: place single candidate at midpoint
                double midDist = curveLengthMm / 2.0;
                var cand = CreateCandidate(mepElement, rule, 1, midDist, curveLengthMm);
                if (cand != null) candidates.Add(cand);
                return candidates;
            }

            var distances = new List<double>();
            
            // 1. Initial starting distance (adjust if start is connected to a fitting)
            double currentDist = firstOffsetMm;
            if (mepElement.HasStartFitting && currentDist < (mepElement.StartFittingBufferMm + fittingShiftMm))
            {
                // Move 30 to 60 mm past the fitting boundary as enrolled by user
                currentDist = mepElement.StartFittingBufferMm + fittingShiftMm;
            }

            // End fitting exclusion zone
            double endFittingZoneStart = mepElement.HasEndFitting 
                ? (curveLengthMm - mepElement.EndFittingBufferMm) 
                : curveLengthMm;

            // 2. Iterate stations and adjust when landing in/near fittings, then continue default distance
            while (currentDist <= (curveLengthMm - lastOffsetMm + 0.1))
            {
                // Check if currentDist lands inside the end fitting zone
                if (mepElement.HasEndFitting && currentDist >= endFittingZoneStart)
                {
                    // Move 30 to 60 mm away from fitting onto the clean pipe/duct/tray
                    double adjustedDist = endFittingZoneStart - fittingShiftMm;
                    if (adjustedDist > (distances.Count > 0 ? distances.Last() + 100.0 : 0.0))
                    {
                        distances.Add(adjustedDist);
                    }
                    break;
                }

                distances.Add(currentDist);
                // Continue default distance as enrolled in user interface
                currentDist += spacingMm;
            }

            // 3. Ensure last support placement if PlaceNearBothEnds is active and lastOffset is specified
            if (rule.PlaceNearBothEnds && distances.Count > 0 && lastOffsetMm > 0)
            {
                double targetLast = curveLengthMm - lastOffsetMm;
                double actualLast = distances.Last();

                if (Math.Abs(actualLast - targetLast) > 50.0 && targetLast > actualLast)
                {
                    if (!mepElement.HasEndFitting || targetLast < (endFittingZoneStart - fittingShiftMm))
                    {
                        distances.Add(targetLast);
                    }
                }
            }

            int index = 1;
            foreach (double dist in distances)
            {
                var cand = CreateCandidate(mepElement, rule, index++, dist, curveLengthMm);
                if (cand != null) candidates.Add(cand);
            }

            return candidates;
        }

        private SupportCandidate? CreateCandidate(MepElementInfo mepElement, SupportRule rule, int index, double distFromStartMm, double totalLengthMm)
        {
            double normalizedParam = Math.Min(Math.Max(distFromStartMm / totalLengthMm, 0.0), 1.0);

            // 1. Evaluate centerline position along curve via MepGeometryService
            XYZ stationPoint = _geometryService.EvaluatePointAtNormalizedParam(mepElement.CenterlineCurve, normalizedParam);

            // 2. Calculate local boundary, clearance, and bottom elevation via MepBoundaryService
            var boundaryResult = _boundaryService.CalculateLocalBoundary(mepElement, stationPoint, normalizedParam, rule);
            if (!boundaryResult.Success)
            {
                return null;
            }

            double distFromEndMm = totalLengthMm - distFromStartMm;

            double rodClearanceMm = rule.SideClearanceMm > 0 ? rule.SideClearanceMm : 10.0;
            double overhangMm = rule.ChannelOverhangMm > 0 ? rule.ChannelOverhangMm : 20.0;

            double serviceWidthMm = mepElement.Category switch
            {
                MepCategory.CableTray => mepElement.WidthMm,
                MepCategory.Duct => mepElement.Shape == DuctShape.Round
                    ? mepElement.DiameterMm + (2 * mepElement.InsulationThicknessMm)
                    : mepElement.WidthMm + (2 * mepElement.InsulationThicknessMm),
                MepCategory.Pipe => mepElement.DiameterMm + (2 * mepElement.InsulationThicknessMm),
                _ => mepElement.WidthMm > 0 ? mepElement.WidthMm : (mepElement.DiameterMm > 0 ? mepElement.DiameterMm : boundaryResult.EffectiveWidthMm)
            };

            double rodCentersSpanMm = serviceWidthMm + (2.0 * rodClearanceMm);
            double totalChannelSpanMm = rodCentersSpanMm + (2.0 * overhangMm);

            return new SupportCandidate
            {
                SupportId = $"SUP-{index:D4}",
                MepElementId = mepElement.ElementId,
                MepCategory = mepElement.Category,

                // Support placement point at the bottom boundary (with clearance, following slope)
                Position = boundaryResult.BottomPlacementPoint,
                CenterlinePosition = boundaryResult.CenterlinePoint,
                BottomOffsetMm = boundaryResult.BottomOffsetMm,
                BottomBoundaryElevationMm = boundaryResult.BottomBoundaryElevationMm,

                Direction = mepElement.Direction,
                UpDirection = mepElement.UpDirection,
                MepDirection = mepElement.Direction,
                IsVertical = mepElement.IsVertical,

                // Effective boundary dimensions derived from actual MEP geometry + insulation + clearance
                EffectiveWidthMm = totalChannelSpanMm,
                EffectiveHeightMm = boundaryResult.EffectiveHeightMm,
                EffectiveDiameterMm = boundaryResult.EffectiveDiameterMm,
                GroupSpanMm = totalChannelSpanMm,
                RodCentersSpanMm = rodCentersSpanMm,
                PipeToRodClearanceMm = rodClearanceMm,
                ChannelOverhangMm = overhangMm,

                DistanceFromStartMm = distFromStartMm,
                DistanceFromEndMm = distFromEndMm,
                ElevationMm = boundaryResult.BottomBoundaryElevationMm,
                ElevationFromLevelMm = boundaryResult.BottomBoundaryElevationMm - mepElement.LevelElevationMm,
                LevelId = mepElement.LevelId,
                LevelName = mepElement.LevelName,
                RequiresSlab = rule.DetectStructuralFloor,
                Status = SupportStatus.Clear
            };
        }
    }
}
