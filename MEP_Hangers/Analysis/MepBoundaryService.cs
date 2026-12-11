using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Analysis
{
    public class MepBoundaryService : IMepBoundaryService
    {
        public MepBoundaryResult CalculateLocalBoundary(
            MepElementInfo mepElement, 
            XYZ stationCenterlinePt, 
            double normalizedParam, 
            SupportRule rule)
        {
            var result = new MepBoundaryResult
            {
                CenterlinePoint = stationCenterlinePt
            };

            if (mepElement == null)
            {
                result.Success = false;
                result.FailureReason = "MEP element info is null.";
                return result;
            }

            // Verify element is supported and boundary is valid
            if (!mepElement.IsBoundaryValid || !string.IsNullOrEmpty(mepElement.UnsupportedReason))
            {
                result.Success = false;
                result.FailureReason = !string.IsNullOrEmpty(mepElement.UnsupportedReason) 
                    ? mepElement.UnsupportedReason 
                    : "Element geometry or boundary is marked as invalid.";
                return result;
            }

            // Category-specific clearances and insulation calculation
            // Rule:
            // 1. Cable Tray: Hanger bearer channel mapped 2 to 3 mm below tray (default 2.5 mm).
            // 2. Pipes & Ducts: Insulation is strictly calculated and included in bottom elevation.
            double insulationMm = rule.IncludeInsulation ? mepElement.InsulationThicknessMm : 0.0;
            result.InsulationThicknessMm = insulationMm;

            double bottomOffsetMm = 0.0;
            double clearanceMm = 0.0;

            switch (mepElement.Category)
            {
                case MepCategory.Pipe:
                    if (mepElement.DiameterMm <= 0)
                    {
                        result.Success = false;
                        result.FailureReason = "Pipe has missing or non-positive diameter; cannot invent dimensions.";
                        return result;
                    }
                    // For Pipes: Radius including insulation + pipe clearance
                    clearanceMm = rule.PipeClearanceMm >= 0 ? rule.PipeClearanceMm : 0.0;
                    double pipeRadius = (mepElement.DiameterMm / 2.0) + insulationMm;
                    bottomOffsetMm = pipeRadius + clearanceMm;

                    result.ClearanceMm = clearanceMm;
                    result.EffectiveDiameterMm = mepElement.DiameterMm + (2 * insulationMm) + (2 * clearanceMm);
                    result.EffectiveWidthMm = result.EffectiveDiameterMm;
                    result.EffectiveHeightMm = result.EffectiveDiameterMm;
                    break;

                case MepCategory.CableTray:
                    if (mepElement.WidthMm <= 0 || mepElement.HeightMm <= 0)
                    {
                        result.Success = false;
                        result.FailureReason = "Cable tray has missing or non-positive dimensions (Width/Height); cannot invent dimensions.";
                        return result;
                    }
                    // For Cable Trays: Strictly 2 to 3 mm below tray (default 2.5 mm)
                    clearanceMm = (rule.CableTrayClearanceMm >= 1.0 && rule.CableTrayClearanceMm <= 5.0) 
                        ? rule.CableTrayClearanceMm 
                        : 2.5;
                    double trayHalfHeight = mepElement.HeightMm / 2.0;
                    bottomOffsetMm = trayHalfHeight + clearanceMm;

                    result.ClearanceMm = clearanceMm;
                    result.EffectiveWidthMm = mepElement.WidthMm + (2 * clearanceMm);
                    result.EffectiveHeightMm = mepElement.HeightMm + (2 * clearanceMm);
                    result.EffectiveDiameterMm = 0.0;
                    break;

                case MepCategory.Duct:
                    clearanceMm = rule.DuctClearanceMm >= 0 ? rule.DuctClearanceMm : 1.0;
                    result.ClearanceMm = clearanceMm;
                    if (mepElement.Shape == DuctShape.Round)
                    {
                        if (mepElement.DiameterMm <= 0)
                        {
                            result.Success = false;
                            result.FailureReason = "Round duct has missing or non-positive diameter; cannot invent dimensions.";
                            return result;
                        }
                        // For Round Ducts: Radius including insulation + clearance
                        double ductRadius = (mepElement.DiameterMm / 2.0) + insulationMm;
                        bottomOffsetMm = ductRadius + clearanceMm;

                        result.EffectiveDiameterMm = mepElement.DiameterMm + (2 * insulationMm) + (2 * clearanceMm);
                        result.EffectiveWidthMm = result.EffectiveDiameterMm;
                        result.EffectiveHeightMm = result.EffectiveDiameterMm;
                    }
                    else
                    {
                        if (mepElement.WidthMm <= 0 || mepElement.HeightMm <= 0)
                        {
                            result.Success = false;
                            result.FailureReason = "Duct has missing or non-positive rectangular/oval dimensions; cannot invent dimensions.";
                            return result;
                        }
                        // For Rectangular Ducts: Half-height including insulation + clearance
                        double ductHalfHeight = (mepElement.HeightMm / 2.0) + insulationMm;
                        bottomOffsetMm = ductHalfHeight + clearanceMm;

                        result.EffectiveWidthMm = mepElement.WidthMm + (2 * insulationMm) + (2 * clearanceMm);
                        result.EffectiveHeightMm = mepElement.HeightMm + (2 * insulationMm) + (2 * clearanceMm);
                        result.EffectiveDiameterMm = 0.0;
                    }
                    break;

                default:
                    result.Success = false;
                    result.FailureReason = $"Unsupported MEP category '{mepElement.Category}'.";
                    return result;
            }

            result.BottomOffsetMm = bottomOffsetMm;

            // Compute exact 3D centerline elevation and bottom elevation directly from 3D curve geometry
            double centerlineElevMm = stationCenterlinePt.Z * 304.8;
            result.LocalCenterlineElevationMm = centerlineElevMm;
            result.BottomBoundaryElevationMm = centerlineElevMm - bottomOffsetMm;

            // 3D placement point at bottom boundary perpendicular to centerline
            double bottomOffsetFt = bottomOffsetMm / 304.8;
            XYZ upDir = mepElement.UpDirection ?? XYZ.BasisZ;
            if (upDir.IsZeroLength()) upDir = XYZ.BasisZ;
            if (upDir.Z < 0) upDir = -upDir; // Guarantee Up always points upward (+Z)

            // Placement point offset downward from centerline along UpDirection
            if (mepElement.IsVertical)
            {
                result.BottomPlacementPoint = stationCenterlinePt;
            }
            else
            {
                result.BottomPlacementPoint = stationCenterlinePt - (upDir * bottomOffsetFt);
            }

            result.Success = true;
            return result;
        }

        public bool InspectElementGeometryAndFittings(
            Element element, 
            MepElementInfo mepElement, 
            out string unsupportedReason)
        {
            unsupportedReason = string.Empty;

            if (element == null)
            {
                unsupportedReason = "Element is null.";
                return false;
            }

            // Exclude Conduits explicitly
            BuiltInCategory bic = BuiltInCategory.INVALID;
            if (element.Category != null)
            {
                bic = (BuiltInCategory)(int)element.Category.Id.GetIdValue();
            }

            if (bic == BuiltInCategory.OST_Conduit || 
                bic == BuiltInCategory.OST_ConduitFitting || 
                bic == BuiltInCategory.OST_ConduitRun ||
                element.GetType().Name.IndexOf("Conduit", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                unsupportedReason = "Conduits are explicitly excluded from hanger placement.";
                return false;
            }

            // Inspect if element is a fitting or transition with non-uniform dimensions
            if (element is FamilyInstance fi)
            {
                // Inspect connectors on fittings/transitions
                var mepModel = fi.MEPModel;
                if (mepModel != null && mepModel.ConnectorManager != null)
                {
                    var connectors = mepModel.ConnectorManager.Connectors;
                    var dimList = new List<double>();
                    foreach (Connector c in connectors)
                    {
                        if (c.Shape == ConnectorProfileType.Round)
                        {
                            dimList.Add(c.Radius * 2.0 * 304.8);
                        }
                        else if (c.Shape == ConnectorProfileType.Rectangular || c.Shape == ConnectorProfileType.Oval)
                        {
                            dimList.Add(c.Width * 304.8);
                        }
                    }

                    // If connector dimensions differ significantly across the fitting, it's a transition or reducing tee
                    if (dimList.Count >= 2 && Math.Abs(dimList.Max() - dimList.Min()) > 2.0)
                    {
                        unsupportedReason = $"Unsupported transition fitting (varying sizes {dimList.Min():F0}mm to {dimList.Max():F0}mm): reliable cross-section cannot be evaluated without guessing dimensions.";
                        return false;
                    }
                }
            }

            // Validate cross-sectional dimensions
            switch (mepElement.Category)
            {
                case MepCategory.Pipe:
                    if (mepElement.DiameterMm <= 0)
                    {
                        unsupportedReason = "Pipe has missing or non-positive diameter parameter in Revit model.";
                        return false;
                    }
                    break;

                case MepCategory.CableTray:
                    if (mepElement.WidthMm <= 0 || mepElement.HeightMm <= 0)
                    {
                        unsupportedReason = "Cable tray has missing or non-positive Width/Height parameters in Revit model.";
                        return false;
                    }
                    break;

                case MepCategory.Duct:
                    if (mepElement.Shape == DuctShape.Round)
                    {
                        if (mepElement.DiameterMm <= 0)
                        {
                            unsupportedReason = "Round duct has missing or non-positive Diameter parameter in Revit model.";
                            return false;
                        }
                    }
                    else
                    {
                        if (mepElement.WidthMm <= 0 || mepElement.HeightMm <= 0)
                        {
                            unsupportedReason = "Duct has missing or non-positive Width/Height parameters in Revit model.";
                            return false;
                        }
                    }
                    break;
            }

            return true;
        }
    }
}
