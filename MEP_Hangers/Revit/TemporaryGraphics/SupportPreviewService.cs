using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Revit.TemporaryGraphics
{
    public class SupportPreviewService : ISupportPreviewService
    {
        private static readonly List<ElementId> ActivePreviewIds = new();

        public void UpdatePreview(Document doc, List<SupportCandidate> candidates)
        {
            ClearPreview(doc);
            if (candidates.Count == 0) return;

            using (Transaction trans = new Transaction(doc, "Generate Hanger Preview"))
            {
                trans.Start();
                foreach (var candidate in candidates)
                {
                    try
                    {
                        var solids = CreatePreviewSolids(candidate);
                        if (solids.Count == 0) continue;

                        DirectShape ds = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
                        ds.SetShape(solids);
                        ds.Name = $"Hanger_Preview_{candidate.SupportId}";
                        ActivePreviewIds.Add(ds.Id);
                    }
                    catch { }
                }
                trans.Commit();
            }
        }

        public void ClearPreview(Document doc)
        {
            if (ActivePreviewIds.Count == 0) return;
            using (Transaction trans = new Transaction(doc, "Clear Hanger Preview"))
            {
                trans.Start();
                foreach (var id in ActivePreviewIds)
                    if (doc.GetElement(id) != null)
                        doc.Delete(id);
                ActivePreviewIds.Clear();
                trans.Commit();
            }
        }

        // ─── helpers ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Build a closed CurveLoop from a list of XYZ points (last auto-closes to first).
        /// </summary>
        private static CurveLoop PolyLoop(IList<XYZ> pts)
        {
            var loop = new CurveLoop();
            for (int i = 0; i < pts.Count; i++)
            {
                XYZ a = pts[i];
                XYZ b = pts[(i + 1) % pts.Count];
                if (a.DistanceTo(b) < 1e-6) continue;
                loop.Append(Line.CreateBound(a, b));
            }
            return loop;
        }

        /// <summary>
        /// Create a disc cross-section loop (full circle, polygon approx) at <paramref name="centre"/>
        /// in the plane defined by <paramref name="u"/> and <paramref name="v"/>.
        /// </summary>
        private static CurveLoop CircleLoop(XYZ centre, double radius, XYZ u, XYZ v, int segs = 16)
        {
            var pts = new List<XYZ>(segs);
            for (int i = 0; i < segs; i++)
            {
                double a = 2 * Math.PI * i / segs;
                pts.Add(centre + u * (Math.Cos(a) * radius) + v * (Math.Sin(a) * radius));
            }
            return PolyLoop(pts);
        }

        /// <summary>
        /// Creates a thick bottom-half-ring (saddle / cradle) profile loop centred at
        /// <paramref name="clampCentre"/> in the perpDir / Z plane.
        /// The arc runs from angle π to 2π (i.e. the LOWER semicircle),
        /// so the profile dips below the pipe centre — exactly like image 2.
        ///
        /// Point formula at angle θ:
        ///   P(θ) = clampCentre  +  cos(θ) * perpDir  +  sin(θ) * BasisZ
        /// At θ = 3π/2  →  sin = −1  →  dips in −Z direction (downward).
        /// </summary>
        private static CurveLoop SaddleLoop(XYZ clampCentre,
                                             double innerR, double outerR,
                                             XYZ perpDir, int segs = 14)
        {
            var pts = new List<XYZ>();

            // Inner arc:  π  →  2π  (left to right, going DOWN through bottom)
            for (int i = 0; i <= segs; i++)
            {
                double angle = Math.PI + (i * Math.PI / segs);
                pts.Add(clampCentre
                        + perpDir * (Math.Cos(angle) * innerR)
                        + XYZ.BasisZ * (Math.Sin(angle) * innerR));
            }

            // Outer arc:  2π  →  π  (right to left, going back UP — reversed order)
            for (int i = segs; i >= 0; i--)
            {
                double angle = Math.PI + (i * Math.PI / segs);
                pts.Add(clampCentre
                        + perpDir * (Math.Cos(angle) * outerR)
                        + XYZ.BasisZ * (Math.Sin(angle) * outerR));
            }

            return PolyLoop(pts);
        }

        // ─── main geometry builder ────────────────────────────────────────────────

        private List<GeometryObject> CreatePreviewSolids(SupportCandidate candidate)
        {
            var geomList = new List<GeometryObject>();

            try
            {
                XYZ centre = candidate.Position;

                XYZ mepDir = candidate.MepDirection ?? candidate.Direction ?? XYZ.BasisX;
                if (mepDir.IsZeroLength()) mepDir = XYZ.BasisX;
                XYZ along = new XYZ(mepDir.X, mepDir.Y, 0.0).Normalize(); // pipe direction (horizontal component)
                XYZ perp  = new XYZ(-along.Y, along.X, 0.0);               // transverse (perpendicular in plan)
                if (perp.IsZeroLength()) perp = XYZ.BasisY;

                double spanFt        = (candidate.EffectiveWidthMm > 0 ? candidate.EffectiveWidthMm : 600.0) / 304.8;
                double halfSpan      = spanFt * 0.5;
                double extrudeFt     = 0.18;   // ~55 mm slice along pipe axis (clamp width)
                double channelHtFt   = 0.13;   // ~40 mm bearer channel height
                double clampThickFt  = 0.020;  // ~6 mm clamp bar thickness

                // ═══════════════════════════════════════════════════════════════
                // 1. BEARER CHANNEL  (horizontal box, full group span)
                // ═══════════════════════════════════════════════════════════════
                XYZ c1 = centre - perp * halfSpan - along * extrudeFt * 0.5;
                XYZ c2 = centre + perp * halfSpan - along * extrudeFt * 0.5;
                XYZ c3 = centre + perp * halfSpan + along * extrudeFt * 0.5;
                XYZ c4 = centre - perp * halfSpan + along * extrudeFt * 0.5;

                try
                {
                    Solid ch = GeometryCreationUtilities.CreateExtrusionGeometry(
                        new List<CurveLoop> { PolyLoop(new[] { c1, c2, c3, c4 }) },
                        XYZ.BasisZ, channelHtFt);
                    geomList.Add(ch);
                }
                catch { }

                // ═══════════════════════════════════════════════════════════════
                // 2. SUSPENSION RODS  (vertical cylinders from channel top to slab)
                // ═══════════════════════════════════════════════════════════════
                if (candidate.SlabId != ElementId.InvalidElementId && candidate.RodLengthMm > 0)
                {
                    double rodR   = 0.025; // ~15 mm diameter rod
                    double rodLen = candidate.RodLengthMm / 304.8;
                    double rodOffset = (candidate.RodCentersSpanMm > 0
                                        ? candidate.RodCentersSpanMm / 304.8
                                        : Math.Max(0.15, spanFt - 0.15)) * 0.5;

                    XYZ rodBase = centre + XYZ.BasisZ * channelHtFt;

                    IEnumerable<XYZ> rodCentres = (candidate.IsChilledWaterGroup || candidate.EffectiveWidthMm > 400)
                        ? new[] { rodBase - perp * rodOffset, rodBase + perp * rodOffset }
                        : new[] { rodBase };

                    foreach (XYZ rc in rodCentres)
                    {
                        try
                        {
                            Solid rod = GeometryCreationUtilities.CreateExtrusionGeometry(
                                new List<CurveLoop> { CircleLoop(rc, rodR, XYZ.BasisX, XYZ.BasisY) },
                                XYZ.BasisZ, rodLen);
                            geomList.Add(rod);
                        }
                        catch { }
                    }
                }

                // ═══════════════════════════════════════════════════════════════
                // 3. SADDLE / CRADLE CLAMPS  — IMAGE 2 STYLE
                //
                //  ┌─────────────────────────────────────────────────────────┐
                //  │  Each pipe RESTS ON TOP of the bearer channel.          │
                //  │  The saddle clamp wraps around the BOTTOM half of the   │
                //  │  pipe (lower semicircle), with its two legs going        │
                //  │  through the channel below.                             │
                //  │                                                         │
                //  │       ●  ← pipe centre (above channel top by R_ring)   │
                //  │      ╰╮╯  ← saddle arc (π → 2π, dips downward)        │
                //  │      │ │  ← legs drop to channel base                  │
                //  │  ════╧═╧════  ← bearer channel                         │
                //  └─────────────────────────────────────────────────────────┘
                // ═══════════════════════════════════════════════════════════════
                if (candidate.PipeCenterPoints != null && candidate.PipeCenterPoints.Count > 0)
                {
                    double channelTopZ = centre.Z + channelHtFt;

                    for (int i = 0; i < candidate.PipeCenterPoints.Count; i++)
                    {
                        XYZ pipeModelPt = candidate.PipeCenterPoints[i];

                        // ── ring dimensions ──────────────────────────────────────
                        double innerRadMm = (candidate.RingInnerRadiiMm != null && candidate.RingInnerRadiiMm.Count > i)
                            ? candidate.RingInnerRadiiMm[i]
                            : ((candidate.PipeDiametersMm != null && candidate.PipeDiametersMm.Count > i
                                ? candidate.PipeDiametersMm[i] : 100.0) / 2.0) + 0.5;

                        double iR = innerRadMm / 304.8;   // inner radius in feet
                        double oR = iR + clampThickFt;    // outer radius in feet

                        // ── pipe centre sits one iR above the channel top ────────
                        // (bottom of pipe tangent is flush with channel flange)
                        double pipeCentreZ = channelTopZ + iR;
                        XYZ clampCentre    = new XYZ(pipeModelPt.X, pipeModelPt.Y, pipeCentreZ);

                        // ── SADDLE ARC BODY (half-ring solid) ────────────────────
                        // Profile: bottom-half ring (π→2π) approximated as polygon
                        // Extrusion direction: along pipe axis, CENTERED on the pipe point
                        try
                        {
                            XYZ profileCentre = clampCentre - along * (extrudeFt * 0.5);
                            CurveLoop saddle = SaddleLoop(profileCentre, iR, oR, perp);
                            Solid saddleSolid = GeometryCreationUtilities.CreateExtrusionGeometry(
                                new List<CurveLoop> { saddle }, along, extrudeFt);
                            geomList.Add(saddleSolid);
                        }
                        catch { }

                        // ── CLAMP LEGS (drop from pipe tangent to channel base) ──
                        // Each leg is a thin rectangular box at ±iR in perp direction,
                        // dropping from pipeCentreZ down to centre.Z
                        double legDropFt = pipeCentreZ - centre.Z;  // = iR + channelHtFt
                        double legWFt    = clampThickFt;             // leg thickness

                        foreach (int sign in new[] { -1, 1 })
                        {
                            // Leg centreline sits at ±iR along perp
                            // (at the tangent point of the inner arc)
                            double tCentre = sign * iR;
                            double tMin    = tCentre - legWFt * 0.5;

                            XYZ lBase = new XYZ(clampCentre.X, clampCentre.Y, centre.Z);

                            XYZ l1 = lBase + perp * tMin          - along * extrudeFt * 0.5;
                            XYZ l2 = lBase + perp * (tMin + legWFt) - along * extrudeFt * 0.5;
                            XYZ l3 = l2    + along * extrudeFt;
                            XYZ l4 = l1    + along * extrudeFt;

                            try
                            {
                                Solid leg = GeometryCreationUtilities.CreateExtrusionGeometry(
                                    new List<CurveLoop> { PolyLoop(new[] { l1, l2, l3, l4 }) },
                                    XYZ.BasisZ, legDropFt);
                                geomList.Add(leg);
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            return geomList;
        }
    }
}
