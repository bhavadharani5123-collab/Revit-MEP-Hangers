using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Domain.Interfaces
{
    public interface IMepGeometryService
    {
        /// <summary>
        /// Extracts complete 3D geometry from a Revit MEP element (LocationCurve, 3D start/end,
        /// tangents, cross-section orientation, width/height/diameter, insulation, and reference level).
        /// Uses actual Revit geometry as the single source of truth.
        /// </summary>
        MepGeometryData ExtractGeometry(Element element, SupportRule? rule = null);

        /// <summary>
        /// Evaluates exact 3D geometry at a specific station along a curve.
        /// Computes exact 3D centerline point, local cross-section orientation (tangent, transverse, up),
        /// and exact 3D bottom/top/left/right boundary points with insulation and clearance in world coordinates.
        /// </summary>
        MepStationGeometry EvaluateStation(
            Curve curve,
            double normalizedParam,
            double widthMm,
            double heightMm,
            double diameterMm,
            double insulationMm,
            double clearanceMm,
            XYZ? upDir = null,
            XYZ? transverseDir = null,
            double hostLevelElevationFeet = 0.0);

        /// <summary>
        /// Extracts the actual 3D centerline curve from an MEP element.
        /// </summary>
        bool TryExtractCenterlineCurve(Element element, out Curve? curve, out string errorMessage);

        /// <summary>
        /// Evaluates a 3D point along the curve at a normalized parameter [0..1].
        /// </summary>
        XYZ EvaluatePointAtNormalizedParam(Curve curve, double normalizedParam);

        /// <summary>
        /// Evaluates a 3D point along the curve at a specific distance along the curve.
        /// </summary>
        XYZ EvaluatePointAtDistance(Curve curve, double distanceMm, double totalLengthMm);

        /// <summary>
        /// Computes the normalized unit vector for the MEP run direction.
        /// </summary>
        XYZ CalculateRunDirection(Curve curve);

        /// <summary>
        /// Computes the perpendicular Up direction vector for the MEP run (height axis, pointing towards ceiling/slab).
        /// </summary>
        XYZ CalculateUpDirection(XYZ direction);

        /// <summary>
        /// Computes the transverse lateral direction vector for the MEP run (width axis across cross-section).
        /// </summary>
        XYZ CalculateTransverseDirection(XYZ direction);

        /// <summary>
        /// Computes slope ratio (rise / run) between start and end points.
        /// </summary>
        double CalculateSlope(XYZ startPoint, XYZ endPoint, double lengthFeet);

        /// <summary>
        /// Computes dynamic local elevation along a sloped curve at station distance.
        /// </summary>
        double GetLocalElevationMm(double startElevationMm, double endElevationMm, double normalizedParam);
    }
}

