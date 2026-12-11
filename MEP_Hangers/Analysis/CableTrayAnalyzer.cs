using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Analysis
{
    public class CableTrayAnalyzer : IMepAnalyzer
    {
        private readonly IMepGeometryService _geometryService = new MepGeometryService();

        public MepCategory TargetCategory => MepCategory.CableTray;

        public MepElementInfo Analyze(Element element, SupportRule rule)
        {
            var doc = element.Document;
            var info = new MepElementInfo
            {
                ElementId = element.Id,
                Category = MepCategory.CableTray,
                CategoryName = "Cable Trays",
                FamilyName = element.get_Parameter(BuiltInParameter.ELEM_FAMILY_PARAM)?.AsValueString() ?? "Cable Tray",
                TypeName = element.Name
            };

            var geoData = _geometryService.ExtractGeometry(element, rule);
            info.GeometryData = geoData;

            if (geoData.IsValid && geoData.Curve != null)
            {
                info.CenterlineCurve = geoData.Curve;
                info.StartPoint = geoData.StartPoint;
                info.EndPoint = geoData.EndPoint;
                info.LengthFeet = geoData.LengthFeet;
                info.LengthMm = geoData.LengthMm;
                info.Direction = geoData.TangentDirection;
                info.TransverseDirection = geoData.TransverseDirection;
                info.UpDirection = geoData.UpDirection;
                info.IsSloped = geoData.IsSloped;
                info.Slope = geoData.SlopeRatio;
                info.SlopeDegrees = geoData.SlopeDegrees;
                info.IsVertical = geoData.IsVertical;
                info.WidthMm = geoData.WidthMm;
                info.HeightMm = geoData.HeightMm;
                info.DiameterMm = 0;
                info.Shape = geoData.Shape;
                info.InsulationThicknessMm = 0;
                info.LevelId = geoData.LevelId;
                info.LevelName = geoData.LevelName;
                info.LevelElevationMm = geoData.LevelElevationMm;

                double avgCenterZ = (geoData.StartPoint.Z + geoData.EndPoint.Z) * 0.5 * 304.8;
                info.MiddleElevationMm = avgCenterZ - geoData.LevelElevationMm;
                double halfH = geoData.HeightMm / 2.0;
                info.BottomElevationMm = info.MiddleElevationMm - halfH;
                info.TopElevationMm = info.MiddleElevationMm + halfH;

                info.EffectiveWidthMm = info.WidthMm + (2 * rule.BoundaryOffsetMm);
                info.EffectiveHeightMm = info.HeightMm + (2 * rule.BoundaryOffsetMm);
            }
            else
            {
                info.IsBoundaryValid = false;
                info.BoundaryStatus = "Invalid Geometry";
                info.UnsupportedReason = geoData.ErrorMessage;
            }

            return info;
        }
    }
}
