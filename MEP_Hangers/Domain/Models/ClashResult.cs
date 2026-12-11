using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;

namespace MEP_Hangers.Domain.Models
{
    public class ClashResult
    {
        public int SerialNumber { get; set; }
        public string SupportId { get; set; } = string.Empty;
        public ElementId MepElementId { get; set; } = ElementId.InvalidElementId;
        public MepCategory MepCategory { get; set; }
        public ElementId ClashElementId { get; set; } = ElementId.InvalidElementId;
        public string ClashWithCategory { get; set; } = string.Empty;
        public string ClashElementName { get; set; } = string.Empty;
        public ClashStatus ClashStatus { get; set; } = ClashStatus.Clear;
        public double ElevationMm { get; set; }
        public double DistanceMm { get; set; }
        public string Description { get; set; } = string.Empty;
    }
}
