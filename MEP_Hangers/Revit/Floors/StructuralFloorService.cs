using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Revit.Floors
{
    /// <summary>
    /// Robust Structural Floor & Link Detection Service.
    ///
    /// Evaluates:
    ///   1. Host model and all Architectural & Structural Revit Links.
    ///   2. Reads the Floor's native Revit Constraints (Level, Height Offset From Level)
    ///      and Dimensions (Thickness, e.g. ST-Floor-CIS_250mm -> 250mm).
    ///   3. Computes:
    ///          Floor Top Elevation    = Level.Elevation + Height Offset From Level
    ///          Floor Bottom Elevation = Floor Top Elevation - Floor Thickness
    ///   4. Also inspects physical 3D solid geometry (downward soffit faces) and bounding boxes.
    ///   5. Selects the actual floor/slab directly overhead at the support station.
    ///   6. Calculates exact rod height:
    ///          Rod Height = Floor Bottom Elevation - Hanger Connection Elevation
    /// </summary>
    public class StructuralFloorService : IStructuralFloorService
    {
        // Structural floor categories from which MEP supports hang (floors & roof slabs)
        private static readonly BuiltInCategory[] StructuralCategories = new[]
        {
            BuiltInCategory.OST_Floors,
            BuiltInCategory.OST_Roofs
        };

        // Strict XY tolerance for direct underside face projection (0.05 ft ≈ 15 mm)
        // Ensures an adjacent lower slab does not steal hits from the slab directly overhead.
        private const double ExactRayHitToleranceFt = 0.05;

        // Horizontal XY tolerance for bounding-box footprint containment fallback (2.0 ft ≈ 610 mm)
        private const double HorizontalContainmentToleranceFt = 2.0;

        public string LastFloorDetectionDiagnostic { get; private set; } = string.Empty;

        public FloorDetectionResult? DetectFloorAtPoint(Document doc, XYZ worldPoint)
        {
            if (doc == null || worldPoint == null) return null;

            LastFloorDetectionDiagnostic = string.Empty;
            double pointZFt = worldPoint.Z;
            var floorCandidates = new List<DetectedFloorCandidate>();

            // 1a. Search Host Document
            SearchDocumentForFloors(doc, Transform.Identity, isLink: false, string.Empty, worldPoint, floorCandidates);

            // 1b. Search All Linked Documents (Structural and Architectural Links)
            var links = new FilteredElementCollector(doc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .ToList();

            foreach (var link in links)
            {
                Document? linkDoc = link.GetLinkDocument();
                if (linkDoc == null) continue;

                Transform linkTransform = link.GetTotalTransform();
                string linkName = link.Name ?? "Revit Link";

                SearchDocumentForFloors(linkDoc, linkTransform, isLink: true, linkName, worldPoint, floorCandidates);
            }

            // Filter candidates physically above the connection elevation
            var validFloors = floorCandidates
                .Where(f => f.BottomElevationFt > pointZFt)
                .ToList();

            if (validFloors.Count == 0)
            {
                var highestCandidate = floorCandidates.OrderByDescending(f => f.BottomElevationFt).FirstOrDefault();
                LastFloorDetectionDiagnostic = highestCandidate != null
                    ? $"Scanned {floorCandidates.Count} floor/roof element(s); 0 above Z={pointZFt * 304.8:F0} mm (highest: '{highestCandidate.FloorName}' #{highestCandidate.FloorElementId.GetIdValue()} bottom={highestCandidate.BottomElevationFt * 304.8:F0} mm)."
                    : $"Scanned 0 floor/roof elements above Z={(pointZFt - 0.5) * 304.8:F0} mm in host or linked models.";
                LogFloorDiag(worldPoint, LastFloorDetectionDiagnostic);
                return null;
            }

            // Priority 1: Exact vertical ray/projection hit on floor underside directly overhead.
            // Pick the lowest slab above the point; prefer host model if elevations match within ~50 mm.
            var rayHits = validFloors.Where(f => f.IsRayHit).OrderBy(f => f.BottomElevationFt).ToList();
            DetectedFloorCandidate? bestFloor = null;
            if (rayHits.Count > 0)
            {
                double lowestZ = rayHits[0].BottomElevationFt;
                bestFloor = rayHits.FirstOrDefault(f => !f.IsLink && Math.Abs(f.BottomElevationFt - lowestZ) <= 0.16)
                         ?? rayHits.FirstOrDefault(f => f.IsStructural && Math.Abs(f.BottomElevationFt - lowestZ) <= 0.16)
                         ?? rayHits[0];
            }

            // Priority 2: Tight bounding-box XY containment directly overhead
            if (bestFloor == null)
            {
                var xyHits = validFloors.Where(f => f.ContainsCandidateXY).OrderBy(f => f.BottomElevationFt).ToList();
                if (xyHits.Count > 0)
                {
                    double lowestZ = xyHits[0].BottomElevationFt;
                    bestFloor = xyHits.FirstOrDefault(f => !f.IsLink && Math.Abs(f.BottomElevationFt - lowestZ) <= 0.16)
                             ?? xyHits.FirstOrDefault(f => f.IsStructural && Math.Abs(f.BottomElevationFt - lowestZ) <= 0.16)
                             ?? xyHits[0];
                }
            }

            // Priority 3: Nearest floor/roof above Z by horizontal XY distance (handles edge runs / overhangs)
            if (bestFloor == null && validFloors.Count > 0)
            {
                bestFloor = validFloors
                    .OrderBy(f => f.HorizontalDistanceFt)
                    .ThenBy(f => f.BottomElevationFt)
                    .FirstOrDefault();
            }

            if (bestFloor == null)
            {
                var lowestAbove = validFloors.OrderBy(f => f.BottomElevationFt).First();
                LastFloorDetectionDiagnostic = $"Found {validFloors.Count} floor/roof element(s) above Z={pointZFt * 304.8:F0} mm, but none cover XY ({worldPoint.X * 304.8:F0}, {worldPoint.Y * 304.8:F0}). Nearest: '{lowestAbove.FloorName}' #{lowestAbove.FloorElementId.GetIdValue()} at Z={lowestAbove.BottomElevationFt * 304.8:F0} mm.";
                LogFloorDiag(worldPoint, LastFloorDetectionDiagnostic);
                return null;
            }

            return new FloorDetectionResult
            {
                FloorElementId = bestFloor.FloorElementId,
                FloorName = bestFloor.FloorName,
                LevelName = bestFloor.LevelName,
                BottomElevationFt = bestFloor.BottomElevationFt,
                TopElevationFt = bestFloor.TopElevationFt,
                IsRayHit = bestFloor.IsRayHit
            };
        }

        public void DetectFloorAndCalculateRod(Document doc, SupportCandidate candidate, SupportRule rule)
        {
            if (rule != null && !rule.DetectStructuralFloor)
            {
                candidate.RequiresSlab = false;
                candidate.SlabId = ElementId.InvalidElementId;
                candidate.SlabName = "N/A (Disabled)";
                candidate.SlabLevelName = string.Empty;
                candidate.RodLengthMm = 0;
                candidate.SlabBottomElevationMm = candidate.Position.Z * 304.8;
                candidate.SlabTopElevationMm = candidate.SlabBottomElevationMm;
                candidate.SlabTargetElevationMm = candidate.SlabBottomElevationMm;
                return;
            }

            // Determine the rod bottom offset from the family, but do NOT apply it to the Z coordinate when locating the floor.
            double rodBottomOffsetFt = GetRodBottomOffsetFromFamilySymbolFt(doc, candidate, rule);
            candidate.RodBottomOffsetFromOriginMm = rodBottomOffsetFt * 304.8;

            // Use the actual rod bottom elevation from the candidate's position (geometry‑based), without any additional offset.
            XYZ candidatePos = new XYZ(candidate.Position.X, candidate.Position.Y, candidate.Position.Z);
            double candidateZFt = candidatePos.Z;

            // Detect the floor directly above the true rod bottom point.
            FloorDetectionResult? bestFloor = DetectFloorAtPoint(doc, candidatePos);

            // ─────────────────────────────────────────────────────────────────────────────
            // Calculate Rod Height & Apply Connection Parameters
            // ─────────────────────────────────────────────────────────────────────────────
            if (bestFloor != null && bestFloor.BottomElevationFt > candidateZFt)
            {
                double floorBottomElevationFt = bestFloor.BottomElevationFt;
                double floorTopElevationFt    = bestFloor.TopElevationFt;

                // Rod Height = Actual Floor Underside Elevation - Actual Rod Bottom Connection Elevation
                double rodHeightFt = floorBottomElevationFt - candidateZFt;
                double rodHeightMm = rodHeightFt * 304.8;

                candidate.SlabId                 = bestFloor.FloorElementId;
                candidate.SlabName               = !string.IsNullOrWhiteSpace(bestFloor.FloorName) ? bestFloor.FloorName : "Structural Slab";
                candidate.SlabLevelName          = !string.IsNullOrWhiteSpace(bestFloor.LevelName) ? bestFloor.LevelName : string.Empty;
                candidate.SlabBottomElevationMm  = floorBottomElevationFt * 304.8;
                candidate.SlabTopElevationMm     = floorTopElevationFt * 304.8;
                candidate.SlabTargetElevationMm  = floorBottomElevationFt * 304.8; // always slab underside
                candidate.RodLengthMm            = rodHeightMm;
                candidate.RequiresSlab           = true;
                candidate.Status                 = SupportStatus.Clear;
            }
            else
            {
                // No matching floor found above this rod location: warn and use fallback rod length instead of skipping placement
                candidate.SlabId = ElementId.InvalidElementId;
                candidate.SlabName = "No Floor Found Above";
                candidate.SlabLevelName = "None";
                candidate.RodLengthMm = 1000.0;
                candidate.SlabBottomElevationMm = 0;
                candidate.SlabTopElevationMm = 0;
                candidate.SlabTargetElevationMm = 0;
                candidate.RequiresSlab = false;
                candidate.Status = SupportStatus.NoSlabFound;
                string reason = string.IsNullOrWhiteSpace(LastFloorDetectionDiagnostic)
                    ? string.Empty
                    : $" {LastFloorDetectionDiagnostic}";
                candidate.Warnings.Add(
                    $"MEP Element {candidate.MepElementId.GetIdValue()}: No structural floor found directly above rod connection at ({candidatePos.X * 304.8:F0}, {candidatePos.Y * 304.8:F0}, {candidateZFt * 304.8:F0}) mm.{reason}");
            }
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // Helper: Resolve Selected Element Level
        // ─────────────────────────────────────────────────────────────────────────────
        private static Level? ResolveSelectedElementLevel(Document doc, SupportCandidate candidate)
        {
            if (candidate.LevelId != ElementId.InvalidElementId)
            {
                if (doc.GetElement(candidate.LevelId) is Level lvl) return lvl;
            }

            if (candidate.MepElementId != ElementId.InvalidElementId)
            {
                Element? mepElem = doc.GetElement(candidate.MepElementId);
                if (mepElem != null)
                {
                    if (mepElem is MEPCurve mepCurve && mepCurve.ReferenceLevel != null)
                        return mepCurve.ReferenceLevel;

                    if (mepElem.LevelId != ElementId.InvalidElementId && doc.GetElement(mepElem.LevelId) is Level l2)
                        return l2;

                    Parameter? refParam = mepElem.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM)
                                       ?? mepElem.get_Parameter(BuiltInParameter.SCHEDULE_LEVEL_PARAM)
                                       ?? mepElem.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM);
                    if (refParam != null && refParam.AsElementId() != ElementId.InvalidElementId)
                    {
                        if (doc.GetElement(refParam.AsElementId()) is Level l3) return l3;
                    }
                }
            }

            var allLevels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();

            return allLevels.Where(l => l.Elevation <= candidate.Position.Z + 0.5)
                            .OrderByDescending(l => l.Elevation)
                            .FirstOrDefault()
                   ?? allLevels.FirstOrDefault();
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // Helper: Search Document (Host or Link) for Floors & Compute Bottom Elevations
        // ─────────────────────────────────────────────────────────────────────────────
        private void SearchDocumentForFloors(
            Document searchDoc,
            Transform transform,
            bool isLink,
            string linkName,
            XYZ candidateWorldPos,
            List<DetectedFloorCandidate> results)
        {
            var geomOpt = new Options
            {
                DetailLevel = ViewDetailLevel.Fine,
                ComputeReferences = false,
                IncludeNonVisibleObjects = true
            };

            Transform worldToLocal = transform.Inverse;
            XYZ candidateLocal = worldToLocal.OfPoint(candidateWorldPos);

            XYZ localRayDir = worldToLocal.OfVector(XYZ.BasisZ).Normalize();
            Line? verticalRay = null;
            try
            {
                verticalRay = Line.CreateBound(candidateLocal, candidateLocal + (localRayDir * 200.0));
            }
            catch { }

            foreach (var bic in StructuralCategories)
            {
                var elements = new FilteredElementCollector(searchDoc)
                    .OfCategory(bic)
                    .WhereElementIsNotElementType()
                    .ToElements();

                foreach (var elem in elements)
                {
                    // 1. Get 3D Bounding Box in Host World Coordinates
                    // Try get_BoundingBox(null), then ActiveView if host model, or calculate from geometry solids
                    BoundingBoxXYZ? localBbox = elem.get_BoundingBox(null);
                    if (localBbox == null && !isLink && searchDoc.ActiveView != null)
                    {
                        try { localBbox = elem.get_BoundingBox(searchDoc.ActiveView); } catch { }
                    }

                    // Extract physical solids early so we always have geometry bounds even if get_BoundingBox is null
                    var solids = new List<Solid>();
                    try
                    {
                        GeometryElement? geomElem = elem.get_Geometry(geomOpt);
                        if (geomElem != null) ExtractSolids(geomElem, solids);
                    }
                    catch { }

                    if (solids.Count == 0 && !isLink && searchDoc.ActiveView != null)
                    {
                        try
                        {
                            var viewOpt = new Options { View = searchDoc.ActiveView, IncludeNonVisibleObjects = true };
                            GeometryElement? gView = elem.get_Geometry(viewOpt);
                            if (gView != null) ExtractSolids(gView, solids);
                        }
                        catch { }
                    }

                    if (localBbox == null && solids.Count > 0)
                    {
                        double sMinX = double.MaxValue, sMaxX = double.MinValue;
                        double sMinY = double.MaxValue, sMaxY = double.MinValue;
                        double sMinZ = double.MaxValue, sMaxZ = double.MinValue;
                        bool hasBox = false;
                        foreach (var s in solids)
                        {
                            var sb = s.GetBoundingBox();
                            if (sb != null)
                            {
                                sMinX = Math.Min(sMinX, sb.Min.X); sMaxX = Math.Max(sMaxX, sb.Max.X);
                                sMinY = Math.Min(sMinY, sb.Min.Y); sMaxY = Math.Max(sMaxY, sb.Max.Y);
                                sMinZ = Math.Min(sMinZ, sb.Min.Z); sMaxZ = Math.Max(sMaxZ, sb.Max.Z);
                                hasBox = true;
                            }
                        }
                        if (hasBox)
                        {
                            localBbox = new BoundingBoxXYZ
                            {
                                Min = new XYZ(sMinX, sMinY, sMinZ),
                                Max = new XYZ(sMaxX, sMaxY, sMaxZ)
                            };
                        }
                    }

                    if (localBbox == null) continue;

                    XYZ[] localCorners = new[]
                    {
                        new XYZ(localBbox.Min.X, localBbox.Min.Y, localBbox.Min.Z),
                        new XYZ(localBbox.Min.X, localBbox.Min.Y, localBbox.Max.Z),
                        new XYZ(localBbox.Min.X, localBbox.Max.Y, localBbox.Min.Z),
                        new XYZ(localBbox.Min.X, localBbox.Max.Y, localBbox.Max.Z),
                        new XYZ(localBbox.Max.X, localBbox.Min.Y, localBbox.Min.Z),
                        new XYZ(localBbox.Max.X, localBbox.Min.Y, localBbox.Max.Z),
                        new XYZ(localBbox.Max.X, localBbox.Max.Y, localBbox.Min.Z),
                        new XYZ(localBbox.Max.X, localBbox.Max.Y, localBbox.Max.Z)
                    };

                    double wMinX = double.MaxValue, wMaxX = double.MinValue;
                    double wMinY = double.MaxValue, wMaxY = double.MinValue;
                    double wMinZ = double.MaxValue, wMaxZ = double.MinValue;

                    foreach (var pt in localCorners)
                    {
                        XYZ wpt = transform.OfPoint(pt);
                        if (wpt.X < wMinX) wMinX = wpt.X;
                        if (wpt.X > wMaxX) wMaxX = wpt.X;
                        if (wpt.Y < wMinY) wMinY = wpt.Y;
                        if (wpt.Y > wMaxY) wMaxY = wpt.Y;
                        if (wpt.Z < wMinZ) wMinZ = wpt.Z;
                        if (wpt.Z > wMaxZ) wMaxZ = wpt.Z;
                    }

                    // Must be vertically above or at candidate support point (allow generous buffer)
                    if (wMaxZ <= candidateWorldPos.Z - 0.5) continue;

                    // Horizontal containment & distance check
                    double horizDx = candidateWorldPos.X < wMinX ? (wMinX - candidateWorldPos.X)
                                   : candidateWorldPos.X > wMaxX ? (candidateWorldPos.X - wMaxX) : 0.0;
                    double horizDy = candidateWorldPos.Y < wMinY ? (wMinY - candidateWorldPos.Y)
                                   : candidateWorldPos.Y > wMaxY ? (candidateWorldPos.Y - wMaxY) : 0.0;
                    double horizDistFt = Math.Sqrt(horizDx * horizDx + horizDy * horizDy);

                    bool containsXY = (horizDistFt <= HorizontalContainmentToleranceFt);

                    // ── 2. Read Native Revit Floor Constraints & Dimensions ──
                    double calculatedBottomFromParamsFt = double.MaxValue;
                    double calculatedTopFromParamsFt = wMaxZ;

                    Level? floorLevel = null;
                    if (elem.LevelId != ElementId.InvalidElementId)
                    {
                        floorLevel = searchDoc.GetElement(elem.LevelId) as Level;
                    }
                    if (floorLevel == null)
                    {
                        Parameter? flLvlParam = elem.get_Parameter(BuiltInParameter.LEVEL_PARAM)
                                             ?? elem.get_Parameter(BuiltInParameter.SCHEDULE_LEVEL_PARAM)
                                             ?? elem.LookupParameter("Level")
                                             ?? elem.LookupParameter("Reference Level");
                        if (flLvlParam != null && flLvlParam.AsElementId() != ElementId.InvalidElementId)
                        {
                            floorLevel = searchDoc.GetElement(flLvlParam.AsElementId()) as Level;
                        }
                    }

                    // Read Height Offset From Level parameter (e.g. -1350.0 mm)
                    double heightOffsetFt = 0.0;
                    Parameter? offsetParam = elem.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM)
                                          ?? elem.LookupParameter("Height Offset From Level")
                                          ?? elem.LookupParameter("Offset");
                    if (offsetParam != null && offsetParam.StorageType == StorageType.Double)
                    {
                        heightOffsetFt = offsetParam.AsDouble();
                    }

                    // Read Thickness dimension (e.g. 250 mm)
                    double thicknessFt = 0.0;
                    ElementType? elemType = searchDoc.GetElement(elem.GetTypeId()) as ElementType;
                    if (elemType != null)
                    {
                        Parameter? thkParam = elemType.get_Parameter(BuiltInParameter.FLOOR_ATTR_DEFAULT_THICKNESS_PARAM)
                                           ?? elemType.get_Parameter(BuiltInParameter.STRUCTURAL_FLOOR_CORE_THICKNESS)
                                           ?? elemType.LookupParameter("Thickness")
                                           ?? elemType.LookupParameter("Default Thickness");
                        if (thkParam != null && thkParam.StorageType == StorageType.Double)
                        {
                            thicknessFt = thkParam.AsDouble();
                        }
                    }
                    if (thicknessFt <= 0.0)
                    {
                        Parameter? instThk = elem.get_Parameter(BuiltInParameter.STRUCTURAL_FLOOR_CORE_THICKNESS)
                                          ?? elem.LookupParameter("Thickness");
                        if (instThk != null && instThk.StorageType == StorageType.Double)
                        {
                            thicknessFt = instThk.AsDouble();
                        }
                    }
                    // Parse thickness from Type name (e.g. ST-Floor-CIS_250mm -> 250mm)
                    if (thicknessFt <= 0.0 && elemType != null && !string.IsNullOrWhiteSpace(elemType.Name))
                    {
                        var match = Regex.Match(elemType.Name, @"(\d+)\s*mm", RegexOptions.IgnoreCase);
                        if (match.Success && double.TryParse(match.Groups[1].Value, out double parsedMm))
                        {
                            thicknessFt = parsedMm / 304.8;
                        }
                    }
                    if (thicknessFt <= 0.0)
                    {
                        // Use bounding box thickness
                        thicknessFt = localBbox.Max.Z - localBbox.Min.Z;
                    }

                    if (floorLevel != null && thicknessFt > 0)
                    {
                        // Top = Level Elevation + Height Offset
                        double topLocal = floorLevel.Elevation + heightOffsetFt;
                        // Bottom = Top - Thickness
                        double bottomLocal = topLocal - thicknessFt;

                        calculatedTopFromParamsFt = transform.OfPoint(new XYZ(candidateLocal.X, candidateLocal.Y, topLocal)).Z;
                        calculatedBottomFromParamsFt = transform.OfPoint(new XYZ(candidateLocal.X, candidateLocal.Y, bottomLocal)).Z;
                    }

                    // ── 2b. Structural Identification ──
                    bool isStructural = false;
                    Parameter? pStruct = elem.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL);
                    if (pStruct != null && pStruct.StorageType == StorageType.Integer && pStruct.AsInteger() == 1)
                    {
                        isStructural = true;
                    }
                    if (!isStructural && elemType != null)
                    {
                        Parameter? pTypeStruct = elemType.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL);
                        if (pTypeStruct != null && pTypeStruct.StorageType == StorageType.Integer && pTypeStruct.AsInteger() == 1)
                        {
                            isStructural = true;
                        }
                    }
                    string checkName = $"{linkName} {elemType?.Name} {elem.Name}".ToLowerInvariant();
                    if (!isStructural && (checkName.Contains("st-") || checkName.Contains("st_") || checkName.Contains("struct") || checkName.Contains("cis") || checkName.Contains("slab") || checkName.Contains("rc") || checkName.Contains("floor")))
                    {
                        isStructural = true;
                    }

                    // ── 3. Check Physical Geometry (Native HostObject Bottom Faces & Solids) ──
                    double rayHitBottomZFt = double.MaxValue;
                    double rayHitTopZFt = double.MinValue;
                    bool foundRayBottom = false;
                    bool foundRayTop = false;

                    // 3a. Native HostObjectUtils bottom/top faces (Revit's direct API for floor soffits)
                    if (elem is HostObject hostObj)
                    {
                        try
                        {
                            var bottomRefs = HostObjectUtils.GetBottomFaces(hostObj);
                            if (bottomRefs != null)
                            {
                                foreach (var bRef in bottomRefs)
                                {
                                    if (elem.GetGeometryObjectFromReference(bRef) is Face bFace)
                                    {
                                        IntersectionResult? proj = bFace.Project(candidateLocal);
                                        if (proj != null)
                                        {
                                            double dx = proj.XYZPoint.X - candidateLocal.X;
                                            double dy = proj.XYZPoint.Y - candidateLocal.Y;
                                            double distXY = Math.Sqrt(dx * dx + dy * dy);
                                            if (distXY <= ExactRayHitToleranceFt)
                                            {
                                                XYZ worldProj = transform.OfPoint(proj.XYZPoint);
                                                if (worldProj.Z > candidateWorldPos.Z && worldProj.Z < rayHitBottomZFt)
                                                {
                                                    rayHitBottomZFt = worldProj.Z;
                                                    foundRayBottom = true;
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        catch { }

                        try
                        {
                            var topRefs = HostObjectUtils.GetTopFaces(hostObj);
                            if (topRefs != null)
                            {
                                foreach (var tRef in topRefs)
                                {
                                    if (elem.GetGeometryObjectFromReference(tRef) is Face tFace)
                                    {
                                        IntersectionResult? proj = tFace.Project(candidateLocal);
                                        if (proj != null)
                                        {
                                            double dx = proj.XYZPoint.X - candidateLocal.X;
                                            double dy = proj.XYZPoint.Y - candidateLocal.Y;
                                            double distXY = Math.Sqrt(dx * dx + dy * dy);
                                            if (distXY <= ExactRayHitToleranceFt)
                                            {
                                                XYZ worldProj = transform.OfPoint(proj.XYZPoint);
                                                if (worldProj.Z > candidateWorldPos.Z && worldProj.Z > rayHitTopZFt)
                                                {
                                                    rayHitTopZFt = worldProj.Z;
                                                    foundRayTop = true;
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    foreach (var solid in solids)
                    {
                        if (solid.Volume <= 1e-6) continue;

                        foreach (Face face in solid.Faces)
                        {
                            XYZ localNormal = face is PlanarFace pf ? pf.FaceNormal : face.ComputeNormal(new UV(0.5, 0.5));
                            if (Math.Abs(localNormal.Z) < 0.05) continue;

                            XYZ worldNormal = transform.OfVector(localNormal).Normalize();

                            // 3a. Direct orthogonal projection onto face (most accurate for point-under-slab check)
                            try
                            {
                                IntersectionResult? proj = face.Project(candidateLocal);
                                if (proj != null)
                                {
                                    double dx = proj.XYZPoint.X - candidateLocal.X;
                                    double dy = proj.XYZPoint.Y - candidateLocal.Y;
                                    double distXY = Math.Sqrt(dx * dx + dy * dy);

                                    if (distXY <= ExactRayHitToleranceFt)
                                    {
                                        XYZ worldProj = transform.OfPoint(proj.XYZPoint);

                                        if (worldNormal.Z < -0.2) // Downward face (underside)
                                        {
                                            if (worldProj.Z > candidateWorldPos.Z && worldProj.Z < rayHitBottomZFt)
                                            {
                                                rayHitBottomZFt = worldProj.Z;
                                                foundRayBottom = true;
                                            }
                                        }
                                        else if (worldNormal.Z > 0.2) // Upward face (top)
                                        {
                                            if (worldProj.Z > candidateWorldPos.Z && worldProj.Z > rayHitTopZFt)
                                            {
                                                rayHitTopZFt = worldProj.Z;
                                                foundRayTop = true;
                                            }
                                        }
                                    }
                                }
                            }
                            catch { }

                            // 3b. Ray intersection test
                            if (verticalRay != null)
                            {
                                try
                                {
                                    IntersectionResultArray? ira = null;
                                    SetComparisonResult scr = face.Intersect(verticalRay, out ira);
                                    if ((scr == SetComparisonResult.Overlap || scr == SetComparisonResult.Subset) && ira != null && !ira.IsEmpty)
                                    {
                                        XYZ hitPt = ira.get_Item(0).XYZPoint;
                                        XYZ worldHit = transform.OfPoint(hitPt);

                                        if (worldNormal.Z < -0.2)
                                        {
                                            if (worldHit.Z > candidateWorldPos.Z && worldHit.Z < rayHitBottomZFt)
                                            {
                                                rayHitBottomZFt = worldHit.Z;
                                                foundRayBottom = true;
                                            }
                                        }
                                        else if (worldNormal.Z > 0.2)
                                        {
                                            if (worldHit.Z > candidateWorldPos.Z && worldHit.Z > rayHitTopZFt)
                                            {
                                                rayHitTopZFt = worldHit.Z;
                                                foundRayTop = true;
                                            }
                                        }
                                    }
                                }
                                catch { }
                            }

                            // 3c. PlanarFace origin test for downward faces
                            if (!foundRayBottom && containsXY && face is PlanarFace plFace && worldNormal.Z < -0.8)
                            {
                                XYZ worldOrigin = transform.OfPoint(plFace.Origin);
                                if (worldOrigin.Z > candidateWorldPos.Z && worldOrigin.Z < rayHitBottomZFt)
                                {
                                    rayHitBottomZFt = worldOrigin.Z;
                                    foundRayBottom = true;
                                }
                            }
                        }
                    }

// ── 4. Resolve Final Floor Bottom – use ONLY geometry (no Level/Elevation or bounding‑box fallback)
                    // Determine the underside (bottom) face directly from the floor solid geometry.
                    double finalBottomZFt = double.MaxValue;
                    // 1️⃣ Try the ray‑hit result obtained earlier (exact vertical projection).
                    if (foundRayBottom && rayHitBottomZFt < double.MaxValue)
                    {
                        finalBottomZFt = rayHitBottomZFt; // exact geometry hit
                    }
                    else
                    {
                        // 2️⃣ Fallback: use actual bottom faces from the floor element via HostObjectUtils.
                        if (elem is HostObject hostObjBottom)
                        {
                            try
                            {
                                var bottomRefs = HostObjectUtils.GetBottomFaces(hostObjBottom);
                                if (bottomRefs != null)
                                {
                                    foreach (var bref in bottomRefs)
                                    {
                                        var geo = elem.GetGeometryObjectFromReference(bref);
                                        if (geo is PlanarFace pFace)
                                        {
                                            XYZ worldOrigin = transform.OfPoint(pFace.Origin);
                                            if (worldOrigin.Z < finalBottomZFt)
                                            {
                                                finalBottomZFt = worldOrigin.Z;
                                            }
                                        }
                                    }
                                }
                            }
                            catch { /* ignore – if no bottom faces found */ }
                        }
                    }
                    // Safety net – if still undefined, fall back to bounding‑box minimum.
                    if (finalBottomZFt == double.MaxValue)
                    {
                        finalBottomZFt = wMinZ;
                    }

                    // Top elevation – use geometry first, then fallback to bounding box.
                    double finalTopZFt = double.MinValue;
                    if (foundRayTop && rayHitTopZFt > double.MinValue)
                    {
                        finalTopZFt = rayHitTopZFt;
                    }
                    else
                    {
                        // Use any planar top face with highest Z as top.
                        if (elem is HostObject hostObjTop)
                        {
                            try
                            {
                                var topRefs = HostObjectUtils.GetTopFaces(hostObjTop);
                                if (topRefs != null)
                                {
                                    foreach (var tref in topRefs)
                                    {
                                        var geo = elem.GetGeometryObjectFromReference(tref);
                                        if (geo is PlanarFace pFace)
                                        {
                                            XYZ worldOrigin = transform.OfPoint(pFace.Origin);
                                            if (worldOrigin.Z > finalTopZFt)
                                            {
                                                finalTopZFt = worldOrigin.Z;
                                            }
                                        }
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                    if (finalTopZFt == double.MinValue)
                    {
                        finalTopZFt = wMaxZ;
                    }
                    // Ensure top is above bottom.
                    if (finalTopZFt <= finalBottomZFt)
                    {
                        finalTopZFt = finalBottomZFt + (thicknessFt > 0 ? thicknessFt : (250.0 / 304.8));
                    }

                    string typeName = elemType?.Name ?? elem.Name ?? "Structural Floor";
                    string displayName = isLink ? $"{typeName} ({linkName})" : typeName;

                    results.Add(new DetectedFloorCandidate
                    {
                        FloorElementId = elem.Id,
                        FloorName = displayName,
                        LevelName = floorLevel?.Name ?? string.Empty,
                        BottomElevationFt = finalBottomZFt,
                        TopElevationFt = finalTopZFt,
                        ContainsCandidateXY = containsXY,
                        HorizontalDistanceFt = horizDistFt,
                        IsRayHit = foundRayBottom,
                        IsStructural = isStructural,
                        IsLink = isLink
                    });
                }
            }
        }

        /// <summary>
        /// Inspects the selected hanger FamilySymbol's 3D solid geometry in family local coordinates
        /// to determine the actual Z offset from the family insertion origin (0,0,0) to the bottom
        /// connection point of the vertical suspension rod(s).
        /// </summary>
        public static double GetRodBottomOffsetFromFamilySymbolFt(Document doc, SupportCandidate candidate, SupportRule? rule)
        {
            if (doc == null) return 0.0;

            try
            {
                FamilySymbol? symbol = null;
                if (candidate.FamilySymbolId != ElementId.InvalidElementId)
                {
                    symbol = doc.GetElement(candidate.FamilySymbolId) as FamilySymbol;
                }
                if (symbol == null && rule != null)
                {
                    if (candidate.IsCombineGroup && rule.CombineSymbolIdValue > 0)
                        symbol = doc.GetElement(rule.CombineSymbolIdValue.ToElementIdCompat()) as FamilySymbol;
                    else if (candidate.IsChilledWaterGroup && rule.ChilledWaterSymbolIdValue > 0)
                        symbol = doc.GetElement(rule.ChilledWaterSymbolIdValue.ToElementIdCompat()) as FamilySymbol;
                    else if (rule.SelectedSymbolIdValue > 0)
                        symbol = doc.GetElement(rule.SelectedSymbolIdValue.ToElementIdCompat()) as FamilySymbol;
                }

                if (symbol == null) return 0.0;

                Options opt = new Options
                {
                    DetailLevel = ViewDetailLevel.Fine,
                    ComputeReferences = false,
                    IncludeNonVisibleObjects = false
                };

                GeometryElement? geomElem = symbol.get_Geometry(opt);
                if (geomElem == null) return 0.0;

                var solids = new List<Solid>();
                ExtractSolids(geomElem, solids);
                if (solids.Count == 0) return 0.0;

                const double minRodSolidExtentFt = 10.0 / 304.8;
                double? minRodZFt = null;

                foreach (Solid solid in solids)
                {
                    BoundingBoxXYZ? bb = solid.GetBoundingBox();
                    if (bb == null) continue;

                    Transform t = bb.Transform ?? Transform.Identity;
                    XYZ[] corners = new[]
                    {
                        new XYZ(bb.Min.X, bb.Min.Y, bb.Min.Z),
                        new XYZ(bb.Min.X, bb.Min.Y, bb.Max.Z),
                        new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z),
                        new XYZ(bb.Min.X, bb.Max.Y, bb.Max.Z),
                        new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z),
                        new XYZ(bb.Max.X, bb.Min.Y, bb.Max.Z),
                        new XYZ(bb.Max.X, bb.Max.Y, bb.Min.Z),
                        new XYZ(bb.Max.X, bb.Max.Y, bb.Max.Z)
                    };

                    double lMinX = double.MaxValue, lMaxX = double.MinValue;
                    double lMinY = double.MaxValue, lMaxY = double.MinValue;
                    double lMinZ = double.MaxValue, lMaxZ = double.MinValue;

                    foreach (var c in corners)
                    {
                        XYZ lc = t.OfPoint(c);
                        if (lc.X < lMinX) lMinX = lc.X;
                        if (lc.X > lMaxX) lMaxX = lc.X;
                        if (lc.Y < lMinY) lMinY = lc.Y;
                        if (lc.Y > lMaxY) lMaxY = lc.Y;
                        if (lc.Z < lMinZ) lMinZ = lc.Z;
                        if (lc.Z > lMaxZ) lMaxZ = lc.Z;
                    }

                    double dz = lMaxZ - lMinZ;
                    double dx = lMaxX - lMinX;
                    double dy = lMaxY - lMinY;
                    double horizExtent = Math.Max(dx, dy);

                    // Vertical rod solid in family local coordinates
                    if (dz > minRodSolidExtentFt && horizExtent < 0.25 && dz > horizExtent * 1.5)
                    {
                        if (!minRodZFt.HasValue || lMinZ < minRodZFt.Value)
                        {
                            minRodZFt = lMinZ;
                        }
                    }
                }

                return minRodZFt ?? 0.0;
            }
            catch
            {
                return 0.0;
            }
        }

        private static void ExtractSolids(GeometryElement geomElem, List<Solid> solids)
        {
            foreach (GeometryObject obj in geomElem)
            {
                if (obj is Solid s && s.Volume > 1e-6 && s.Faces.Size > 0)
                {
                    solids.Add(s);
                }
                else if (obj is GeometryInstance gi)
                {
                    GeometryElement instGeom = gi.GetInstanceGeometry();
                    if (instGeom != null) ExtractSolids(instGeom, solids);
                }
            }
        }

        private static void LogFloorDiag(XYZ pt, string msg)
        {
            try
            {
                string logPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MEP_Hangers_FloorDiag.log");
                System.IO.File.AppendAllText(logPath,
                    $"[{DateTime.Now:HH:mm:ss}] ({pt.X * 304.8:F0}, {pt.Y * 304.8:F0}, {pt.Z * 304.8:F0}) mm -> {msg}{Environment.NewLine}");
            }
            catch { }
        }

        private class DetectedFloorCandidate
        {
            public ElementId FloorElementId { get; set; } = ElementId.InvalidElementId;
            public string FloorName { get; set; } = string.Empty;
            public string LevelName { get; set; } = string.Empty;
            public double BottomElevationFt { get; set; }
            public double TopElevationFt { get; set; }
            public double CenterElevationFt => (BottomElevationFt + TopElevationFt) * 0.5;
            public bool ContainsCandidateXY { get; set; }
            public double HorizontalDistanceFt { get; set; }
            public bool IsRayHit { get; set; }
            public bool IsStructural { get; set; }
            public bool IsLink { get; set; }
        }
    }
}
