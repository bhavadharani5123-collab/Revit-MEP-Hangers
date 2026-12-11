using Autodesk.Revit.DB;

namespace MEP_Hangers.Domain.Models
{
    public class MepBoundaryResult
    {
        public bool Success { get; set; }
        public string FailureReason { get; set; } = string.Empty;
        public XYZ CenterlinePoint { get; set; } = XYZ.Zero;
        public XYZ BottomPlacementPoint { get; set; } = XYZ.Zero;
        public double BottomOffsetMm { get; set; }
        public double LocalCenterlineElevationMm { get; set; }
        public double BottomBoundaryElevationMm { get; set; }
        public double EffectiveWidthMm { get; set; }
        public double EffectiveHeightMm { get; set; }
        public double EffectiveDiameterMm { get; set; }
        public double InsulationThicknessMm { get; set; }
        public double ClearanceMm { get; set; }
    }
}
