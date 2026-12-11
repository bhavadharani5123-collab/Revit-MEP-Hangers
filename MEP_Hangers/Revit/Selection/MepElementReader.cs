using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MEP_Hangers.Analysis;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Revit.Selection
{
    public class MepElementReader : IMepElementReader
    {
        private readonly IMepGeometryService _geometryService;
        private readonly IMepBoundaryService _boundaryService;

        public MepElementReader(IMepGeometryService? geometryService = null, IMepBoundaryService? boundaryService = null)
        {
            _geometryService = geometryService ?? new MepGeometryService();
            _boundaryService = boundaryService ?? new MepBoundaryService();
        }

        public List<Element> GetElements(UIDocument uidoc, MepCategory category, SelectionScope scope)
        {
            return GetElements(uidoc, category, scope, null);
        }

        public List<Element> GetElements(UIDocument uidoc, MepCategory category, SelectionScope scope, SupportRule? rule = null)
        {
            var doc = uidoc.Document;
            var result = new List<Element>();

            switch (scope)
            {
                case SelectionScope.SelectedElements:
                    // 1. Check if user already had elements selected in Revit before running (e.g. Revit TAB selection)
                    try
                    {
                        var preSelectedIds = uidoc.Selection.GetElementIds();
                        if (preSelectedIds != null && preSelectedIds.Count > 0)
                        {
                            foreach (var id in preSelectedIds)
                            {
                                var elem = doc.GetElement(id);
                                if (elem != null && IsEligibleElement(elem, category))
                                {
                                    result.Add(elem);
                                }
                            }
                        }
                    }
                    catch { }

                    // 2. If no matching pre-selected elements, prompt user to pick interactively
                    if (result.Count == 0)
                    {
                        try
                        {
                            var filter = new MepSelectionFilter(category);
                            var refs = uidoc.Selection.PickObjects(
                                ObjectType.Element,
                                filter,
                                $"Select {category} elements in Revit (Use Tab/Ctrl as needed)"
                            );

                            foreach (var r in refs)
                            {
                                var elem = doc.GetElement(r);
                                if (elem != null && IsEligibleElement(elem, category))
                                {
                                    result.Add(elem);
                                }
                            }
                        }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                        {
                            // User cancelled
                        }
                    }

                    // 3. If Tab / Whole continuous run selection is enabled, trace connected pipes/ducts/trays
                    if (rule != null && rule.SelectContinuousRun && result.Count > 0)
                    {
                        var expanded = new List<Element>();
                        var seen = new HashSet<ElementId>();
                        foreach (var elem in result)
                        {
                            if (seen.Add(elem.Id))
                            {
                                expanded.Add(elem);
                                var run = TraceContinuousRun(elem, category);
                                foreach (var runElem in run)
                                {
                                    if (seen.Add(runElem.Id))
                                    {
                                        expanded.Add(runElem);
                                    }
                                }
                            }
                        }
                        result = expanded;
                    }
                    break;

                case SelectionScope.ActiveView:
                    result = ScanProjectOrView(doc, doc.ActiveView, category);
                    break;

                case SelectionScope.EntireModel:
                    result = ScanProjectOrView(doc, null, category);
                    break;
            }

            return result;
        }

        public List<Element> PickCombineElements(UIDocument uidoc, string prompt = "Select MEP elements (Pipes, Cable Trays, Ducts) in Revit")
        {
            var doc = uidoc.Document;
            var result = new List<Element>();

            // 1. Check pre-selection from Revit model
            try
            {
                var preSelectedIds = uidoc.Selection.GetElementIds();
                if (preSelectedIds != null && preSelectedIds.Count > 0)
                {
                    foreach (var id in preSelectedIds)
                    {
                        var elem = doc.GetElement(id);
                        if (elem != null && IsEligibleElement(elem))
                        {
                            result.Add(elem);
                        }
                    }
                }
            }
            catch { }

            // 2. Interactive pick
            if (result.Count == 0)
            {
                try
                {
                    var filter = new MepSelectionFilter(allowAllMep: true);
                    var refs = uidoc.Selection.PickObjects(
                        ObjectType.Element,
                        filter,
                        prompt
                    );

                    foreach (var r in refs)
                    {
                        var elem = doc.GetElement(r);
                        if (elem != null && IsEligibleElement(elem))
                        {
                            result.Add(elem);
                        }
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    // User cancelled
                }
            }

            return result;
        }

        public List<Element> TraceContinuousRun(Element startElement, MepCategory? category = null)
        {
            var result = new List<Element>();
            if (startElement == null) return result;

            var visited = new HashSet<ElementId> { startElement.Id };
            var queue = new Queue<Element>();
            queue.Enqueue(startElement);
            result.Add(startElement);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                ConnectorSet? connectors = null;

                if (current is MEPCurve mepCurve && mepCurve.ConnectorManager != null)
                {
                    connectors = mepCurve.ConnectorManager.Connectors;
                }
                else if (current is FamilyInstance fi && fi.MEPModel?.ConnectorManager != null)
                {
                    connectors = fi.MEPModel.ConnectorManager.Connectors;
                }

                if (connectors == null) continue;

                foreach (Connector conn in connectors)
                {
                    if (!conn.IsConnected) continue;

                    foreach (Connector other in conn.AllRefs)
                    {
                        if (other.Owner == null || visited.Contains(other.Owner.Id)) continue;

                        var owner = other.Owner;
                        visited.Add(owner.Id);

                        if (IsEligibleElement(owner, category))
                        {
                            result.Add(owner);
                            queue.Enqueue(owner);
                        }
                        else if (owner is FamilyInstance fittingFi && fittingFi.MEPModel?.ConnectorManager != null)
                        {
                            var cat = owner.Category;
                            if (cat != null)
                            {
                                var bic = (BuiltInCategory)(int)cat.Id.GetIdValue();
                                if (bic == BuiltInCategory.OST_PipeFitting ||
                                    bic == BuiltInCategory.OST_DuctFitting ||
                                    bic == BuiltInCategory.OST_CableTrayFitting ||
                                    bic == BuiltInCategory.OST_PipeAccessory ||
                                    bic == BuiltInCategory.OST_DuctAccessory)
                                {
                                    // Traverse across inline fitting to next continuous segment
                                    queue.Enqueue(owner);
                                }
                            }
                        }
                    }
                }
            }

            return result;
        }

        public List<Element> ScanProjectOrView(Document doc, View? view, MepCategory category)
        {
            var collector = view != null 
                ? new FilteredElementCollector(doc, view.Id) 
                : new FilteredElementCollector(doc);

            BuiltInCategory bic = GetBuiltInCategoryForMep(category);
            if (bic == BuiltInCategory.INVALID) return new List<Element>();

            var elements = collector.OfCategory(bic)
                .WhereElementIsNotElementType()
                .ToElements()
                .Where(e => IsEligibleElement(e, category))
                .ToList();

            return elements;
        }

        public Element? PickSingleElement(UIDocument uidoc, MepCategory category, string prompt)
        {
            var doc = uidoc.Document;
            try
            {
                var filter = new MepSelectionFilter(category);
                var r = uidoc.Selection.PickObject(ObjectType.Element, filter, prompt);
                if (r != null)
                {
                    var elem = doc.GetElement(r);
                    if (elem != null && IsEligibleElement(elem, category))
                    {
                        return elem;
                    }
                }
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                // User cancelled
            }
            return null;
        }

        public bool IsEligibleElement(Element element, MepCategory? targetCategory = null)
        {
            if (element == null) return false;

            // Strict exclusion: NEVER process Conduits
            if (element.Category != null)
            {
                long catIdVal = element.Category.Id.GetIdValue();
                if (catIdVal == (long)BuiltInCategory.OST_Conduit ||
                    catIdVal == (long)BuiltInCategory.OST_ConduitFitting ||
                    catIdVal == (long)BuiltInCategory.OST_ConduitRun)
                {
                    return false;
                }
            }

            if (element is Conduit || element.GetType().Name.IndexOf("Conduit", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            BuiltInCategory bic = GetElementBuiltInCategory(element);

            if (targetCategory.HasValue)
            {
                return targetCategory.Value switch
                {
                    MepCategory.Pipe => (element is Pipe || bic == BuiltInCategory.OST_PipeCurves),
                    MepCategory.CableTray => (element is CableTray || bic == BuiltInCategory.OST_CableTray),
                    MepCategory.Duct => (element is Duct || bic == BuiltInCategory.OST_DuctCurves),
                    _ => false
                };
            }

            return (element is Pipe || bic == BuiltInCategory.OST_PipeCurves) ||
                   (element is CableTray || bic == BuiltInCategory.OST_CableTray) ||
                   (element is Duct || bic == BuiltInCategory.OST_DuctCurves);
        }

        public MepElementInfo ReadElement(Element element, SupportRule rule)
        {
            var doc = element.Document;
            MepCategory category = DetermineCategory(element);

            var info = new MepElementInfo
            {
                ElementId = element.Id,
                Category = category,
                CategoryName = category switch
                {
                    MepCategory.Pipe => "Pipes",
                    MepCategory.CableTray => "Cable Trays",
                    MepCategory.Duct => "Ducts",
                    _ => "MEP Elements"
                },
                FamilyName = GetSafeParameterString(element, BuiltInParameter.ELEM_FAMILY_PARAM) ?? category.ToString(),
                TypeName = element.Name
            };

            // 1. Accurate Geometry Extraction via MepGeometryService (Actual Revit geometry as source of truth)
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
                info.InsulationThicknessMm = geoData.InsulationThicknessMm;

                info.LevelId = geoData.LevelId;
                info.LevelName = geoData.LevelName;
                info.LevelElevationMm = geoData.LevelElevationMm;

                // Relative elevations for Revit Properties Palette display (offset from reference level)
                double avgCenterZ = (geoData.StartPoint.Z + geoData.EndPoint.Z) * 0.5 * 304.8;
                info.MiddleElevationMm = avgCenterZ - geoData.LevelElevationMm;
                double halfH = (geoData.HeightMm > 0 ? geoData.HeightMm : geoData.DiameterMm) / 2.0;
                info.BottomElevationMm = info.MiddleElevationMm - halfH - (rule.IncludeInsulation ? geoData.InsulationThicknessMm : 0.0);
                info.TopElevationMm = info.MiddleElevationMm + halfH + (rule.IncludeInsulation ? geoData.InsulationThicknessMm : 0.0);
            }
            else
            {
                info.IsBoundaryValid = false;
                info.BoundaryStatus = "Invalid Geometry";
                info.UnsupportedReason = string.IsNullOrEmpty(geoData.ErrorMessage) ? "Element has no valid 3D centerline curve." : geoData.ErrorMessage;
            }

            // System name
            if (element is Pipe pipe)
            {
                info.SystemName = pipe.MEPSystem?.Name ?? GetSafeParameterString(pipe, BuiltInParameter.RBS_SYSTEM_NAME_PARAM) ?? string.Empty;
            }
            else if (element is Duct duct)
            {
                info.SystemName = duct.MEPSystem?.Name ?? GetSafeParameterString(duct, BuiltInParameter.RBS_SYSTEM_NAME_PARAM) ?? string.Empty;
            }

            InspectConnectedFittings(element, info, rule);

            // 2. Verify Local Boundary and Unsupported Geometry/Fittings
            if (info.IsBoundaryValid)
            {
                if (!_boundaryService.InspectElementGeometryAndFittings(element, info, out string unsupportedReason))
                {
                    info.IsBoundaryValid = false;
                    info.BoundaryStatus = "Unsupported Geometry";
                    info.UnsupportedReason = unsupportedReason;
                }
                else
                {
                    // Compute initial baseline boundaries
                    var testBoundary = _boundaryService.CalculateLocalBoundary(info, info.StartPoint, 0.0, rule);
                    if (testBoundary.Success)
                    {
                        info.EffectiveWidthMm = testBoundary.EffectiveWidthMm;
                        info.EffectiveHeightMm = testBoundary.EffectiveHeightMm;
                        info.EffectiveDiameterMm = testBoundary.EffectiveDiameterMm;
                        info.BoundaryStatus = "Valid";
                    }
                    else
                    {
                        info.IsBoundaryValid = false;
                        info.BoundaryStatus = "Unsupported Boundary";
                        info.UnsupportedReason = testBoundary.FailureReason;
                    }
                }
            }

            return info;
        }

        public List<MepElementInfo> ReadElements(IEnumerable<Element> elements, SupportRule rule)
        {
            var list = new List<MepElementInfo>();
            foreach (var elem in elements)
            {
                try
                {
                    list.Add(ReadElement(elem, rule));
                }
                catch (Exception ex)
                {
                    var fallback = new MepElementInfo
                    {
                        ElementId = elem.Id,
                        Category = DetermineCategory(elem),
                        TypeName = elem.Name,
                        IsBoundaryValid = false,
                        BoundaryStatus = "Read Error",
                        UnsupportedReason = $"Exception reading element: {ex.Message}"
                    };
                    list.Add(fallback);
                }
            }
            return list;
        }

        private void ReadPipeProperties(Document doc, Element element, MepElementInfo info, SupportRule rule)
        {
            if (element is Pipe pipe)
            {
                info.SystemName = pipe.MEPSystem?.Name ?? GetSafeParameterString(pipe, BuiltInParameter.RBS_SYSTEM_NAME_PARAM) ?? string.Empty;

                // Actual diameter: parameter, property, or safe lookup
                double diamFeet = GetSafeParameterDouble(pipe, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)
                                  ?? pipe.Diameter;
                if (diamFeet <= 0)
                {
                    diamFeet = GetSafeParameterDoubleByName(pipe, "Diameter", "Size", "Outer Diameter") ?? 0;
                }
                info.DiameterMm = diamFeet * 304.8;

                ReadElevationParameters(pipe, info);
            }
            else
            {
                double diamFt = GetSafeParameterDouble(element, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)
                                ?? GetSafeParameterDoubleByName(element, "Diameter", "Size") ?? 0;
                info.DiameterMm = diamFt * 304.8;
                ReadElevationParameters(element, info);
            }

            // Insulation Analysis
            info.InsulationThicknessMm = 0;
            if (rule.IncludeInsulation)
            {
                try
                {
                    var insulationIds = InsulationLiningBase.GetInsulationIds(doc, element.Id);
                    if (insulationIds != null && insulationIds.Count > 0)
                    {
                        var insulation = doc.GetElement(insulationIds.First()) as PipeInsulation;
                        if (insulation != null)
                        {
                            info.InsulationThicknessMm = insulation.Thickness * 304.8;
                        }
                    }
                }
                catch { }
            }

            if (info.InsulationThicknessMm > 0)
            {
                info.BottomElevationMm -= info.InsulationThicknessMm;
                info.TopElevationMm    += info.InsulationThicknessMm;
            }
        }

        private void ReadCableTrayProperties(Document doc, Element element, MepElementInfo info, SupportRule rule)
        {
            if (element is CableTray tray)
            {
                double widthFeet = GetSafeParameterDouble(tray, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)
                                   ?? tray.Width;
                double heightFeet = GetSafeParameterDouble(tray, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)
                                    ?? tray.Height;

                if (widthFeet <= 0) widthFeet = GetSafeParameterDoubleByName(tray, "Width", "Tray Width") ?? 0;
                if (heightFeet <= 0) heightFeet = GetSafeParameterDoubleByName(tray, "Height", "Tray Height") ?? 0;

                info.WidthMm = widthFeet * 304.8;
                info.HeightMm = heightFeet * 304.8;

                ReadElevationParameters(tray, info);
            }
            else
            {
                double wFt = GetSafeParameterDouble(element, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM) ?? 0;
                double hFt = GetSafeParameterDouble(element, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM) ?? 0;
                info.WidthMm = wFt * 304.8;
                info.HeightMm = hFt * 304.8;
                ReadElevationParameters(element, info);
            }

            info.InsulationThicknessMm = 0;
        }

        private void ReadDuctProperties(Document doc, Element element, MepElementInfo info, SupportRule rule)
        {
            if (element is Duct duct)
            {
                info.SystemName = duct.MEPSystem?.Name ?? GetSafeParameterString(duct, BuiltInParameter.RBS_SYSTEM_NAME_PARAM) ?? string.Empty;

                double? diamFt = GetSafeParameterDouble(duct, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
                double? widthFt = GetSafeParameterDouble(duct, BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
                double? heightFt = GetSafeParameterDouble(duct, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);

                if (diamFt.HasValue && diamFt.Value > 0)
                {
                    info.Shape = Domain.Enums.DuctShape.Round;
                    info.DiameterMm = diamFt.Value * 304.8;
                }
                else if (widthFt.HasValue && heightFt.HasValue && widthFt.Value > 0 && heightFt.Value > 0)
                {
                    info.Shape = Domain.Enums.DuctShape.Rectangular;
                    info.WidthMm = widthFt.Value * 304.8;
                    info.HeightMm = heightFt.Value * 304.8;
                }
                else
                {
                    // Fallback lookup
                    double dParam = GetSafeParameterDoubleByName(duct, "Diameter", "Duct Diameter") ?? 0;
                    if (dParam > 0)
                    {
                        info.Shape = Domain.Enums.DuctShape.Round;
                        info.DiameterMm = dParam * 304.8;
                    }
                    else
                    {
                        info.Shape = Domain.Enums.DuctShape.Oval;
                        info.WidthMm = (widthFt ?? GetSafeParameterDoubleByName(duct, "Width") ?? 0) * 304.8;
                        info.HeightMm = (heightFt ?? GetSafeParameterDoubleByName(duct, "Height") ?? 0) * 304.8;
                    }
                }

                ReadElevationParameters(duct, info);
            }
            else
            {
                double diamFt = GetSafeParameterDouble(element, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM) ?? 0;
                if (diamFt > 0)
                {
                    info.Shape = Domain.Enums.DuctShape.Round;
                    info.DiameterMm = diamFt * 304.8;
                }
                else
                {
                    info.Shape = Domain.Enums.DuctShape.Rectangular;
                    info.WidthMm = (GetSafeParameterDouble(element, BuiltInParameter.RBS_CURVE_WIDTH_PARAM) ?? 0) * 304.8;
                    info.HeightMm = (GetSafeParameterDouble(element, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) ?? 0) * 304.8;
                }
                ReadElevationParameters(element, info);
            }

            // Duct Insulation
            info.InsulationThicknessMm = 0;
            if (rule.IncludeInsulation)
            {
                try
                {
                    var insulationIds = InsulationLiningBase.GetInsulationIds(doc, element.Id);
                    if (insulationIds != null && insulationIds.Count > 0)
                    {
                        var insulation = doc.GetElement(insulationIds.First()) as DuctInsulation;
                        if (insulation != null)
                        {
                            info.InsulationThicknessMm = insulation.Thickness * 304.8;
                        }
                    }
                }
                catch { }
            }

            if (info.InsulationThicknessMm > 0)
            {
                info.BottomElevationMm -= info.InsulationThicknessMm;
                info.TopElevationMm    += info.InsulationThicknessMm;
            }
        }

        private static void ReadElevationParameters(Element element, MepElementInfo info)
        {
            // ── ALWAYS compute elevations from real 3-D geometry first ───────────────
            // Revit built-in params (RBS_CTC_BOTTOM_ELEVATION, RBS_OFFSET_PARAM, etc.)
            // are relative to the element's *Revit Reference Level*, which may be
            // "Master Plan FFL" or any survey datum far from the building floor.
            // Using those raw values directly produces offsets like -21142 mm.
            // Instead we derive everything from world-Z geometry and subtract the
            // *resolved real-floor* level elevation stored in info.LevelElevationMm.

            // Get half-height (radius for round, half for rect/tray)
            double halfSizeMm = 0;
            if (info.DiameterMm > 0)    halfSizeMm = info.DiameterMm / 2.0;
            else if (info.HeightMm > 0) halfSizeMm = info.HeightMm / 2.0;

            // World centerline Z from geometry (most reliable source of truth)
            double centerZFt = 0;
            bool hasGeomZ = false;
            if (element.Location is LocationCurve lc && lc.Curve != null)
            {
                centerZFt = (lc.Curve.GetEndPoint(0).Z + lc.Curve.GetEndPoint(1).Z) / 2.0;
                hasGeomZ = true;
            }
            else if (element.Location is LocationPoint lp)
            {
                centerZFt = lp.Point.Z;
                hasGeomZ = true;
            }

            // Level elevation in feet (resolved real building floor, set before this call)
            double levelElevFt = info.LevelElevationMm / 304.8;

            if (hasGeomZ)
            {
                // Middle = world centre Z  −  floor level Z  (both in feet → convert to mm)
                info.MiddleElevationMm = (centerZFt - levelElevFt) * 304.8;

                if (halfSizeMm > 0)
                {
                    info.BottomElevationMm = info.MiddleElevationMm - halfSizeMm;
                    info.TopElevationMm    = info.MiddleElevationMm + halfSizeMm;
                }
                else
                {
                    info.BottomElevationMm = info.MiddleElevationMm;
                    info.TopElevationMm    = info.MiddleElevationMm;
                }

                // All done — geometry is the ground truth, no need to touch Revit params.
                return;
            }

            // ── Geometry not available: fall back to Revit parameters ────────────────
            // These are still relative to the element's Revit Reference Level.
            // We only trust them when they look sane (< 5 000 mm offset).
            double? middleFt = GetSafeParameterDouble(element, BuiltInParameter.RBS_OFFSET_PARAM)
                            ?? GetSafeParameterDouble(element, BuiltInParameter.RBS_START_OFFSET_PARAM)
                            ?? GetSafeParameterDouble(element, BuiltInParameter.RBS_END_OFFSET_PARAM)
                            ?? GetSafeParameterDoubleByName(element, "Middle Elevation", "Offset", "Center Elevation");

            double? bottomFt = GetSafeParameterDouble(element, BuiltInParameter.RBS_PIPE_BOTTOM_ELEVATION)
                            ?? GetSafeParameterDouble(element, BuiltInParameter.RBS_CTC_BOTTOM_ELEVATION)
                            ?? GetSafeParameterDouble(element, BuiltInParameter.RBS_DUCT_BOTTOM_ELEVATION)
                            ?? GetSafeParameterDoubleByName(element, "Lower End Bottom Elevation", "Bottom Elevation",
                                                             "Bottom of Pipe", "Bottom of Cable Tray", "Bottom of Duct",
                                                             "Bottom of Conduit");

            double? topFt = GetSafeParameterDouble(element, BuiltInParameter.RBS_PIPE_TOP_ELEVATION)
                         ?? GetSafeParameterDouble(element, BuiltInParameter.RBS_CTC_TOP_ELEVATION)
                         ?? GetSafeParameterDouble(element, BuiltInParameter.RBS_DUCT_TOP_ELEVATION)
                         ?? GetSafeParameterDoubleByName(element, "Upper End Top Elevation", "Top Elevation",
                                                          "Top of Pipe", "Top of Cable Tray", "Top of Duct");

            // Only accept Revit-param values that are plausibly relative to a floor
            // (between −500 mm and 10 000 mm).  Values outside this window are from a
            // remote datum and must be recomputed from levelElevFt + param.
            const double sanityMinMm = -500.0;
            const double sanityMaxMm = 10000.0;

            if (middleFt.HasValue && middleFt.Value != 0)
            {
                double candidateMm = middleFt.Value * 304.8;
                // Param is relative to Revit Reference Level, convert to real-floor relative
                double worldMidMm = (middleFt.Value + levelElevFt - levelElevFt) * 304.8; // == raw param * 304.8
                // If it looks sane already use it; otherwise subtract the datum gap
                double refLevelElev = GetElementReferenceLevelElevFt(element);
                double floorAdjMm = (refLevelElev - levelElevFt) * 304.8;
                double adjusted = candidateMm - floorAdjMm;
                if (adjusted >= sanityMinMm && adjusted <= sanityMaxMm)
                    info.MiddleElevationMm = adjusted;
            }

            if (bottomFt.HasValue && bottomFt.Value != 0)
            {
                double refLevelElev = GetElementReferenceLevelElevFt(element);
                double floorAdjMm = (refLevelElev - levelElevFt) * 304.8;
                double adjusted = bottomFt.Value * 304.8 - floorAdjMm;
                if (adjusted >= sanityMinMm && adjusted <= sanityMaxMm)
                    info.BottomElevationMm = adjusted;
            }

            if (topFt.HasValue && topFt.Value != 0)
            {
                double refLevelElev = GetElementReferenceLevelElevFt(element);
                double floorAdjMm = (refLevelElev - levelElevFt) * 304.8;
                double adjusted = topFt.Value * 304.8 - floorAdjMm;
                if (adjusted >= sanityMinMm && adjusted <= sanityMaxMm)
                    info.TopElevationMm = adjusted;
            }

            // Cross-derive missing values
            if (info.MiddleElevationMm == 0 && info.BottomElevationMm != 0 && halfSizeMm > 0)
                info.MiddleElevationMm = info.BottomElevationMm + halfSizeMm;
            if (info.BottomElevationMm == 0 && info.MiddleElevationMm != 0 && halfSizeMm > 0)
                info.BottomElevationMm = info.MiddleElevationMm - halfSizeMm;
            if (info.TopElevationMm == 0 && info.MiddleElevationMm != 0 && halfSizeMm > 0)
                info.TopElevationMm = info.MiddleElevationMm + halfSizeMm;
            if (info.MiddleElevationMm == 0 && info.BottomElevationMm != 0 && info.TopElevationMm != 0)
                info.MiddleElevationMm = (info.BottomElevationMm + info.TopElevationMm) / 2.0;
        }

        /// <summary>Returns the Revit Reference Level elevation in feet for the given element (0 if unknown).</summary>
        private static double GetElementReferenceLevelElevFt(Element element)
        {
            try
            {
                Level? refLvl = (element as MEPCurve)?.ReferenceLevel;
                if (refLvl == null && element.LevelId != ElementId.InvalidElementId)
                    refLvl = element.Document.GetElement(element.LevelId) as Level;
                return refLvl?.Elevation ?? 0.0;
            }
            catch { return 0.0; }
        }


        private static void InspectConnectedFittings(Element element, MepElementInfo info, SupportRule rule)
        {
            try
            {
                ConnectorSet? connectors = null;
                if (element is MEPCurve mepCurve && mepCurve.ConnectorManager != null)
                {
                    connectors = mepCurve.ConnectorManager.Connectors;
                }
                if (connectors == null) return;

                XYZ startPt = info.StartPoint;
                XYZ endPt = info.EndPoint;
                var details = new List<string>();
                info.ConnectedFittingIds = new List<ElementId>();

                foreach (Connector conn in connectors)
                {
                    if (!conn.IsConnected) continue;

                    XYZ connPt = conn.Origin;
                    bool isAtStart = connPt.DistanceTo(startPt) < 0.15;
                    bool isAtEnd = connPt.DistanceTo(endPt) < 0.15;

                    foreach (Connector other in conn.AllRefs)
                    {
                        if (other.Owner != null && other.Owner.Id != element.Id)
                        {
                            var owner = other.Owner;
                            var cat = owner.Category;
                            if (cat != null)
                            {
                                var bic = (BuiltInCategory)(int)cat.Id.GetIdValue();
                                if (bic == BuiltInCategory.OST_PipeFitting ||
                                    bic == BuiltInCategory.OST_DuctFitting ||
                                    bic == BuiltInCategory.OST_CableTrayFitting ||
                                    bic == BuiltInCategory.OST_PipeAccessory ||
                                    bic == BuiltInCategory.OST_DuctAccessory)
                                {
                                    info.ConnectedFittingIds.Add(owner.Id);
                                    details.Add($"{owner.Name} (#{owner.Id.GetIdValue()})");

                                    // Estimate fitting dimension along curve
                                    double fittingExtentMm = 80.0;
                                    var bb = owner.get_BoundingBox(null);
                                    if (bb != null)
                                    {
                                        double maxDimFt = Math.Max(bb.Max.X - bb.Min.X, Math.Max(bb.Max.Y - bb.Min.Y, bb.Max.Z - bb.Min.Z));
                                        fittingExtentMm = Math.Max(50.0, (maxDimFt * 0.5) * 304.8);
                                    }

                                    if (isAtStart)
                                    {
                                        info.HasStartFitting = true;
                                        info.StartFittingBufferMm = Math.Max(info.StartFittingBufferMm, fittingExtentMm);
                                    }
                                    if (isAtEnd)
                                    {
                                        info.HasEndFitting = true;
                                        info.EndFittingBufferMm = Math.Max(info.EndFittingBufferMm, fittingExtentMm);
                                    }
                                }
                            }
                        }
                    }
                }

                if (details.Count > 0)
                {
                    info.FittingsDetails = string.Join("; ", details.Distinct());
                }
            }
            catch { }
        }

        private static void ResolveAssociatedLevel(Document doc, Element element, MepElementInfo info)
        {
            Level? level = (element as MEPCurve)?.ReferenceLevel;

            if (level == null && element.LevelId != ElementId.InvalidElementId)
            {
                level = doc.GetElement(element.LevelId) as Level;
            }

            if (level == null)
            {
                ElementId? refLevelId = GetSafeParameterElementId(element, BuiltInParameter.RBS_START_LEVEL_PARAM)
                                     ?? GetSafeParameterElementIdByName(element, "Reference Level")
                                     ?? GetSafeParameterElementId(element, BuiltInParameter.SCHEDULE_LEVEL_PARAM)
                                     ?? GetSafeParameterElementIdByName(element, "Schedule Level")
                                     ?? GetSafeParameterElementIdByName(element, "Level");

                if (refLevelId != null && refLevelId != ElementId.InvalidElementId)
                {
                    level = doc.GetElement(refLevelId) as Level;
                }
            }

            double zPt = 0.0;
            bool hasZ = false;
            if (element.Location is LocationCurve lcZ && lcZ.Curve != null)
            {
                zPt = (lcZ.Curve.GetEndPoint(0).Z + lcZ.Curve.GetEndPoint(1).Z) * 0.5;
                hasZ = true;
            }
            else if (element.Location is LocationPoint lpZ)
            {
                zPt = lpZ.Point.Z;
                hasZ = true;
            }

            var allLevels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();

            var realFloors = allLevels.Where(Placement.SupportPlacementService.IsRealBuildingFloorLevel).ToList();
            if (realFloors.Count == 0) realFloors = allLevels;

            Level? floorBelow = realFloors.Where(l => l.Elevation <= zPt + (150.0 / 304.8)).OrderByDescending(l => l.Elevation).FirstOrDefault();
            Level? closestLevel = realFloors.OrderBy(l => Math.Abs(l.Elevation - zPt)).FirstOrDefault();

            bool isRemoteDatum = false;
            if (level != null && hasZ)
            {
                if (!Placement.SupportPlacementService.IsRealBuildingFloorLevel(level))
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
                if (doc.ActiveView is ViewPlan vp && vp.GenLevel != null && Placement.SupportPlacementService.IsRealBuildingFloorLevel(vp.GenLevel))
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
                info.LevelId = level.Id;
                info.LevelName = level.Name;
                info.LevelElevationMm = level.Elevation * 304.8;
            }
        }

        private static MepCategory DetermineCategory(Element element)
        {
            if (element is Pipe) return MepCategory.Pipe;
            if (element is CableTray) return MepCategory.CableTray;
            if (element is Duct) return MepCategory.Duct;

            BuiltInCategory bic = GetElementBuiltInCategory(element);
            return bic switch
            {
                BuiltInCategory.OST_PipeCurves => MepCategory.Pipe,
                BuiltInCategory.OST_CableTray => MepCategory.CableTray,
                BuiltInCategory.OST_DuctCurves => MepCategory.Duct,
                _ => MepCategory.Pipe
            };
        }

        private static BuiltInCategory GetBuiltInCategoryForMep(MepCategory category)
        {
            return category switch
            {
                MepCategory.Pipe => BuiltInCategory.OST_PipeCurves,
                MepCategory.CableTray => BuiltInCategory.OST_CableTray,
                MepCategory.Duct => BuiltInCategory.OST_DuctCurves,
                _ => BuiltInCategory.INVALID
            };
        }

        private static BuiltInCategory GetElementBuiltInCategory(Element elem)
        {
            if (elem.Category == null) return BuiltInCategory.INVALID;
            return (BuiltInCategory)(int)elem.Category.Id.GetIdValue();
        }

        private static double? GetSafeParameterDouble(Element elem, BuiltInParameter bip)
        {
            var p = elem.get_Parameter(bip);
            if (p != null && p.HasValue && p.StorageType == StorageType.Double)
            {
                return p.AsDouble();
            }
            return null;
        }

        private static double? GetSafeParameterDoubleByName(Element elem, params string[] names)
        {
            foreach (var n in names)
            {
                var p = elem.LookupParameter(n);
                if (p != null && p.HasValue && p.StorageType == StorageType.Double)
                {
                    return p.AsDouble();
                }
            }
            return null;
        }

        private static string? GetSafeParameterString(Element elem, BuiltInParameter bip)
        {
            var p = elem.get_Parameter(bip);
            if (p != null && p.HasValue)
            {
                if (p.StorageType == StorageType.String) return p.AsString();
                return p.AsValueString();
            }
            return null;
        }

        private static ElementId? GetSafeParameterElementId(Element elem, BuiltInParameter bip)
        {
            var p = elem.get_Parameter(bip);
            if (p != null && p.HasValue && p.StorageType == StorageType.ElementId)
            {
                return p.AsElementId();
            }
            return null;
        }

        private static ElementId? GetSafeParameterElementIdByName(Element elem, params string[] names)
        {
            foreach (var n in names)
            {
                var p = elem.LookupParameter(n);
                if (p != null && p.HasValue && p.StorageType == StorageType.ElementId)
                {
                    return p.AsElementId();
                }
            }
            return null;
        }
    }
}
