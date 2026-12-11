using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;

namespace MEP_Hangers.Domain.Models
{
    /// <summary>
    /// Complete, accurate 3D geometry data extracted directly from Revit MEP elements.
    /// Uses actual Revit geometry as the single source of truth.
    /// </summary>
    public class MepGeometryData
    {
        public ElementId ElementId { get; set; } = ElementId.InvalidElementId;
        public LocationCurve? LocationCurve { get; set; }
        public Curve? Curve { get; set; }

        public XYZ StartPoint { get; set; } = XYZ.Zero;
        public XYZ EndPoint { get; set; } = XYZ.Zero;
        public double LengthFeet { get; set; }
        public double LengthMm { get; set; }

        /// <summary>Unit tangent vector along the centerline (from start to end).</summary>
        public XYZ TangentDirection { get; set; } = XYZ.BasisX;

        /// <summary>Unit transverse vector across the cross-section width (lateral).</summary>
        public XYZ TransverseDirection { get; set; } = XYZ.BasisY;

        /// <summary>Unit vertical/up vector across the cross-section height (pointing towards ceiling/slab).</summary>
        public XYZ UpDirection { get; set; } = XYZ.BasisZ;

        public bool IsSloped { get; set; }
        public double SlopeRatio { get; set; }
        public double SlopeDegrees { get; set; }
        public bool IsVertical { get; set; }

        public double WidthFeet { get; set; }
        public double WidthMm { get; set; }
        public double HeightFeet { get; set; }
        public double HeightMm { get; set; }
        public double DiameterFeet { get; set; }
        public double DiameterMm { get; set; }
        public DuctShape Shape { get; set; } = DuctShape.Unknown;

        public double InsulationThicknessFeet { get; set; }
        public double InsulationThicknessMm { get; set; }
        public bool HasInsulation => InsulationThicknessMm > 0;

        public ElementId LevelId { get; set; } = ElementId.InvalidElementId;
        public string LevelName { get; set; } = string.Empty;
        public double LevelElevationFeet { get; set; }
        public double LevelElevationMm { get; set; }

        public bool IsValid { get; set; } = true;
        public string ErrorMessage { get; set; } = string.Empty;
    }

    /// <summary>
    /// Exact 3D geometric state of an MEP element at a specific station along its centerline.
    /// </summary>
    public class MepStationGeometry
    {
        public double NormalizedParam { get; set; }
        public double DistanceAlongCurveMm { get; set; }

        /// <summary>Exact 3D point on the centerline in Revit world coordinates (feet).</summary>
        public XYZ CenterlinePoint { get; set; } = XYZ.Zero;

        public XYZ Tangent { get; set; } = XYZ.BasisX;
        public XYZ TransverseDirection { get; set; } = XYZ.BasisY;
        public XYZ UpDirection { get; set; } = XYZ.BasisZ;

        /// <summary>Exact 3D point on the bottom boundary (including insulation and clearance) in world coordinates (feet).</summary>
        public XYZ BottomPoint { get; set; } = XYZ.Zero;

        /// <summary>Exact 3D point on the top boundary in world coordinates (feet).</summary>
        public XYZ TopPoint { get; set; } = XYZ.Zero;

        /// <summary>Exact 3D point on the left boundary in world coordinates (feet).</summary>
        public XYZ LeftPoint { get; set; } = XYZ.Zero;

        /// <summary>Exact 3D point on the right boundary in world coordinates (feet).</summary>
        public XYZ RightPoint { get; set; } = XYZ.Zero;

        /// <summary>Bottom point world elevation in mm.</summary>
        public double ElevationMm => BottomPoint.Z * 304.8;

        /// <summary>Centerline world elevation in mm.</summary>
        public double CenterlineElevationMm => CenterlinePoint.Z * 304.8;

        /// <summary>Bottom point elevation relative to the host level in mm.</summary>
        public double ElevationFromLevelMm { get; set; }
    }
}
