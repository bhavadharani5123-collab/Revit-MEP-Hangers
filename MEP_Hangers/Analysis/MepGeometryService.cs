using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Electrical;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;
using DuctShape = MEP_Hangers.Domain.Enums.DuctShape;

namespace MEP_Hangers.Analysis
{
    /// <summary>
    /// Accurate MEP Geometry Service.
    /// Extracts exact 3D LocationCurve, 3D coordinates, local tangent, cross-section orientation,
    /// dimensions, insulation, and host level directly from Revit geometry as the source of truth.
    /// </summary>
    public class MepGeometryService : IMepGeometryService
    {
        public MepGeometryData ExtractGeometry(Element element, SupportRule? rule = null)
        {
            var data = new MepGeometryData
            {
                ElementId = element?.Id ?? ElementId.InvalidElementId
            };

            if (element == null)
            {
                data.IsValid = false;
                data.ErrorMessage = "Element is null.";
                return data;
            }

            var doc = element.Document;

            // 1. Extract LocationCurve & 3D Centerline Geometry
            if (!TryExtractCenterlineCurve(element, out var curve, out var curveErr) || curve == null)
            {
                data.IsValid = false;
                data.ErrorMessage = curveErr;
                return data;
            }

            data.LocationCurve = element.Location as LocationCurve;
            data.Curve = curve;
            data.StartPoint = curve.GetEndPoint(0);
            data.EndPoint = curve.GetEndPoint(1);
            data.LengthFeet = curve.Length;
            data.LengthMm = curve.Length * 304.8;

            // 2. Tangent & Slope Analysis
            XYZ delta = data.EndPoint - data.StartPoint;
            data.TangentDirection = delta.IsZeroLength() ? XYZ.BasisX : delta.Normalize();

            if (Math.Abs(data.TangentDirection.Z) > 0.99)
            {
                data.IsVertical = true;
                data.IsSloped = false;
                data.SlopeRatio = double.PositiveInfinity;
                data.SlopeDegrees = data.TangentDirection.Z > 0 ? 90.0 : -90.0;
            }
            else
            {
                data.IsVertical = false;
                double horizDist = Math.Sqrt(Math.Pow(delta.X, 2) + Math.Pow(delta.Y, 2));
                data.SlopeRatio = horizDist > 1e-6 ? delta.Z / horizDist : 0.0;
                data.SlopeDegrees = Math.Asin(Math.Min(1.0, Math.Max(-1.0, data.TangentDirection.Z))) * (180.0 / Math.PI);
                data.IsSloped = Math.Abs(data.SlopeRatio) > 0.001;
            }

            // 3. Local Cross-Section Orientation (Transverse & Up)
            // Transverse vector is strictly perpendicular in horizontal plan:
            // For run along X (1, 0, 0) -> Transverse runs along Y (0, 1, 0)
            // For run along Y (0, 1, 0) -> Transverse runs along X (-1, 0, 0)
            // UpDirection points strictly upward towards the ceiling/structural slab (+Z)
            data.TransverseDirection = CalculateTransverseDirection(data.TangentDirection);
            data.UpDirection = CalculateUpDirection(data.TangentDirection);

            // 4. Physical Dimensions (Width, Height, Diameter) from Revit Geometry & Parameters
            ReadElementDimensions(element, data);

            // 5. Insulation Thickness from actual Revit Insulation
            ReadInsulationThickness(doc, element, data);

            // 6. Host & Reference Level Information
            ResolveHostLevel(doc, element, data);

            data.IsValid = true;
            return data;
        }

        public MepStationGeometry EvaluateStation(
            Curve curve,
            double normalizedParam,
            double widthMm,
            double heightMm,
            double diameterMm,
            double insulationMm,
            double clearanceMm,
            XYZ? upDir = null,
            XYZ? transverseDir = null,
            double hostLevelElevationFeet = 0.0)
        {
            var station = new MepStationGeometry();
            if (curve == null) return station;

            double clamped = Math.Min(Math.Max(normalizedParam, 0.0), 1.0);
            station.NormalizedParam = clamped;
            station.DistanceAlongCurveMm = clamped * curve.Length * 304.8;

            // 1. Centerline 3D point in world coordinates
            station.CenterlinePoint = EvaluatePointAtNormalizedParam(curve, clamped);

            // 2. Tangent vector at station
            try
            {
                Transform deriv = curve.ComputeDerivatives(clamped, true);
                station.Tangent = deriv.BasisX.IsZeroLength() ? XYZ.BasisX : deriv.BasisX.Normalize();
            }
            catch
            {
                station.Tangent = CalculateRunDirection(curve);
            }

            // 3. Cross-section vectors
            XYZ up = (upDir != null && !upDir.IsZeroLength()) ? upDir.Normalize() : CalculateUpDirection(station.Tangent);
            XYZ transverse = (transverseDir != null && !transverseDir.IsZeroLength()) ? transverseDir.Normalize() : CalculateTransverseDirection(station.Tangent);

            station.UpDirection = up;
            station.TransverseDirection = transverse;

            // 4. Half dimensions in feet
            double halfWidthFt;
            double halfHeightFt;

            if (diameterMm > 0)
            {
                double rMm = (diameterMm / 2.0) + insulationMm + clearanceMm;
                halfWidthFt = rMm / 304.8;
                halfHeightFt = halfWidthFt;
            }
            else
            {
                double wMm = (widthMm / 2.0) + insulationMm + clearanceMm;
                double hMm = (heightMm / 2.0) + insulationMm + clearanceMm;
                halfWidthFt = wMm / 304.8;
                halfHeightFt = hMm / 304.8;
            }

            // 5. Exact 3D Boundary Points in world coordinates
            station.BottomPoint = station.CenterlinePoint - (up * halfHeightFt);
            station.TopPoint = station.CenterlinePoint + (up * halfHeightFt);
            station.LeftPoint = station.CenterlinePoint - (transverse * halfWidthFt);
            station.RightPoint = station.CenterlinePoint + (transverse * halfWidthFt);

            station.ElevationFromLevelMm = (station.BottomPoint.Z - hostLevelElevationFeet) * 304.8;

            return station;
        }

        public bool TryExtractCenterlineCurve(Element element, out Curve? curve, out string errorMessage)
        {
            curve = null;
            errorMessage = string.Empty;

            if (element == null)
            {
                errorMessage = "Element is null.";
                return false;
            }

            if (element.Location is LocationCurve locCurve && locCurve.Curve != null)
            {
                curve = locCurve.Curve;
                if (curve.Length <= 1e-5)
                {
                    errorMessage = $"Element ID {element.Id} has zero-length LocationCurve.";
                    curve = null;
                    return false;
                }
                return true;
            }

            errorMessage = $"Element ID {element.Id} does not possess a valid LocationCurve.";
            return false;
        }

        public XYZ EvaluatePointAtNormalizedParam(Curve curve, double normalizedParam)
        {
            if (curve == null) return XYZ.Zero;

            double clamped = Math.Min(Math.Max(normalizedParam, 0.0), 1.0);
            try
            {
                return curve.Evaluate(clamped, true);
            }
            catch
            {
                double p0 = curve.GetEndParameter(0);
                double p1 = curve.GetEndParameter(1);
                double rawParam = p0 + (clamped * (p1 - p0));
                return curve.Evaluate(rawParam, false);
            }
        }

        public XYZ EvaluatePointAtDistance(Curve curve, double distanceMm, double totalLengthMm)
        {
            if (curve == null) return XYZ.Zero;
            if (totalLengthMm <= 0) return curve.GetEndPoint(0);

            double normalized = distanceMm / totalLengthMm;
            return EvaluatePointAtNormalizedParam(curve, normalized);
        }

        public XYZ CalculateRunDirection(Curve curve)
        {
            if (curve == null) return XYZ.BasisX;

            XYZ start = curve.GetEndPoint(0);
            XYZ end = curve.GetEndPoint(1);
            XYZ delta = end - start;

            return delta.IsZeroLength() ? XYZ.BasisX : delta.Normalize();
        }

        public XYZ CalculateTransverseDirection(XYZ direction)
        {
            if (direction == null || direction.IsZeroLength()) return XYZ.BasisY;

            // For near-vertical elements (Z-aligned risers)
            if (Math.Abs(direction.Z) > 0.99)
            {
                return XYZ.BasisX;
            }

            // Normal in horizontal plane perpendicular to direction
            XYZ alongHoriz = new XYZ(direction.X, direction.Y, 0.0);
            if (alongHoriz.IsZeroLength()) alongHoriz = XYZ.BasisX;
            alongHoriz = alongHoriz.Normalize();

            // Right-hand perpendicular: (-Y, X, 0)
            return new XYZ(-alongHoriz.Y, alongHoriz.X, 0.0).Normalize();
        }

        public XYZ CalculateUpDirection(XYZ direction)
        {
            if (direction == null || direction.IsZeroLength()) return XYZ.BasisZ;

            // For near-vertical elements (risers)
            if (Math.Abs(direction.Z) > 0.99)
            {
                return XYZ.BasisY;
            }

            XYZ transverse = CalculateTransverseDirection(direction);
            XYZ up = transverse.CrossProduct(direction).Normalize();

            // Ensure up vector always points towards the ceiling/slab (+Z)
            if (up.Z < 0.0)
            {
                up = -up;
            }

            return up.IsZeroLength() ? XYZ.BasisZ : up;
        }

        public double CalculateSlope(XYZ startPoint, XYZ endPoint, double lengthFeet)
        {
            if (lengthFeet <= 0 || startPoint == null || endPoint == null) return 0.0;
            double horizDist = Math.Sqrt(Math.Pow(endPoint.X - startPoint.X, 2) + Math.Pow(endPoint.Y - startPoint.Y, 2));
            return horizDist > 1e-6 ? (endPoint.Z - startPoint.Z) / horizDist : 0.0;
        }

        public double GetLocalElevationMm(double startElevationMm, double endElevationMm, double normalizedParam)
        {
            double clamped = Math.Min(Math.Max(normalizedParam, 0.0), 1.0);
            return startElevationMm + (clamped * (endElevationMm - startElevationMm));
        }

        // ── Helper Extraction Methods ─────────────────────────────────────────

        private static void ReadElementDimensions(Element element, MepGeometryData data)
        {
            if (element is Pipe pipe)
            {
                double dFt = GetDoubleParam(pipe, BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)
                          ?? GetDoubleParam(pipe, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)
                          ?? pipe.Diameter;

                if (dFt <= 0) dFt = GetDoubleParamByName(pipe, "Diameter", "Outer Diameter", "Size") ?? 0.0;

                data.DiameterFeet = dFt;
                data.DiameterMm = dFt * 304.8;
                data.WidthFeet = dFt;
                data.WidthMm = data.DiameterMm;
                data.HeightFeet = dFt;
                data.HeightMm = data.DiameterMm;
                data.Shape = DuctShape.Round;
            }
            else if (element is CableTray tray)
            {
                double wFt = GetDoubleParam(tray, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM) ?? tray.Width;
                double hFt = GetDoubleParam(tray, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM) ?? tray.Height;

                if (wFt <= 0) wFt = GetDoubleParamByName(tray, "Width", "Tray Width") ?? 0.0;
                if (hFt <= 0) hFt = GetDoubleParamByName(tray, "Height", "Tray Height") ?? 0.0;

                data.WidthFeet = wFt;
                data.WidthMm = wFt * 304.8;
                data.HeightFeet = hFt;
                data.HeightMm = hFt * 304.8;
                data.Shape = DuctShape.Rectangular;
            }
            else if (element is Duct duct)
            {
                DuctShape shape = DuctShape.Rectangular;

                // 1. Try connector shape
                if (duct.ConnectorManager != null)
                {
                    foreach (Connector conn in duct.ConnectorManager.Connectors)
                    {
                        if (conn.Shape == ConnectorProfileType.Round)
                        {
                            shape = DuctShape.Round;
                            break;
                        }
                        else if (conn.Shape == ConnectorProfileType.Oval)
                        {
                            shape = DuctShape.Oval;
                            break;
                        }
                        else if (conn.Shape == ConnectorProfileType.Rectangular)
                        {
                            shape = DuctShape.Rectangular;
                            break;
                        }
                    }
                }

                // 2. Fallback: check parameters
                if (shape == DuctShape.Rectangular)
                {
                    var diamParam = duct.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
                    if (diamParam != null && diamParam.HasValue && diamParam.AsDouble() > 0)
                    {
                        shape = DuctShape.Round;
                    }
                }

                data.Shape = shape;

                if (shape == DuctShape.Round)
                {
                    double dFt = GetDoubleParam(duct, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM) ?? 0.0;
                    if (dFt <= 0)
                    {
                        try { dFt = duct.Diameter; } catch { }
                    }
                    if (dFt <= 0) dFt = GetDoubleParamByName(duct, "Diameter") ?? 0.0;

                    data.DiameterFeet = dFt;
                    data.DiameterMm = dFt * 304.8;
                    data.WidthFeet = dFt;
                    data.WidthMm = data.DiameterMm;
                    data.HeightFeet = dFt;
                    data.HeightMm = data.DiameterMm;
                }
                else
                {
                    double wFt = GetDoubleParam(duct, BuiltInParameter.RBS_CURVE_WIDTH_PARAM) ?? 0.0;
                    if (wFt <= 0)
                    {
                        try { wFt = duct.Width; } catch { }
                    }
                    if (wFt <= 0) wFt = GetDoubleParamByName(duct, "Width") ?? 0.0;

                    double hFt = GetDoubleParam(duct, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) ?? 0.0;
                    if (hFt <= 0)
                    {
                        try { hFt = duct.Height; } catch { }
                    }
                    if (hFt <= 0) hFt = GetDoubleParamByName(duct, "Height") ?? 0.0;

                    data.WidthFeet = wFt;
                    data.WidthMm = wFt * 304.8;
                    data.HeightFeet = hFt;
                    data.HeightMm = hFt * 304.8;
                }
            }
            else
            {
                // Generic fallback for MEP fittings / accessories
                double wFt = GetDoubleParam(element, BuiltInParameter.RBS_CURVE_WIDTH_PARAM)
                          ?? GetDoubleParam(element, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM) ?? 0.0;
                double hFt = GetDoubleParam(element, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)
                          ?? GetDoubleParam(element, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM) ?? 0.0;
                double dFt = GetDoubleParam(element, BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)
                          ?? GetDoubleParam(element, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM) ?? 0.0;

                data.WidthFeet = wFt;
                data.WidthMm = wFt * 304.8;
                data.HeightFeet = hFt;
                data.HeightMm = hFt * 304.8;
                data.DiameterFeet = dFt;
                data.DiameterMm = dFt * 304.8;
            }
        }

        private static void ReadInsulationThickness(Document doc, Element element, MepGeometryData data)
        {
            double insulFt = 0.0;

            // 1. Direct native Revit Insulation inspection
            try
            {
                var insulIds = InsulationLiningBase.GetInsulationIds(doc, element.Id);
                if (insulIds != null && insulIds.Count > 0)
                {
                    var insulElem = doc.GetElement(insulIds.First());
                    if (insulElem != null)
                    {
                        Parameter? thickParam = insulElem.get_Parameter(BuiltInParameter.RBS_INSULATION_THICKNESS)
                                             ?? insulElem.LookupParameter("Thickness");
                        if (thickParam != null && thickParam.HasValue)
                        {
                            insulFt = thickParam.AsDouble();
                        }
                    }
                }
            }
            catch { }

            // 2. Direct parameter lookup on the MEP element itself
            if (insulFt <= 0)
            {
                insulFt = GetDoubleParam(element, BuiltInParameter.RBS_REFERENCE_INSULATION_THICKNESS)
                       ?? GetDoubleParam(element, BuiltInParameter.RBS_INSULATION_THICKNESS)
                       ?? GetDoubleParamByName(element, "Insulation Thickness")
                       ?? 0.0;
            }

            data.InsulationThicknessFeet = insulFt;
            data.InsulationThicknessMm = insulFt * 304.8;
        }

        private static void ResolveHostLevel(Document doc, Element element, MepGeometryData data)
        {
            Level? level = (element as MEPCurve)?.ReferenceLevel;

            if (level == null && element.LevelId != ElementId.InvalidElementId)
            {
                level = doc.GetElement(element.LevelId) as Level;
            }

            if (level == null)
            {
                ElementId? refLevelId = GetElementIdParam(element, BuiltInParameter.RBS_START_LEVEL_PARAM)
                                     ?? GetElementIdParam(element, BuiltInParameter.SCHEDULE_LEVEL_PARAM)
                                     ?? GetElementIdParamByName(element, "Reference Level", "Schedule Level", "Level");
                if (refLevelId != null && refLevelId != ElementId.InvalidElementId)
                {
                    level = doc.GetElement(refLevelId) as Level;
                }
            }

            double zPt = data.Curve != null ? (data.StartPoint.Z + data.EndPoint.Z) * 0.5 : data.StartPoint.Z;

            var allLevels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();

            var realFloors = allLevels.Where(Revit.Placement.SupportPlacementService.IsRealBuildingFloorLevel).ToList();
            if (realFloors.Count == 0) realFloors = allLevels;

            Level? floorBelow = realFloors.Where(l => l.Elevation <= zPt + (150.0 / 304.8)).OrderByDescending(l => l.Elevation).FirstOrDefault();
            Level? closestLevel = realFloors.OrderBy(l => Math.Abs(l.Elevation - zPt)).FirstOrDefault();

            // Validate whether assigned parameter level is a real building floor level:
            // Non-floor levels (Master Plan, Site, Survey, Datum) or levels > 5m away are rejected!
            bool isRemoteDatum = false;
            if (level != null)
            {
                if (!Revit.Placement.SupportPlacementService.IsRealBuildingFloorLevel(level))
                {
                    isRemoteDatum = true;
                }
                else
                {
                    double distFeet = Math.Abs(zPt - level.Elevation);
                    double distMm = distFeet * 304.8;
                    if ((level.Elevation - zPt) > (3500.0 / 304.8) || distMm > 5000.0)
                    {
                        isRemoteDatum = true;
                    }
                }
            }

            if (level == null || isRemoteDatum)
            {
                // Check if active view's plan level is a real floor and near the element
                if (doc.ActiveView is ViewPlan vp && vp.GenLevel != null && Revit.Placement.SupportPlacementService.IsRealBuildingFloorLevel(vp.GenLevel))
                {
                    double vpDistMm = Math.Abs(zPt - vp.GenLevel.Elevation) * 304.8;
                    if (vpDistMm < 5000.0)
                    {
                        level = vp.GenLevel;
                        isRemoteDatum = false;
                    }
                }

                if (level == null || isRemoteDatum)
                {
                    level = floorBelow ?? closestLevel ?? allLevels.FirstOrDefault();
                }
            }

            if (level != null)
            {
                data.LevelId = level.Id;
                data.LevelName = level.Name;
                data.LevelElevationFeet = level.Elevation;
                data.LevelElevationMm = level.Elevation * 304.8;
            }
        }

        private static double? GetDoubleParam(Element elem, BuiltInParameter bip)
        {
            Parameter? p = elem.get_Parameter(bip);
            return (p != null && p.HasValue) ? p.AsDouble() : null;
        }

        private static double? GetDoubleParamByName(Element elem, params string[] names)
        {
            foreach (var n in names)
            {
                Parameter? p = elem.LookupParameter(n);
                if (p != null && p.HasValue) return p.AsDouble();
            }
            return null;
        }

        private static ElementId? GetElementIdParam(Element elem, BuiltInParameter bip)
        {
            Parameter? p = elem.get_Parameter(bip);
            return (p != null && p.HasValue) ? p.AsElementId() : null;
        }

        private static ElementId? GetElementIdParamByName(Element elem, params string[] names)
        {
            foreach (var n in names)
            {
                Parameter? p = elem.LookupParameter(n);
                if (p != null && p.HasValue) return p.AsElementId();
            }
            return null;
        }
    }
}
