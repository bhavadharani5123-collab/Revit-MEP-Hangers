using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;

namespace MEP_Hangers.Domain.Models
{
    public class MepElementDiagnostic
    {
        public ElementId ElementId { get; set; } = ElementId.InvalidElementId;
        public string ElementIdDisplay => ElementId != null && ElementId != ElementId.InvalidElementId ? ElementId.GetIdValue().ToString() : "N/A";
        public MepCategory Category { get; set; }
        public string CategoryName { get; set; } = string.Empty;
        public string FamilyName { get; set; } = string.Empty;
        public string TypeName { get; set; } = string.Empty;
        public string DimensionsText { get; set; } = string.Empty;
        public XYZ StartPoint { get; set; } = XYZ.Zero;
        public XYZ EndPoint { get; set; } = XYZ.Zero;
        public string StartPointText => $"({StartPoint.X * 304.8:F0}, {StartPoint.Y * 304.8:F0}, {StartPoint.Z * 304.8:F0})";
        public string EndPointText => $"({EndPoint.X * 304.8:F0}, {EndPoint.Y * 304.8:F0}, {EndPoint.Z * 304.8:F0})";
        public double LengthMm { get; set; }
        public double Slope { get; set; }
        public string SlopeText => Math.Abs(Slope) < 0.0001 ? "0.0%" : $"{Slope * 100.0:F2}%";
        public string BoundaryDetectionStatus { get; set; } = "Valid";
        public bool IsSupported { get; set; } = true;
        public double InsulationThicknessMm { get; set; }
        public double ClearanceMm { get; set; }
        public int ProposedSupportsCount { get; set; }
        public string PlacementStatus { get; set; } = "Pending";
        public string FailureReason { get; set; } = string.Empty;
    }
}
