using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;

namespace MEP_Hangers.Domain.Models
{
    public class CombineServiceItem
    {
        public ElementId ElementId { get; set; } = ElementId.InvalidElementId;
        public MepCategory Category { get; set; }
        public string CategoryName { get; set; } = string.Empty;
        public string TypeName { get; set; } = string.Empty;
        public string DimensionsText { get; set; } = string.Empty;
        public double MiddleElevationMm { get; set; }
        public double BottomElevationMm { get; set; }
        public double TopElevationMm { get; set; }
        public double InsulationThicknessMm { get; set; }
        public double LateralOffsetFromCenterMm { get; set; }
        public double LateralOffsetFromLeftMm { get; set; }
        public double ClearanceToNextMm { get; set; }
    }

    public class CombineServiceGroup
    {
        public string GroupId { get; set; } = string.Empty;
        public List<MepElementInfo> Elements { get; set; } = new();
        public List<ElementId> ElementIds { get; set; } = new();
        public XYZ Direction { get; set; } = XYZ.BasisX;
        public XYZ TransverseDirection { get; set; } = XYZ.BasisY;
        public XYZ UpDirection { get; set; } = XYZ.BasisZ;

        public double MinBottomElevationMm { get; set; }
        public double OriginalMinBottomElevationMm { get; set; }
        public double MaxTopElevationMm { get; set; }
        public double AverageElevationMm { get; set; }

        public double TotalLateralSpanMm { get; set; }
        public double FrameWidthMm { get; set; }
        public double RodCentersSpanMm { get; set; }
        public double OverlappingLengthMm { get; set; }

        public string ServiceCountSummary { get; set; } = string.Empty;
        public string SpacingSummary { get; set; } = string.Empty;
        public List<CombineServiceItem> ArrangedServices { get; set; } = new();

        public string LevelName { get; set; } = string.Empty;
        public ElementId LevelId { get; set; } = ElementId.InvalidElementId;
        public bool IsSloped { get; set; }
        public string Status { get; set; } = "Arranged";
    }
}
