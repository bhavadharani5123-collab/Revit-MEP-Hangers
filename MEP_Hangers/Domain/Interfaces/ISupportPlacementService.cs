using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Domain.Interfaces
{
    public class PlacementResult
    {
        public int TotalProcessed { get; set; }
        public int TotalCalculated { get; set; }
        public int TotalPlaced { get; set; }
        public int TotalSkipped { get; set; }
        public int TotalClashes { get; set; }
        public int TotalWarnings { get; set; }
        public int TotalNoSlab { get; set; }
        public List<string> Messages { get; set; } = new();
    }

    public interface ISupportPlacementService
    {
        PlacementResult PlaceSupports(Document doc, List<SupportCandidate> candidates, SupportRule rule);

        /// <summary>
        /// Places temporary DirectShape diagnostic markers in the model for each candidate:
        /// MEP centerline point, support insertion point, and MEP bottom boundary.
        /// Returns the ElementIds of all created marker shapes so they can be deleted later.
        /// </summary>
        List<ElementId> PlaceDiagnosticMarkers(Document doc, List<SupportCandidate> candidates, SupportRule rule);
    }
}
