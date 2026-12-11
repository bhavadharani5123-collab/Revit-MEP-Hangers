using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Domain.Interfaces
{
    public class FloorDetectionResult
    {
        public ElementId FloorElementId { get; set; } = ElementId.InvalidElementId;
        public string FloorName { get; set; } = string.Empty;
        public string LevelName { get; set; } = string.Empty;
        public double BottomElevationFt { get; set; }
        public double TopElevationFt { get; set; }
        public bool IsRayHit { get; set; }
    }

    public interface IStructuralFloorService
    {
        void DetectFloorAndCalculateRod(Document doc, SupportCandidate candidate, SupportRule rule);
        FloorDetectionResult? DetectFloorAtPoint(Document doc, XYZ worldPoint);
    }
}
