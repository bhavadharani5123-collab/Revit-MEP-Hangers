using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Revit.Placement
{
    /// <summary>
    /// Independent coordinate calculation and safety validation for MEP hanger placement.
    /// Calculates MEP centerline, bottom contact, geometric support center, and final
    /// rotated family insertion XYZ independently.
    /// </summary>
    public class SupportPlacementCalculatorResult
    {
        public XYZ MepCenterlineXYZ { get; set; } = XYZ.Zero;
        public XYZ MepBottomContactXYZ { get; set; } = XYZ.Zero;
        public XYZ SupportGeometricCenterXYZ { get; set; } = XYZ.Zero;
        public XYZ FinalInsertionXYZ { get; set; } = XYZ.Zero;
        public double TargetRotationAngleRad { get; set; }
        public XYZ TransverseDirection { get; set; } = XYZ.BasisY;
        public List<XYZ> RodConnectionPoints { get; set; } = new();
        public XYZ StructuralHostConnectionXYZ { get; set; } = XYZ.Zero;
        public bool IsValid { get; set; } = true;
        public string DiagnosticMessage { get; set; } = string.Empty;
    }

    public static class SupportPlacementCalculator
    {
        /// <summary>
        /// Calculates all required 3D placement points independently, calibrating for family origin offset
        /// and orientation transformation.
        /// </summary>
        public static SupportPlacementCalculatorResult CalculatePlacementPoints(
            SupportCandidate candidate,
            FamilyCalibrationData calibration,
            SupportRule rule)
        {
            var result = new SupportPlacementCalculatorResult();

            // 1. MEP Centerline XYZ
            XYZ mepCenterPt = candidate.CenterlinePosition != XYZ.Zero
                ? candidate.CenterlinePosition
                : candidate.Position;
            XYZ mepBottomPt = candidate.Position != XYZ.Zero
                ? candidate.Position
                : candidate.CenterlinePosition;

            // Guard against inverted vector math: bottom must never be above centerline
            if (mepBottomPt.Z > mepCenterPt.Z + 0.001)
            {
                (mepCenterPt, mepBottomPt) = (mepBottomPt, mepCenterPt);
            }

            result.MepCenterlineXYZ = mepCenterPt;
            result.MepBottomContactXYZ = mepBottomPt;

            // 2. MEP Run Direction & Transverse Orientation
            XYZ mepRunDir = candidate.MepDirection ?? candidate.Direction;
            if (mepRunDir == null || mepRunDir.IsZeroLength()) mepRunDir = XYZ.BasisX;

            double targetAngle = SupportOrientationService.CalculateTargetRotationAngle(
                mepRunDir,
                calibration.ChannelIsAlongY,
                candidate.IsVertical,
                rule?.Rotate90Degrees ?? true,
                rule?.CustomRotationAngleDeg ?? 0.0);

            result.TargetRotationAngleRad = targetAngle;
            result.TransverseDirection = SupportOrientationService.GetTransverseVector(mepRunDir);

            // 3. Desired Support Geometric Center in World 3D Space
            // Where the visible bearer bar's center must sit:
            XYZ desiredGeometricCenter;
            if (calibration.OriginIsAtCenterline)
            {
                desiredGeometricCenter = mepCenterPt;
            }
            else
            {
                desiredGeometricCenter = mepBottomPt;
            }
            result.SupportGeometricCenterXYZ = desiredGeometricCenter;

            // 4. Final Family Insertion Point
            // The candidate position is already calculated to be centered horizontally on the MEP run
            // and at the exact bottom boundary (or centerline for centerline-origin families).
            double insertX = desiredGeometricCenter.X;
            double insertY = desiredGeometricCenter.Y;
            double insertZ = calibration.OriginIsAtCenterline ? mepCenterPt.Z : mepBottomPt.Z;

            result.FinalInsertionXYZ = new XYZ(insertX, insertY, insertZ);

            // 6. Rod Connection Points (at rodCenters / 2 along transverse axis)
            double rodSpanFt = (candidate.RodCentersSpanMm > 0 ? candidate.RodCentersSpanMm : (candidate.EffectiveWidthMm > 0 ? candidate.EffectiveWidthMm : 600.0)) / 304.8;
            double halfSpan = rodSpanFt * 0.5;
            XYZ rodLeft = desiredGeometricCenter - (result.TransverseDirection * halfSpan);
            XYZ rodRight = desiredGeometricCenter + (result.TransverseDirection * halfSpan);
            result.RodConnectionPoints.Add(rodLeft);
            result.RodConnectionPoints.Add(rodRight);

            // 7. Structural Host Connection XYZ
            if (candidate.SlabBottomElevationMm > 0)
            {
                double slabZFt = candidate.SlabBottomElevationMm / 304.8;
                result.StructuralHostConnectionXYZ = new XYZ(desiredGeometricCenter.X, desiredGeometricCenter.Y, slabZFt);
            }
            else
            {
                result.StructuralHostConnectionXYZ = desiredGeometricCenter + new XYZ(0, 0, (candidate.RodLengthMm > 0 ? candidate.RodLengthMm : 300.0) / 304.8);
            }

            return result;
        }

        /// <summary>
        /// Validates placement safety: compares intended support geometric center against
        /// actual placed instance position. Fails if drift exceeds tolerance.
        /// </summary>
        public static bool ValidatePlacementSafety(
            XYZ intendedSupportCenter,
            XYZ actualInstancePosition,
            double toleranceMm,
            out string errorMessage)
        {
            errorMessage = string.Empty;
            if (intendedSupportCenter == null || actualInstancePosition == null)
            {
                errorMessage = "Null coordinate reference during safety validation.";
                return false;
            }

            double distFt = intendedSupportCenter.DistanceTo(actualInstancePosition);
            double distMm = distFt * 304.8;

            if (distMm > toleranceMm)
            {
                errorMessage = $"Safety check failed: Actual position drifts by {distMm:F1} mm from expected center (tolerance: {toleranceMm:F1} mm).";
                return false;
            }

            return true;
        }
    }
}
