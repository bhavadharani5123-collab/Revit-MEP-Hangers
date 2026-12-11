using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;
using DuctShape = MEP_Hangers.Domain.Enums.DuctShape;

namespace MEP_Hangers.Analysis
{
    public class DuctAnalyzer : IMepAnalyzer
    {
        private readonly IMepGeometryService _geometryService = new MepGeometryService();

        public MepCategory TargetCategory => MepCategory.Duct;

        public MepElementInfo Analyze(Element element, SupportRule rule)
        {
            var doc = element.Document;
            var info = new MepElementInfo
            {
                ElementId = element.Id,
                Category = MepCategory.Duct,
                CategoryName = "Ducts",
                FamilyName = element.get_Parameter(BuiltInParameter.ELEM_FAMILY_PARAM)?.AsValueString() ?? "Duct",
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
                info.DiameterMm = geoData.DiameterMm;
                info.Shape = geoData.Shape;
                info.InsulationThicknessMm = rule.IncludeInsulation ? geoData.InsulationThicknessMm : 0.0;
                info.LevelId = geoData.LevelId;
                info.LevelName = geoData.LevelName;
                info.LevelElevationMm = geoData.LevelElevationMm;

                double avgCenterZ = (geoData.StartPoint.Z + geoData.EndPoint.Z) * 0.5 * 304.8;
                info.MiddleElevationMm = avgCenterZ - geoData.LevelElevationMm;
                double halfH = (geoData.HeightMm > 0 ? geoData.HeightMm : geoData.DiameterMm) / 2.0;
                info.BottomElevationMm = info.MiddleElevationMm - halfH - (rule.IncludeInsulation ? geoData.InsulationThicknessMm : 0.0);
                info.TopElevationMm = info.MiddleElevationMm + halfH + (rule.IncludeInsulation ? geoData.InsulationThicknessMm : 0.0);

                if (info.Shape == DuctShape.Round)
                {
                    info.EffectiveDiameterMm = info.DiameterMm + (2 * info.InsulationThicknessMm) + (2 * rule.BoundaryOffsetMm);
                    info.EffectiveWidthMm = info.EffectiveDiameterMm;
                    info.EffectiveHeightMm = info.EffectiveDiameterMm;
                }
                else
                {
                    info.EffectiveWidthMm = info.WidthMm + (2 * info.InsulationThicknessMm) + (2 * rule.BoundaryOffsetMm);
                    info.EffectiveHeightMm = info.HeightMm + (2 * info.InsulationThicknessMm) + (2 * rule.BoundaryOffsetMm);
                }
            }
            else
            {
                info.IsBoundaryValid = false;
                info.BoundaryStatus = "Invalid Geometry";
                info.UnsupportedReason = geoData.ErrorMessage;
            }

            if (element is Duct duct)
            {
                info.SystemName = duct.MEPSystem?.Name ?? string.Empty;
            }

            return info;
        }
    }
}
