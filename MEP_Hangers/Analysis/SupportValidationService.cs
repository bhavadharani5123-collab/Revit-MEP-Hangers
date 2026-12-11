using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Analysis
{
    public class SupportValidationService : ISupportValidationService
    {
        public SupportValidationResult ValidateCandidate(
            SupportCandidate candidate, 
            MepElementInfo mepElement, 
            SupportRule rule)
        {
            var result = new SupportValidationResult
            {
                SupportId = candidate.SupportId,
                MepElementId = candidate.MepElementId,
                IsValid = true
            };

            if (candidate == null)
            {
                result.IsValid = false;
                result.Errors.Add("Candidate support is null.");
                return result;
            }

            // Guard: never overwrite Invalid status set by StructuralFloorService
            // (e.g. no floor found above support). Placement will skip these.
            if (candidate.Status == SupportStatus.Invalid)
            {
                result.IsValid = false;
                result.Errors.Add("Candidate was flagged Invalid by floor detection (no valid floor found above support).");
                return result;
            }

            // 1. Position and Coordinate Validation
            if (double.IsNaN(candidate.Position.X) || double.IsNaN(candidate.Position.Y) || double.IsNaN(candidate.Position.Z) ||
                double.IsInfinity(candidate.Position.X) || double.IsInfinity(candidate.Position.Y) || double.IsInfinity(candidate.Position.Z))
            {
                result.IsValid = false;
                result.Errors.Add("Support placement position contains invalid coordinates (NaN or Infinity).");
            }

            // 2. Cross-sectional Dimension Validation
            bool hasValidDims = candidate.EffectiveDiameterMm > 0 || 
                               (candidate.EffectiveWidthMm > 0 && candidate.EffectiveHeightMm > 0);
            if (!hasValidDims)
            {
                result.IsValid = false;
                result.Errors.Add("Support effective dimensions are zero or unassigned.");
            }

            // 3. Direction and Alignment Validation
            if (candidate.Direction == null || candidate.Direction.IsZeroLength())
            {
                result.IsValid = false;
                result.Errors.Add("MEP run direction vector is invalid or zero-length.");
            }

            // 4. Structural Floor & Rod Length Validation
            if (rule.DetectStructuralFloor)
            {
                if (candidate.SlabId == ElementId.InvalidElementId)
                {
                    result.Warnings.Add("No structural floor/slab detected directly above support location.");
                    candidate.Status = SupportStatus.NoSlabFound;
                }
                else
                {
                    if (candidate.SlabBottomElevationMm > 0 && 
                        candidate.SlabBottomElevationMm <= candidate.BottomBoundaryElevationMm)
                    {
                        result.IsValid = false;
                        result.Errors.Add($"Structural slab bottom ({candidate.SlabBottomElevationMm:F0} mm) is at or below MEP bottom boundary ({candidate.BottomBoundaryElevationMm:F0} mm).");
                    }
                }
            }

            // Sync warnings into candidate
            foreach (var w in result.Warnings)
            {
                if (!candidate.Warnings.Contains(w))
                {
                    candidate.Warnings.Add(w);
                }
            }

            return result;
        }

        public List<SupportValidationResult> ValidateAllCandidates(
            List<SupportCandidate> candidates, 
            Dictionary<ElementId, MepElementInfo> mepElementsMap, 
            SupportRule rule)
        {
            var results = new List<SupportValidationResult>();

            foreach (var cand in candidates)
            {
                mepElementsMap.TryGetValue(cand.MepElementId, out var mep);
                var validation = ValidateCandidate(cand, mep!, rule);
                results.Add(validation);
            }

            return results;
        }
    }
}
