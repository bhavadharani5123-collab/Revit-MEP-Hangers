using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Domain.Interfaces
{
    public interface IMepBoundaryService
    {
        /// <summary>
        /// Calculates the actual local cross-sectional boundary at a proposed support location.
        /// Uses actual centerline, dimensions, insulation, clearance, and dynamic local elevation.
        /// Never guesses or relies on BoundingBoxXYZ for final dimensions or elevations.
        /// </summary>
        MepBoundaryResult CalculateLocalBoundary(
            MepElementInfo mepElement, 
            XYZ stationCenterlinePt, 
            double normalizedParam, 
            SupportRule rule);

        /// <summary>
        /// Inspects the element geometry, fittings, and transitions to ensure a reliable
        /// local cross-section can be evaluated. If it cannot, reports as unsupported.
        /// </summary>
        bool InspectElementGeometryAndFittings(
            Element element, 
            MepElementInfo mepElement, 
            out string unsupportedReason);
    }
}
