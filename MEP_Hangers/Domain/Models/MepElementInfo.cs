using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;

namespace MEP_Hangers.Domain.Models
{
    public class MepElementInfo
    {
        public ElementId ElementId { get; set; } = ElementId.InvalidElementId;
        public MepCategory Category { get; set; }
        public string CategoryName { get; set; } = string.Empty;
        public string FamilyName { get; set; } = string.Empty;
        public string TypeName { get; set; } = string.Empty;
        public string SystemName { get; set; } = string.Empty;
        public ElementId LevelId { get; set; } = ElementId.InvalidElementId;
        public string LevelName { get; set; } = string.Empty;
        public double LevelElevationMm { get; set; }  // Absolute elevation of the associated level (feet * 304.8)
        
        // Element elevations as shown in Revit Properties Palette (relative to Reference Level)
        public double MiddleElevationMm { get; set; }
        public double BottomElevationMm { get; set; }
        public double TopElevationMm { get; set; }

        // Absolute / World elevations (from Revit Project Base Point / World Z=0)
        public double WorldMiddleElevationMm => (StartPoint != null && EndPoint != null && !StartPoint.IsZeroLength() && !EndPoint.IsZeroLength())
            ? (StartPoint.Z + EndPoint.Z) * 0.5 * 304.8
            : LevelElevationMm + MiddleElevationMm;
        public double WorldBottomElevationMm => WorldMiddleElevationMm - ((HeightMm > 0 ? HeightMm : DiameterMm) / 2.0) - InsulationThicknessMm;
        public double WorldTopElevationMm => WorldMiddleElevationMm + ((HeightMm > 0 ? HeightMm : DiameterMm) / 2.0) + InsulationThicknessMm;
        
        public double LengthMm { get; set; }
        public double LengthFeet { get; set; }
        
        public XYZ StartPoint { get; set; } = XYZ.Zero;
        public XYZ EndPoint { get; set; } = XYZ.Zero;
        public XYZ Direction { get; set; } = XYZ.BasisX;
        public XYZ TransverseDirection { get; set; } = XYZ.BasisY;
        public XYZ UpDirection { get; set; } = XYZ.BasisZ;
        
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public double DiameterMm { get; set; }
        public DuctShape Shape { get; set; } = DuctShape.Unknown;
        
        public double InsulationThicknessMm { get; set; }
        public bool HasInsulation => InsulationThicknessMm > 0;
        
        public double EffectiveWidthMm { get; set; }
        public double EffectiveHeightMm { get; set; }
        public double EffectiveDiameterMm { get; set; }
        
        public bool IsSloped { get; set; }
        public double Slope { get; set; }
        public double SlopeDegrees { get; set; }
        public bool IsVertical { get; set; }
        public Curve CenterlineCurve { get; set; } = null!;
        public MepGeometryData? GeometryData { get; set; }

        // Boundary detection status & unsupported diagnostics
        public bool IsBoundaryValid { get; set; } = true;
        public string BoundaryStatus { get; set; } = "Valid";
        public string UnsupportedReason { get; set; } = string.Empty;
        public bool IsSupported => IsBoundaryValid && string.IsNullOrEmpty(UnsupportedReason);
        public string FittingsDetails { get; set; } = string.Empty;

        // Connected fittings for hanger avoidance (30-60mm shift)
        public bool HasStartFitting { get; set; }
        public bool HasEndFitting { get; set; }
        public double StartFittingBufferMm { get; set; }
        public double EndFittingBufferMm { get; set; }
        public List<ElementId> ConnectedFittingIds { get; set; } = new();
    }
}
