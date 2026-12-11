using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Analysis
{
    public class ClashDetector : IClashDetectionService
    {
        public List<ClashResult> CheckClashes(Document doc, List<SupportCandidate> candidates, List<MepElementInfo> selectedMepElements, SupportRule rule)
        {
            var clashes = new List<ClashResult>();
            int serialCounter = 1;

            var excludedElementIds = new HashSet<ElementId>(selectedMepElements.Select(e => e.ElementId));

            // Categories to test against
            var targetCategories = new[]
            {
                BuiltInCategory.OST_PipeCurves,
                BuiltInCategory.OST_DuctCurves,
                BuiltInCategory.OST_CableTray,
                BuiltInCategory.OST_MechanicalEquipment,
                BuiltInCategory.OST_PipeAccessory,
                BuiltInCategory.OST_DuctAccessory,
                BuiltInCategory.OST_StructuralFraming,
                BuiltInCategory.OST_StructuralColumns
            };

            var categoryFilter = new ElementMulticategoryFilter(targetCategories);
            var potentialElements = new FilteredElementCollector(doc)
                .WherePasses(categoryFilter)
                .WhereElementIsNotElementType()
                .Where(e => !excludedElementIds.Contains(e.Id))
                .ToList();

            foreach (var candidate in candidates)
            {
                candidate.Clashes.Clear();
                if (candidate.Status == SupportStatus.NoSlabFound) continue;

                // Create geometric solid representing candidate support (hanger + rod cylinder)
                Solid? hangerSolid = CreateCandidateSolid(candidate, rule);
                if (hangerSolid == null) continue;

                BoundingBoxXYZ candidateBBox = hangerSolid.GetBoundingBox();
                Transform transform = candidateBBox.Transform;
                XYZ minPt = transform.OfPoint(candidateBBox.Min);
                XYZ maxPt = transform.OfPoint(candidateBBox.Max);

                Outline candidateOutline = new Outline(
                    new XYZ(Math.Min(minPt.X, maxPt.X), Math.Min(minPt.Y, maxPt.Y), Math.Min(minPt.Z, maxPt.Z)),
                    new XYZ(Math.Max(minPt.X, maxPt.X), Math.Max(minPt.Y, maxPt.Y), Math.Max(minPt.Z, maxPt.Z))
                );

                foreach (var elem in potentialElements)
                {
                    BoundingBoxXYZ elemBBox = elem.get_BoundingBox(null);
                    if (elemBBox == null) continue;

                    Outline elemOutline = new Outline(elemBBox.Min, elemBBox.Max);
                    if (!candidateOutline.Intersects(elemOutline, 0.01)) continue;

                    // Perform exact solid intersection test
                    bool intersectsSolid = CheckSolidIntersection(elem, hangerSolid);
                    if (intersectsSolid)
                    {
                        var clashResult = new ClashResult
                        {
                            SerialNumber = serialCounter++,
                            SupportId = candidate.SupportId,
                            MepElementId = candidate.MepElementId,
                            MepCategory = candidate.MepCategory,
                            ClashElementId = elem.Id,
                            ClashWithCategory = elem.Category?.Name ?? "Model Element",
                            ClashElementName = elem.Name,
                            ClashStatus = ClashStatus.Clash,
                            ElevationMm = candidate.ElevationMm,
                            DistanceMm = 0,
                            Description = $"Clash detected with {elem.Category?.Name} (ID: {elem.Id})"
                        };

                        candidate.Clashes.Add(clashResult);
                        candidate.ClashStatus = ClashStatus.Clash;
                        if (candidate.Status != SupportStatus.NoSlabFound)
                        {
                            candidate.Status = SupportStatus.Clash;
                        }

                        clashes.Add(clashResult);
                    }
                }
            }

            return clashes;
        }

        private Solid? CreateCandidateSolid(SupportCandidate candidate, SupportRule rule)
        {
            try
            {
                XYZ center = candidate.Position;

                // ---------- Determine the effective MEP cross-section dimensions ----------
                // Use the effective (insulation-inclusive) dimensions carried by the candidate.
                // Fall back to a modest default so old candidates without dimensions still work.
                double halfWidthFt;
                double halfHeightFt;

                if (candidate.EffectiveDiameterMm > 0)
                {
                    // Round pipe or round duct
                    halfWidthFt = (candidate.EffectiveDiameterMm / 2.0) / 304.8;
                    halfHeightFt = halfWidthFt;
                }
                else if (candidate.EffectiveWidthMm > 0 || candidate.EffectiveHeightMm > 0)
                {
                    // Rectangular tray or rectangular duct
                    halfWidthFt = Math.Max(candidate.EffectiveWidthMm / 2.0, 50.0) / 304.8;
                    halfHeightFt = Math.Max(candidate.EffectiveHeightMm / 2.0, 50.0) / 304.8;
                }
                else
                {
                    // Fallback: ~200 mm half-span
                    halfWidthFt = 200.0 / 304.8 / 2.0;
                    halfHeightFt = halfWidthFt;
                }

                // Rod height from MEP centre up to slab
                double rodHeightFt = candidate.RodLengthMm > 0
                    ? candidate.RodLengthMm / 304.8
                    : 1.0;
                if (rodHeightFt <= 0) rodHeightFt = 1.0;

                // ---------- Build local coordinate frame perpendicular to MEP run ----------
                // For a horizontal element running along 'mepDir', the cross-section lies in
                // the plane perpendicular to mepDir.  We want the solid to span across the
                // element (perpendicular in XY) and extend upward for the rod length.
                XYZ mepDir = candidate.MepDirection ?? candidate.Direction;
                if (mepDir == null || mepDir.IsZeroLength()) mepDir = XYZ.BasisX;

                // Cross direction in the horizontal plane (perpendicular to MEP run)
                XYZ crossDir;
                if (candidate.IsVertical)
                {
                    // Vertical element: support spans horizontally — use global X as cross
                    crossDir = XYZ.BasisX;
                }
                else
                {
                    // Horizontal element: cross direction = rotate MEP run 90° in XY plane
                    crossDir = new XYZ(-mepDir.Y, mepDir.X, 0).Normalize();
                    if (crossDir.IsZeroLength()) crossDir = XYZ.BasisX;
                }

                // Extrusion direction: upward for horizontal elements, outward for vertical
                XYZ extrusionDir = candidate.IsVertical ? crossDir : XYZ.BasisZ;

                // ---------- Build rectangular cross-section loop ----------
                // The loop lies in the plane defined by crossDir and (for horizontal) the
                // MEP's UpDirection, centred on the MEP centreline point.
                XYZ upDir = candidate.IsVertical ? XYZ.BasisZ : (candidate.UpDirection ?? XYZ.BasisZ);

                XYZ p0 = center + (crossDir * -halfWidthFt) + (upDir * -halfHeightFt);
                XYZ p1 = center + (crossDir *  halfWidthFt) + (upDir * -halfHeightFt);
                XYZ p2 = center + (crossDir *  halfWidthFt) + (upDir *  halfHeightFt);
                XYZ p3 = center + (crossDir * -halfWidthFt) + (upDir *  halfHeightFt);

                CurveLoop sectionLoop = new CurveLoop();
                sectionLoop.Append(Line.CreateBound(p0, p1));
                sectionLoop.Append(Line.CreateBound(p1, p2));
                sectionLoop.Append(Line.CreateBound(p2, p3));
                sectionLoop.Append(Line.CreateBound(p3, p0));

                Solid boundSolid = GeometryCreationUtilities.CreateExtrusionGeometry(
                    new List<CurveLoop> { sectionLoop },
                    extrusionDir,
                    rodHeightFt
                );

                return boundSolid;
            }
            catch
            {
                return null;
            }
        }


        private bool CheckSolidIntersection(Element element, Solid toolSolid)
        {
            try
            {
                Options opt = new Options { ComputeReferences = false, DetailLevel = ViewDetailLevel.Medium };
                GeometryElement geomElem = element.get_Geometry(opt);
                if (geomElem == null) return false;

                foreach (GeometryObject obj in geomElem)
                {
                    if (obj is Solid s && s.Volume > 0)
                    {
                        try
                        {
                            Solid intersection = BooleanOperationsUtils.ExecuteBooleanOperation(
                                toolSolid, s, BooleanOperationsType.Intersect
                            );
                            if (intersection != null && intersection.Volume > 1e-6)
                            {
                                return true;
                            }
                        }
                        catch
                        {
                            // Fall back to bounding box intersection
                            return true;
                        }
                    }
                }
            }
            catch
            {
                // Fall back
            }

            return false;
        }
    }
}
