using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Domain.Interfaces
{
    public interface ISupportValidationService
    {
        /// <summary>
        /// Validates dimensions, elevations, alignment, and spacing for a proposed support candidate.
        /// </summary>
        SupportValidationResult ValidateCandidate(
            SupportCandidate candidate, 
            MepElementInfo mepElement, 
            SupportRule rule);

        /// <summary>
        /// Validates an entire list of support candidates against rules and constraints.
        /// </summary>
        List<SupportValidationResult> ValidateAllCandidates(
            List<SupportCandidate> candidates, 
            Dictionary<ElementId, MepElementInfo> mepElementsMap, 
            SupportRule rule);
    }
}
