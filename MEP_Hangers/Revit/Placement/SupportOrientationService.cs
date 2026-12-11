using System;
using Autodesk.Revit.DB;

namespace MEP_Hangers.Revit.Placement
{
    /// <summary>
    /// Service dedicated to calculating precise support orientation and coordinate frame
    /// transformations derived directly from actual MEP run directions.
    /// 
    /// Orientation Rules:
    /// 1. Run along Y (0, 1, 0) -> Transverse support bar must run along X (1, 0, 0).
    /// 2. Run along X (1, 0, 0) -> Transverse support bar must run along Y (0, 1, 0).
    /// 3. Arbitrary angles: Transverse vector is perpendicular in plan (-alongY, alongX, 0).
    /// 4. Sloped runs: Evaluated via horizontal projection with slope gradient preserved.
    /// 5. Vertical pipes: Handled separately without arbitrary planar rotation.
    /// 6. Family axis: Detects whether family bearer is modelled along local X or local Y.
    /// </summary>
    public static class SupportOrientationService
    {
        /// <summary>
        /// Calculates the planar rotation angle (in radians) around the Z-axis required to align
        /// the family's transverse bearer channel perpendicular to the MEP run direction.
        /// </summary>
        public static double CalculateTargetRotationAngle(
            XYZ mepRunDir,
            bool channelIsAlongY,
            bool isVertical,
            bool rotate90Degrees = true,
            double customRotationDeg = 0.0)
        {
            if (isVertical || mepRunDir == null || Math.Abs(mepRunDir.Z) > 0.99)
            {
                return 0.0;
            }

            XYZ alongHoriz = new XYZ(mepRunDir.X, mepRunDir.Y, 0.0);
            if (alongHoriz.IsZeroLength()) alongHoriz = XYZ.BasisX;
            alongHoriz = alongHoriz.Normalize();

            // Perpendicular transverse unit vector in plan (90 deg CCW: (-alongHoriz.Y, alongHoriz.X, 0))
            XYZ perpHoriz = new XYZ(-alongHoriz.Y, alongHoriz.X, 0.0).Normalize();

            double angle;
            if (!channelIsAlongY)
            {
                // Family channel spans along local X.
                // We rotate local X to align with perpHoriz:
                angle = Math.Atan2(perpHoriz.Y, perpHoriz.X);
            }
            else
            {
                // Family channel spans along local Y.
                // Local Y is at +90 deg from local X in family space.
                // Rotating local X by angle makes local Y point along: Atan2(Y, X) - PI/2
                angle = Math.Atan2(perpHoriz.Y, perpHoriz.X) - (Math.PI / 2.0);
            }

            if (rotate90Degrees) angle += (Math.PI / 2.0);
            if (customRotationDeg != 0.0) angle += (customRotationDeg * Math.PI / 180.0);

            // Normalize angle to [-PI, PI]
            while (angle > Math.PI) angle -= 2.0 * Math.PI;
            while (angle < -Math.PI) angle += 2.0 * Math.PI;

            return angle;
        }

        /// <summary>
        /// Returns the transverse unit vector (perpendicular to MEP run in plan).
        /// For run along X -> returns (0, 1, 0)
        /// For run along Y -> returns (-1, 0, 0)
        /// </summary>
        public static XYZ GetTransverseVector(XYZ mepRunDir)
        {
            if (mepRunDir == null || Math.Abs(mepRunDir.Z) > 0.99) return XYZ.BasisY;
            XYZ alongHoriz = new XYZ(mepRunDir.X, mepRunDir.Y, 0.0);
            if (alongHoriz.IsZeroLength()) return XYZ.BasisY;
            alongHoriz = alongHoriz.Normalize();
            return new XYZ(-alongHoriz.Y, alongHoriz.X, 0.0).Normalize();
        }

        /// <summary>
        /// Transforms a local family-space offset vector into world coordinates
        /// by applying the 2D rotation angle around Z.
        /// </summary>
        public static XYZ TransformOffsetToWorld(XYZ localOffset, double rotationAngle)
        {
            if (localOffset == null || localOffset.IsZeroLength()) return XYZ.Zero;
            double cos = Math.Cos(rotationAngle);
            double sin = Math.Sin(rotationAngle);
            double worldX = (localOffset.X * cos) - (localOffset.Y * sin);
            double worldY = (localOffset.X * sin) + (localOffset.Y * cos);
            return new XYZ(worldX, worldY, localOffset.Z);
        }
    }
}
