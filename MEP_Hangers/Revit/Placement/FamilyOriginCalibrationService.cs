using System;
using Autodesk.Revit.DB;

namespace MEP_Hangers.Revit.Placement
{
    /// <summary>
    /// Geometric calibration data extracted from a Revit support FamilySymbol.
    /// Captures intrinsic origin offsets, bounding extents, and channel orientation.
    /// </summary>
    public class FamilyCalibrationData
    {
        public bool OriginIsAtCenterline { get; set; }
        public bool OriginIsAtRodTop { get; set; }
        public bool ChannelIsAlongY { get; set; }
        public double FamilyMinZ { get; set; }
        public double FamilyMaxZ { get; set; }
        public double FamilyHeight => Math.Max(0.0, FamilyMaxZ - FamilyMinZ);
        public double FamilyWidth { get; set; }
        public double FamilyDepth { get; set; }
        public XYZ FamilyOriginOffsetInFamily { get; set; } = XYZ.Zero;
    }

    /// <summary>
    /// Service that inspects the actual 3D geometry of a support FamilySymbol to calibrate
    /// its true insertion origin relative to its visible bearer channel and rod connections.
    /// Never assumes the insertion origin equals the geometric center.
    /// </summary>
    public static class FamilyOriginCalibrationService
    {
        public static FamilyCalibrationData CalibrateFamilySymbol(FamilySymbol symbol)
        {
            var data = new FamilyCalibrationData();
            if (symbol == null) return data;

            // 1. Category heuristics: Pipe/Duct Accessories are typically centerline-origin
            if (symbol.Category != null)
            {
                long catId = symbol.Category.Id.GetIdValue();
                if (catId == (long)BuiltInCategory.OST_PipeAccessory ||
                    catId == (long)BuiltInCategory.OST_DuctAccessory)
                {
                    data.OriginIsAtCenterline = true;
                }
            }

            try
            {
                Options opt = new Options { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = false };
                GeometryElement? geom = symbol.get_Geometry(opt);
                if (geom == null) return data;

                double minX = double.MaxValue, maxX = double.MinValue;
                double minY = double.MaxValue, maxY = double.MinValue;
                double minZ = double.MaxValue, maxZ = double.MinValue;
                bool found = false;

                void AccumulateBoundingBox(BoundingBoxXYZ bb, Transform? transform = null)
                {
                    if (bb == null) return;
                    XYZ[] corners = new XYZ[8]
                    {
                        new XYZ(bb.Min.X, bb.Min.Y, bb.Min.Z),
                        new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z),
                        new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z),
                        new XYZ(bb.Max.X, bb.Max.Y, bb.Min.Z),
                        new XYZ(bb.Min.X, bb.Min.Y, bb.Max.Z),
                        new XYZ(bb.Max.X, bb.Min.Y, bb.Max.Z),
                        new XYZ(bb.Min.X, bb.Max.Y, bb.Max.Z),
                        new XYZ(bb.Max.X, bb.Max.Y, bb.Max.Z),
                    };
                    foreach (var pt in corners)
                    {
                        XYZ tPt = transform != null ? transform.OfPoint(pt) : pt;
                        minX = Math.Min(minX, tPt.X); maxX = Math.Max(maxX, tPt.X);
                        minY = Math.Min(minY, tPt.Y); maxY = Math.Max(maxY, tPt.Y);
                        minZ = Math.Min(minZ, tPt.Z); maxZ = Math.Max(maxZ, tPt.Z);
                    }
                    found = true;
                }

                foreach (GeometryObject obj in geom)
                {
                    if (obj is Solid solid && solid.Volume > 1e-9)
                    {
                        AccumulateBoundingBox(solid.GetBoundingBox());
                    }
                    else if (obj is GeometryInstance gi)
                    {
                        foreach (GeometryObject innerObj in gi.SymbolGeometry)
                        {
                            if (innerObj is Solid innerSolid && innerSolid.Volume > 1e-9)
                            {
                                AccumulateBoundingBox(innerSolid.GetBoundingBox(), gi.Transform);
                            }
                        }
                    }
                }

                if (!found) return data;

                data.FamilyMinZ = minZ;
                data.FamilyMaxZ = maxZ;

                double dx = maxX - minX;
                double dy = maxY - minY;
                double dz = maxZ - minZ;

                data.FamilyWidth = Math.Max(dx, dy);
                data.FamilyDepth = Math.Min(dx, dy);

                // 2. Channel Axis Detection: If Y extent > X extent * 1.2, channel is along family local Y
                if (dy > dx * 1.2)
                {
                    data.ChannelIsAlongY = true;
                }

                // 3. Origin Z Type Detection
                bool straddlesZero = minZ < -0.1 && maxZ > 0.1;
                bool symmetricAroundZ = straddlesZero && Math.Abs(Math.Abs(minZ) - Math.Abs(maxZ)) < (dz * 0.4);

                if (symmetricAroundZ)
                {
                    data.OriginIsAtCenterline = true;
                }
                else if (maxZ <= 0.15 && minZ < -0.3)
                {
                    // Origin is at top of suspension rods (ceiling attachment plane)
                    data.OriginIsAtRodTop = true;
                    data.OriginIsAtCenterline = false;
                }
                else if (straddlesZero && maxZ > 0.3 && minZ > -0.3)
                {
                    data.OriginIsAtCenterline = false;
                }
                else if (minZ < -0.05 && maxZ < 0.05)
                {
                    data.OriginIsAtCenterline = false;
                }

                // 4. Geometric Center in local family space
                double centerX = (minX + maxX) * 0.5;
                double centerY = (minY + maxY) * 0.5;
                double centerZ = (minZ + maxZ) * 0.5;

                // For the bearer channel, the center XY offset in family space is:
                data.FamilyOriginOffsetInFamily = new XYZ(centerX, centerY, centerZ);
            }
            catch { }

            return data;
        }
    }
}
