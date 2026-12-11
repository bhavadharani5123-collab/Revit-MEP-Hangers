using Autodesk.Revit.DB;

namespace MEP_Hangers.Domain.Models
{
    public class ChilledWaterPipeGroup
    {
        public string GroupId { get; set; } = string.Empty;
        public string SystemName { get; set; } = "Chilled Water";
        public List<MepElementInfo> Pipes { get; set; } = new();
        public List<ElementId> PipeIds { get; set; } = new();
        public int PipeCount => Pipes.Count;
        public string PipeIdsDisplay => string.Join(", ", PipeIds.Select(id => id.GetIdValue().ToString()));

        // Group 3D geometry & orientation
        public XYZ Direction { get; set; } = XYZ.BasisX;
        public XYZ UpDirection { get; set; } = XYZ.BasisZ;
        public XYZ TransverseDirection { get; set; } = XYZ.BasisY;

        public double AverageElevationMm { get; set; }
        public double MinBottomElevationMm { get; set; }
        public double MaxTopElevationMm { get; set; }
        public double TransverseSpanMm { get; set; }
        public double TotalBoundingSpanMm { get; set; }
        public double TotalLengthMm { get; set; }

        public string SpacingSummary { get; set; } = string.Empty;
        public bool IsSloped { get; set; }
        public double SlopeAngleDeg { get; set; }
        public string LevelName { get; set; } = string.Empty;
        public ElementId LevelId { get; set; } = ElementId.InvalidElementId;

        public string Status { get; set; } = "Grouped";
        public string GroupDetails => $"{PipeCount} Pipes | Span: {TotalBoundingSpanMm:F0}mm | Elev: {AverageElevationMm:F0}mm | {SpacingSummary}";
    }
}
