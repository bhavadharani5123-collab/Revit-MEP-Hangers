using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Interfaces;
using MEP_Hangers.Domain.Models;
using MEP_Hangers.Revit.ExtensibleStorage;
using MEP_Hangers.Revit.Floors;

namespace MEP_Hangers.Revit.Placement
{
    public class SupportPlacementService : ISupportPlacementService
    {
        private readonly IStructuralFloorService _floorService = new StructuralFloorService();
        public PlacementResult PlaceSupports(Document doc, List<SupportCandidate> candidates, SupportRule rule)
        {
            var result = new PlacementResult
            {
                TotalCalculated = candidates.Count
            };

            var processedMepIds = new HashSet<ElementId>();

            // Resolve target FamilySymbol
            FamilySymbol? targetSymbol = null;
            if (rule.CombineSymbolIdValue > 0 && candidates.Any(c => c.IsCombineGroup))
            {
                targetSymbol = doc.GetElement(rule.CombineSymbolIdValue.ToElementIdCompat()) as FamilySymbol;
            }
            if (targetSymbol == null && !string.IsNullOrWhiteSpace(rule.CombineTypeName) && candidates.Any(c => c.IsCombineGroup))
            {
                targetSymbol = new FilteredElementCollector(doc)
                    .OfClass(typeof(FamilySymbol))
                    .Cast<FamilySymbol>()
                    .FirstOrDefault(s => s.Name.Equals(rule.CombineTypeName, StringComparison.OrdinalIgnoreCase));
            }
            if (targetSymbol == null && rule.ChilledWaterSymbolIdValue > 0 && candidates.Any(c => c.IsChilledWaterGroup))
            {
                targetSymbol = doc.GetElement(rule.ChilledWaterSymbolIdValue.ToElementIdCompat()) as FamilySymbol;
            }
            if (targetSymbol == null && rule.SelectedSymbolIdValue > 0)
            {
                targetSymbol = doc.GetElement(rule.SelectedSymbolIdValue.ToElementIdCompat()) as FamilySymbol;
            }
            if (targetSymbol == null && !string.IsNullOrWhiteSpace(rule.ChilledWaterTypeName) && candidates.Any(c => c.IsChilledWaterGroup))
            {
                targetSymbol = new FilteredElementCollector(doc)
                    .OfClass(typeof(FamilySymbol))
                    .Cast<FamilySymbol>()
                    .FirstOrDefault(s => s.Name.Equals(rule.ChilledWaterTypeName, StringComparison.OrdinalIgnoreCase));
            }
            if (targetSymbol == null && !string.IsNullOrWhiteSpace(rule.SelectedTypeName))
            {
                targetSymbol = new FilteredElementCollector(doc)
                    .OfClass(typeof(FamilySymbol))
                    .Cast<FamilySymbol>()
                    .FirstOrDefault(s => s.Name.Equals(rule.SelectedTypeName, StringComparison.OrdinalIgnoreCase));
            }
            if (targetSymbol == null)
            {
                targetSymbol = new FilteredElementCollector(doc)
                    .OfClass(typeof(FamilySymbol))
                    .Cast<FamilySymbol>()
                    .FirstOrDefault(s => s.Category != null && 
                                        (s.Category.Name.IndexOf("Hanger", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         s.Category.Name.IndexOf("Generic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         s.Category.Name.IndexOf("Accessory", StringComparison.OrdinalIgnoreCase) >= 0));
            }

            using (Transaction trans = new Transaction(doc, "Place MEP Supports"))
            {
                trans.Start();

                if (targetSymbol != null && !targetSymbol.IsActive)
                {
                    targetSymbol.Activate();
                    doc.Regenerate();
                }

                foreach (var candidate in candidates)
                {
                    if (candidate.MepElementId != ElementId.InvalidElementId)
                    {
                        processedMepIds.Add(candidate.MepElementId);
                    }

                    if (candidate.ContainedPipeIds != null && candidate.ContainedPipeIds.Count > 0)
                    {
                        foreach (var pid in candidate.ContainedPipeIds) processedMepIds.Add(pid);
                    }

                    // Check clash skipping rule
                    if (candidate.Status == SupportStatus.Invalid)
                    {
                        result.TotalSkipped++;
                        result.Messages.Add($"Support {candidate.SupportId}: Skipped (Invalid placement: {string.Join("; ", candidate.Warnings)}).");
                        continue;
                    }

                    if (rule.SkipClashingSupports && (candidate.Status == SupportStatus.Clash || candidate.ClashStatus == ClashStatus.Clash))
                    {
                        result.TotalClashes++;
                        result.TotalSkipped++;
                        result.Messages.Add($"Support {candidate.SupportId}: Skipped (Clash detected).");
                        continue;
                    }

                    if (candidate.Status == SupportStatus.Warning)
                    {
                        result.TotalWarnings++;
                    }

                    FamilySymbol? symbol = null;
                    if (candidate.FamilySymbolId != ElementId.InvalidElementId)
                    {
                        symbol = doc.GetElement(candidate.FamilySymbolId) as FamilySymbol;
                    }
                    if (symbol == null)
                    {
                        symbol = targetSymbol;
                    }

                    if (symbol == null)
                    {
                        result.TotalSkipped++;
                        result.Messages.Add($"Support {candidate.SupportId}: Skipped (No valid FamilySymbol found).");
                        continue;
                    }


                    try
                    {
                        if (candidate.SlabBottomElevationMm <= 0 || candidate.SlabId == ElementId.InvalidElementId)
                        {
                            _floorService.DetectFloorAndCalculateRod(doc, candidate, rule);
                        }

                        if (!symbol.IsActive)
                        {
                            symbol.Activate();
                            doc.Regenerate();
                        }

                        bool originIsAtCenterline = false;
                        bool channelIsAlongY = false;
                        AnalyzeSymbolGeometry(symbol, out originIsAtCenterline, out channelIsAlongY, out _, out _, out _);

                        bool isSinglePipeClamp = candidate.MepCategory == MepCategory.Pipe
                                              && !candidate.IsCombineGroup
                                              && !candidate.IsChilledWaterGroup
                                              && originIsAtCenterline;

                        XYZ placePt = (isSinglePipeClamp && candidate.CenterlinePosition != XYZ.Zero)
                            ? candidate.CenterlinePosition
                            : (candidate.Position != XYZ.Zero ? candidate.Position : candidate.CenterlinePosition);

                        Level? level = null;
                        if (rule.TargetLevelIdValue > 0)
                        {
                            level = doc.GetElement(rule.TargetLevelIdValue.ToElementIdCompat()) as Level;
                        }

                        if (level == null && candidate.LevelId != ElementId.InvalidElementId)
                        {
                            level = doc.GetElement(candidate.LevelId) as Level;
                        }

                        if (level == null)
                        {
                            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
                            var realFloors = levels.Where(IsRealBuildingFloorLevel).ToList();
                            if (realFloors.Count == 0) realFloors = levels;
                            level = realFloors.Where(l => l.Elevation <= placePt.Z + 0.1).OrderByDescending(l => l.Elevation).FirstOrDefault()
                                 ?? realFloors.OrderBy(l => Math.Abs(l.Elevation - placePt.Z)).FirstOrDefault();
                        }

                        if (level == null && doc.ActiveView is ViewPlan vp && vp.GenLevel != null)
                        {
                            level = vp.GenLevel;
                        }

                        Element? mepHost = candidate.MepElementId != ElementId.InvalidElementId 
                            ? doc.GetElement(candidate.MepElementId) 
                            : null;

                        // Create family instance with comprehensive multi-strategy fallbacks
                        FamilyInstance? instance = null;
                        var strategyErrors = new List<string>();

                        // Strategy 1: Level-hosted with 3D coordinate
                        if (level != null)
                        {
                            try
                            {
                                instance = doc.Create.NewFamilyInstance(
                                    placePt,
                                    symbol,
                                    level,
                                    StructuralType.NonStructural
                                );
                            }
                            catch (Exception ex1) { strategyErrors.Add($"S1(Level): {ex1.Message}"); }
                        }

                        // Strategy 2: Unhosted 3D Point (Free-standing)
                        if (instance == null)
                        {
                            try
                            {
                                instance = doc.Create.NewFamilyInstance(
                                    placePt,
                                    symbol,
                                    StructuralType.NonStructural
                                );
                            }
                            catch (Exception ex2) { strategyErrors.Add($"S2(3D): {ex2.Message}"); }
                        }

                        // Strategy 3: WorkPlane-based on Level
                        if (instance == null && level != null)
                        {
                            try
                            {
                                instance = doc.Create.NewFamilyInstance(
                                    placePt,
                                    symbol,
                                    XYZ.BasisX,
                                    level,
                                    StructuralType.NonStructural
                                );
                            }
                            catch (Exception ex3) { strategyErrors.Add($"S3(WorkPlane-Level): {ex3.Message}"); }
                        }

                        // Strategy 4: MEP Element Hosted (with level)
                        if (instance == null && mepHost != null && level != null)
                        {
                            try
                            {
                                instance = doc.Create.NewFamilyInstance(
                                    placePt,
                                    symbol,
                                    mepHost,
                                    level,
                                    StructuralType.NonStructural
                                );
                            }
                            catch (Exception ex4) { strategyErrors.Add($"S4(MepHost-Level): {ex4.Message}"); }
                        }

                        // Strategy 5: MEP Element Hosted (direct)
                        if (instance == null && mepHost != null)
                        {
                            try
                            {
                                instance = doc.Create.NewFamilyInstance(
                                    placePt,
                                    symbol,
                                    mepHost,
                                    StructuralType.NonStructural
                                );
                            }
                            catch (Exception ex5) { strategyErrors.Add($"S5(MepHost): {ex5.Message}"); }
                        }

                        // Strategy 6: Active View / SketchPlane based
                        if (instance == null && doc.ActiveView != null)
                        {
                            try
                            {
                                instance = doc.Create.NewFamilyInstance(placePt, symbol, doc.ActiveView);
                            }
                            catch (Exception ex6) { strategyErrors.Add($"S6(View): {ex6.Message}"); }
                        }

                        // Strategy 7: Plan Flat Point (Z=0 on Level)
                        if (instance == null && level != null)
                        {
                            try
                            {
                                XYZ flatPt = new XYZ(placePt.X, placePt.Y, 0.0);
                                instance = doc.Create.NewFamilyInstance(flatPt, symbol, level, StructuralType.NonStructural);
                            }
                            catch (Exception ex7) { strategyErrors.Add($"S7(Flat): {ex7.Message}"); }
                        }

                        if (instance == null)
                        {
                            result.TotalSkipped++;
                            result.Messages.Add($"Support {candidate.SupportId}: All placement strategies failed. [{string.Join(" | ", strategyErrors)}]");
                            continue;
                        }

                        // Regenerate to establish instance in database
                        doc.Regenerate();

                        // 1. Set the instance elevation offset above its host level to match the MEP element's bottom boundary elevation
                        double targetOffsetFt = level != null ? (placePt.Z - level.Elevation) : placePt.Z;

                        if (candidate.DynamicParameters != null && candidate.DynamicParameters.Count > 0)
                        {
                            var userElevParam = candidate.DynamicParameters.FirstOrDefault(p =>
                                (p.Name.Equals("Offset from Host", StringComparison.OrdinalIgnoreCase) ||
                                 p.Name.Equals("Elevation from Level", StringComparison.OrdinalIgnoreCase) ||
                                 p.Name.Equals("Elevation", StringComparison.OrdinalIgnoreCase) ||
                                 p.Name.Equals("Offset", StringComparison.OrdinalIgnoreCase)) &&
                                p.IsModifiedByUser && p.IsDoubleType);

                            if (userElevParam != null)
                            {
                                targetOffsetFt = userElevParam.DisplayDoubleValue / 304.8;
                            }
                        }

                        Parameter? bipOffset = instance.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM)
                                            ?? instance.get_Parameter(BuiltInParameter.INSTANCE_ELEVATION_PARAM)
                                            ?? instance.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM)
                                            ?? instance.get_Parameter(BuiltInParameter.FAMILY_LEVEL_PARAM);

                        if (bipOffset != null && !bipOffset.IsReadOnly && bipOffset.StorageType == StorageType.Double)
                        {
                            bipOffset.Set(targetOffsetFt);
                        }

                        SetParameterValue(instance, targetOffsetFt, "Offset", "Elevation from Level", "Elevation", "Height Offset From Level", "Middle Elevation", "Offset from Host", "Base Offset", "Z Offset");
                        doc.Regenerate();

                        // 2. Set rotation around instance LocationPoint Z axis (perpendicular to MEP run + optional 90° toggle)
                        XYZ mepDir = candidate.MepDirection ?? candidate.Direction;
                        if (mepDir == null || mepDir.IsZeroLength()) mepDir = XYZ.BasisX;

                        double angle;
                        if (isSinglePipeClamp)
                        {
                            // For pipe clamps/clevis hangers, align clamp ring perpendicular to pipe axis by default
                            angle = SupportOrientationService.CalculateTargetRotationAngle(
                                mepDir,
                                channelIsAlongY,
                                candidate.IsVertical,
                                !rule.Rotate90Degrees,
                                rule.CustomRotationAngleDeg);
                        }
                        else
                        {
                            angle = Math.Atan2(mepDir.Y, mepDir.X) + (Math.PI / 2.0);
                            if (rule.Rotate90Degrees)
                            {
                                angle += (Math.PI / 2.0);
                            }
                            if (rule.CustomRotationAngleDeg != 0.0)
                            {
                                angle += (rule.CustomRotationAngleDeg * Math.PI / 180.0);
                            }
                        }

                        if (Math.Abs(angle) > 0.001)
                        {
                            try
                            {
                                XYZ rotPt = (instance.Location is LocationPoint lpRot) ? lpRot.Point : placePt;
                                Line axis = Line.CreateBound(rotPt, rotPt + XYZ.BasisZ);
                                ElementTransformUtils.RotateElement(doc, instance.Id, axis, angle);
                                doc.Regenerate();
                            }
                            catch { }
                        }

                        // 3. Assign parameters (Rod Length, Width, Height, Diameter, Offset, Elevation)
                        AssignParameters(instance, candidate, rule);
                        doc.Regenerate();

                        // 4. Centering: Ensure the support's physical center (rods / bearer channel) ALWAYS strictly coincides with the actual MEP centerline
                        CenterSupportOnMep(doc, instance, placePt, mepDir);

                        // 5. Final 3D Z Elevation Alignment
                        if (instance.Location is LocationPoint lpFinal)
                        {
                            double zDelta = placePt.Z - lpFinal.Point.Z;
                            if (Math.Abs(zDelta) > 0.001)
                            {
                                try
                                {
                                    ElementTransformUtils.MoveElement(doc, instance.Id, new XYZ(0, 0, zDelta));
                                    doc.Regenerate();
                                }
                                catch { }
                            }
                        }

                        // 6. Rod-to-Slab Geometry Verification & Correction
                        // After all parameter writes and Z-alignment, read the ACTUAL rod top geometry
                        // and correct the rod length so the top physically meets the slab underside.
                        if (candidate.SlabId != ElementId.InvalidElementId &&
                            !string.Equals(candidate.SlabName, "No Floor Found Above", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(candidate.SlabName, "N/A (Disabled)", StringComparison.OrdinalIgnoreCase))
                        {
                            string diagMsg = VerifyAndCorrectRodToSlab(doc, instance, candidate, rule, result);
                            if (!string.IsNullOrWhiteSpace(diagMsg))
                                result.Messages.Add(diagMsg);

                            // Re-center after rods are extended to full height so 2-rod trapezes center accurately
                            CenterSupportOnMep(doc, instance, placePt, mepDir);
                        }

                        // Tag instance with Extensible Storage
                        try
                        {
                            SupportSchemaManager.TagSupportInstance(instance, candidate.MepElementId, candidate.SupportId);
                        }
                        catch { }

                        candidate.PlacedInstanceId = instance.Id;
                        candidate.Status = SupportStatus.Placed;
                        result.TotalPlaced++;
                    }
                    catch (Exception ex)
                    {
                        result.TotalSkipped++;
                        result.Messages.Add($"Support {candidate.SupportId}: Exception during placement: {ex.Message}");
                    }
                }

                result.TotalProcessed = processedMepIds.Count > 0 ? processedMepIds.Count : candidates.Count;
                doc.Regenerate();
                trans.Commit();
            }

            return result;
        }

        /// <summary>
        /// Places temporary diagnostic DirectShape markers in the Revit model to visualize the
        /// support placement calculation results without placing actual support families.
        /// Markers are color-coded:
        ///   • Green sphere  = MEP centerline point at this station
        ///   • Red sphere    = Calculated support insertion point (worldInsertPt)
        ///   • Blue sphere   = MEP bottom boundary point
        /// All markers are labelled with the support ID and XYZ coordinates.
        /// Call doc.Delete(markerIds) to clear them.
        /// </summary>
        public List<ElementId> PlaceDiagnosticMarkers(Document doc, List<SupportCandidate> candidates, SupportRule rule)
        {
            var markerIds = new List<ElementId>();
            if (candidates.Count == 0) return markerIds;

            using (Transaction trans = new Transaction(doc, "MEP Hanger Diagnostic Markers"))
            {
                trans.Start();
                try
                {
                    var genericModelCat = new ElementId(BuiltInCategory.OST_GenericModel);

                    foreach (var candidate in candidates)
                    {
                        // Identify the target symbol for this candidate (same logic as PlaceSupports)
                        FamilySymbol? symbol = null;
                        if (candidate.FamilySymbolId != ElementId.InvalidElementId)
                            symbol = doc.GetElement(candidate.FamilySymbolId) as FamilySymbol;

                        // Determine insertion origin type and dimensions
                        bool originIsAtCenterline = false;
                        bool channelIsAlongY = false;
                        double familyMinZ = 0.0;
                        double familyMaxZ = 0.0;
                        if (symbol != null)
                            AnalyzeSymbolGeometry(symbol, out originIsAtCenterline, out channelIsAlongY, out familyMinZ, out familyMaxZ, out _);

                        XYZ mepCenterPt = candidate.CenterlinePosition != XYZ.Zero
                            ? candidate.CenterlinePosition : candidate.Position;
                        XYZ mepBottomPt = candidate.Position != XYZ.Zero
                            ? candidate.Position : candidate.CenterlinePosition;

                        if (mepBottomPt.Z > mepCenterPt.Z + 0.001)
                        {
                            (mepCenterPt, mepBottomPt) = (mepBottomPt, mepCenterPt);
                        }

                        XYZ worldInsertPt;
                        if (originIsAtCenterline)
                        {
                            worldInsertPt = mepCenterPt;
                        }
                        else if (familyMaxZ <= 0.15 && familyMinZ < -0.3)
                        {
                            worldInsertPt = new XYZ(mepBottomPt.X, mepBottomPt.Y, mepBottomPt.Z - familyMinZ);
                        }
                        else
                        {
                            worldInsertPt = mepBottomPt;
                        }

                        // Helper: create a small sphere at a 3D point
                        void AddSphere(XYZ center, double radiusFt, string label)
                        {
                            try
                            {
                                // Create a sphere solid via revolve
                                double r = radiusFt;
                                var profile = new CurveLoop();
                                // Half-circle arc
                                XYZ arcStart = center + new XYZ(-r, 0, 0);
                                XYZ arcEnd   = center + new XYZ( r, 0, 0);
                                XYZ arcMid   = center + new XYZ(0, 0, r);
                                Arc arc = Arc.Create(arcStart, arcEnd, arcMid);
                                Line closingLine = Line.CreateBound(arcEnd, arcStart);
                                profile.Append(arc);
                                profile.Append(closingLine);

                                Line revolveAxis = Line.CreateBound(center, center + XYZ.BasisZ);
                                Solid sphere = GeometryCreationUtilities.CreateRevolvedGeometry(
                                    new Frame(center, XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ),
                                    new[] { profile },
                                    0, 2 * Math.PI);

                                DirectShape ds = DirectShape.CreateElement(doc, genericModelCat);
                                ds.SetShape(new GeometryObject[] { sphere });
                                ds.Name = label;
                                markerIds.Add(ds.Id);
                            }
                            catch { }
                        }

                        double markerR = 0.05; // ~15mm radius sphere

                        // Green = MEP Centerline
                        AddSphere(mepCenterPt,   markerR, $"{candidate.SupportId}_Center_{mepCenterPt.X:F2},{mepCenterPt.Y:F2},{mepCenterPt.Z:F2}");
                        // Red = Insertion origin
                        AddSphere(worldInsertPt, markerR, $"{candidate.SupportId}_Insert_{worldInsertPt.X:F2},{worldInsertPt.Y:F2},{worldInsertPt.Z:F2}");
                        // Blue = MEP bottom boundary
                        if (!mepBottomPt.IsAlmostEqualTo(worldInsertPt))
                            AddSphere(mepBottomPt, markerR, $"{candidate.SupportId}_Bottom_{mepBottomPt.X:F2},{mepBottomPt.Y:F2},{mepBottomPt.Z:F2}");
                    }

                    trans.Commit();
                }
                catch
                {
                    trans.RollBack();
                }
            }

            return markerIds;
        }

        private void AssignParameters(FamilyInstance instance, SupportCandidate candidate, SupportRule? rule = null)
        {
            try
            {
                // 1. Rod Length: Equal across all rods and properly anchored
                // Determine whether physical slab was detected directly above
                bool hasSlab = candidate.SlabId != ElementId.InvalidElementId 
                            && (candidate.SlabTargetElevationMm > 0 || candidate.SlabBottomElevationMm > 0)
                            && !string.Equals(candidate.SlabName, "Level Reference (No Slab)", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(candidate.SlabName, "N/A (Disabled)", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(candidate.SlabName, "No Floor Found Above", StringComparison.OrdinalIgnoreCase);

                double targetRodLengthFeet;

                if (hasSlab && candidate.RodLengthMm > 0)
                {
                    targetRodLengthFeet = candidate.RodLengthMm / 304.8;
                }
                else if (candidate.SlabBottomElevationMm > 0)
                {
                    double diffFt = (candidate.SlabBottomElevationMm / 304.8) - candidate.Position.Z;
                    targetRodLengthFeet = diffFt > 0 ? diffFt : (100.0 / 304.8);
                }
                else
                {
                    // No physical slab detected: use user-entered UI values ONLY if explicitly modified by user
                    double uiRodMm = 0.0;
                    if (candidate.DynamicParameters != null && candidate.DynamicParameters.Count > 0)
                    {
                        var userRod = candidate.DynamicParameters.FirstOrDefault(p =>
                            p.IsModifiedByUser && p.IsDoubleType && IsRodLengthParameter(p.Name) && p.DisplayDoubleValue > 0);

                        if (userRod != null)
                        {
                            uiRodMm = userRod.DisplayDoubleValue;
                        }
                    }

                    if (uiRodMm > 0)
                    {
                        targetRodLengthFeet = uiRodMm / 304.8;
                    }
                    else if (candidate.RodLengthMm > 0)
                    {
                        targetRodLengthFeet = candidate.RodLengthMm / 304.8;
                    }
                    else
                    {
                        targetRodLengthFeet = 1.0;
                    }
                }

                if (rule != null && rule.EnableManualExtraRodHeight)
                {
                    targetRodLengthFeet += (rule.AdditionalRodHeightMm / 304.8);
                }

                // Apply target rod length to ALL rod parameters so Rod 1, Rod 2, etc. are GUARANTEED EQUAL
                SetAllRodLengthParameters(instance, targetRodLengthFeet);

                // 1b. Rod Top Elevation (Ceiling / Slab Connection) — always slab underside
                double slabBottomElevMm = candidate.SlabBottomElevationMm > 0
                    ? candidate.SlabBottomElevationMm
                    : (candidate.SlabTargetElevationMm > 0 ? candidate.SlabTargetElevationMm : 0);
                if (slabBottomElevMm > 0)
                {
                    double slabElevFeet = slabBottomElevMm / 304.8;
                    SetParameterValue(instance, slabElevFeet, 
                        "Rod Top Elevation", "Rod_Top_Elevation", "RodTopElevation", "Slab Elevation", "Structure Elevation");
                }

                // 1c. Rod Diameter
                if (candidate.RodDiameterMm > 0)
                {
                    double rodDiaFeet = candidate.RodDiameterMm / 304.8;
                    SetParameterValue(instance, rodDiaFeet,
                        "HANGER ROD DIA", "Hanger Rod Dia", "Hanger_Rod_Dia", "Rod Diameter", "Rod Dia", "ROD DIA", "Rod DIA");
                }

                // 1d. Bottom of Service (BOS) / Channel Elevations
                if (candidate.BottomBoundaryElevationMm != 0)
                {
                    double bosFeet = candidate.BottomBoundaryElevationMm / 304.8;
                    SetParameterValue(instance, bosFeet, 
                        "CHANNEL 1- BOS", "CHANNEL 1 - BOS", "CHANNEL 1_BOS", "Channel 1 - BOS", "Channel 1 BOS", 
                        "HANGER CHANNEL 1 - BOS", "HANGER CHANNEL 1- BOS", "BOS", "BOS Elevation", "Bottom of Service");
                }

                // 2. Trapeze / Bearer Channel Length, Rod Centers, Overhang, and Clearance (All Categories)
                double channelSpanMm = candidate.GroupSpanMm > 0 ? candidate.GroupSpanMm : candidate.EffectiveWidthMm;
                double overhangMm = candidate.ChannelOverhangMm > 0 ? candidate.ChannelOverhangMm : 20.0;
                double clearanceMm = candidate.PipeToRodClearanceMm > 0 ? candidate.PipeToRodClearanceMm : 10.0;
                double rodCentersMm = candidate.RodCentersSpanMm > 0 
                    ? candidate.RodCentersSpanMm 
                    : (channelSpanMm > (2.0 * overhangMm) ? channelSpanMm - (2.0 * overhangMm) : channelSpanMm);

                double channelSpanFeet = channelSpanMm / 304.8;
                double rodCentersFeet = rodCentersMm / 304.8;
                double overhangFeet = overhangMm / 304.8;
                double clearanceFeet = clearanceMm / 304.8;

                // 2a. Set Channel Length (Total overall width of bearer channel)
                string[] channelLengthParamNames = new[]
                {
                    "HANGER CHANNEL LENGTH", "HANGER_CHANNEL_LENGTH", "Hanger Channel Length",
                    "Channel Length", "Channel_Length", "Bearer Length", "Bearer_Length",
                    "Trapeze Length", "Trapeze_Length", "Frame Width", "Overall Width",
                    "Group Span", "Span", "Trapeze Span", "Support Width", "LENGTH", "Length"
                };
                bool channelLengthSet = SetParameterValue(instance, channelSpanFeet, channelLengthParamNames);

                // 2b. Set Rod Centers (Distance between suspension rods)
                string[] rodCentersParamNames = new[]
                {
                    "WIDTH", "Width", "Rod Centers", "Rod_Centers", "Rod Spacing", "Rod_Spacing",
                    "C-C Rods", "Rod Center to Center", "Trapeze Width", "Bearer Width",
                    "Tray Width", "Duct Width", "Cable Tray Width", "Tray_Width", "W"
                };
                bool rodCentersSet = SetParameterValue(instance, rodCentersFeet, rodCentersParamNames);

                // 2c. Fallback for single-width families:
                // If neither was set, fallback to setting WIDTH or Length to full channel width
                if (!channelLengthSet && !rodCentersSet)
                {
                    SetParameterValue(instance, channelSpanFeet, "WIDTH", "Width", "Span", "Length", "W");
                }

                // 2d. Set Overhang
                string[] overhangParamNames = new[]
                {
                    "Overhang", "Channel Overhang", "Channel_Overhang", "Beam Overhang", "Extension", "Rod to End", "Rod_to_End"
                };
                SetParameterValue(instance, overhangFeet, overhangParamNames);

                // 2e. Set Rod-to-Service Clearance
                string[] clearanceParamNames = new[]
                {
                    "Rod-to-Service Clearance", "Pipe to Rod Clearance", "Pipe_Rod_Clearance", "Side Clearance", "Rod Clearance", "Clearance"
                };
                SetParameterValue(instance, clearanceFeet, clearanceParamNames);

                // 3. Height / Depth
                if (candidate.EffectiveHeightMm > 0)
                {
                    double heightFeet = candidate.EffectiveHeightMm / 304.8;
                    string[] heightParamNames = new[] { "Height", "Tray Height", "Duct Height", "Depth", "H", "HEIGHT" };
                    SetParameterValue(instance, heightFeet, heightParamNames);
                }

                // 4. Diameter (for Pipe supports)
                if (candidate.EffectiveDiameterMm > 0)
                {
                    double diamFeet = candidate.EffectiveDiameterMm / 304.8;
                    string[] diamParamNames = new[] { "Pipe Diameter", "Diameter", "Pipe Size", "Nominal Diameter", "D", "DIAMETER" };
                    SetParameterValue(instance, diamFeet, diamParamNames);
                }

                // 5. Multi-layer tier elevations
                if (candidate.IsMultiLayer && candidate.LayerElevationsMm.Count > 0)
                {
                    foreach (var kvp in candidate.LayerElevationsMm)
                    {
                        double tierElevFeet = kvp.Value / 304.8;
                        SetParameterValue(instance, tierElevFeet, 
                            $"Tier_{kvp.Key}_Elevation", $"Tier {kvp.Key} Elevation", 
                            $"Layer_{kvp.Key}_Elevation", $"Layer {kvp.Key} Elevation", 
                            $"Tier_{kvp.Key}", $"Layer_{kvp.Key}");
                    }
                }

                // 6. Chilled Water Group parameters
                if (candidate.IsChilledWaterGroup)
                {
                    if (candidate.GroupPipeCount > 0)
                    {
                        SetParameterValue(instance, (double)candidate.GroupPipeCount, "Pipe Count", "Pipe_Count", "Pipes", "Number of Pipes");
                    }
                    if (candidate.GroupSpanMm > 0)
                    {
                        double spanFeet = candidate.GroupSpanMm / 304.8;
                        SetParameterValue(instance, spanFeet, 
                            "HANGER CHANNEL LENGTH", "HANGER_CHANNEL_LENGTH", "Hanger Channel Length",
                            "Channel Length", "Channel_Length", "Bearer Length", "Bearer_Length",
                            "Frame Width", "Group Span", "Span", "Trapeze Span");
                    }
                    if (candidate.RodCentersSpanMm > 0)
                    {
                        double rodCentersFt = candidate.RodCentersSpanMm / 304.8;
                        SetParameterValue(instance, rodCentersFt,
                            "WIDTH", "Width", "Rod Centers", "Rod_Centers", "Rod Spacing", "Rod_Spacing",
                            "C-C Rods", "Rod Center to Center", "Trapeze Width", "Bearer Width",
                            "Tray Width", "TrayWidth", "Tray_Width", "Cable Tray Width", "CableTrayWidth",
                            "Duct Width", "DuctWidth", "W");
                    }
                    if (candidate.PipeToRodClearanceMm > 0)
                    {
                        double clearanceFt = candidate.PipeToRodClearanceMm / 304.8;
                        SetParameterValue(instance, clearanceFt, "Pipe to Rod Clearance", "Pipe_Rod_Clearance", "Side Clearance", "Rod Clearance", "Rod-to-Service Clearance");
                    }
                    if (candidate.ChannelOverhangMm > 0)
                    {
                        double overhangFt = candidate.ChannelOverhangMm / 304.8;
                        SetParameterValue(instance, overhangFt, "Overhang", "Channel Overhang", "Beam Overhang", "Extension", "Rod to End");
                    }

                    // 6a. Individual Pipe Spacings (Spacing 1-2, Spacing 2-3, etc.)
                    if (candidate.PipeSpacingsMm != null && candidate.PipeSpacingsMm.Count > 0)
                    {
                        for (int k = 0; k < candidate.PipeSpacingsMm.Count; k++)
                        {
                            double spacingFeet = candidate.PipeSpacingsMm[k] / 304.8;
                            int pA = k + 1;
                            int pB = k + 2;
                            SetParameterValue(instance, spacingFeet,
                                $"Pipe {pA} to Pipe {pB} Spacing",
                                $"Pipe {pA} to {pB} Spacing",
                                $"Pipe {pA}-{pB} Spacing",
                                $"Pipe_{pA}_{pB}_Spacing",
                                $"Pipe {pA} Spacing",
                                $"Pipe_{pA}_Spacing",
                                $"Spacing {pA}",
                                $"Spacing_{pA}",
                                $"Spacing {pA}-{pB}",
                                $"Spacing {pA}_{pB}",
                                $"Spacing_{pA}_{pB}",
                                $"Pipe Spacing {pA}",
                                $"Pipe_Spacing_{pA}",
                                $"Distance {pA}-{pB}",
                                $"Dist {pA}-{pB}",
                                $"S{pA}",
                                $"C-C {pA}",
                                $"C-C {pA}-{pB}",
                                $"P{pA}-P{pB}",
                                $"Pi{pA}-Pi{pB}",
                                $"Pi{pA} to Pi{pB}",
                                $"Pi{pA} to {pB}",
                                $"Pi{pA}-{pB} Spacing",
                                $"Pi{pA} Spacing",
                                $"Pi {pA} Spacing",
                                $"Pi{pA}_{pB}",
                                $"Pi{pA} to Pi{pB} Spacing",
                                $"Pipe {pA} to {pB}",
                                $"Pipe {pA} to Pipe {pB}",
                                "Pipe Spacing", "Pipe_Spacing", "Pipes Spacing", "Pipe C-C", "Pipe_C-C",
                                "U-Bolt Spacing", "UBolt Spacing", "UBolt_Spacing");
                        }

                        // Fallback pattern match for any writable pipe-to-pipe spacing Length parameter
                        double firstSpacingFt = candidate.PipeSpacingsMm[0] / 304.8;
                        foreach (Parameter p in instance.Parameters)
                        {
                            if (p == null || p.IsReadOnly || !IsLengthParameter(p)) continue;
                            string pn = p.Definition.Name.ToLowerInvariant();
                            if ((pn.Contains("pipe") || pn.Contains("pi1") || pn.Contains("ubolt") || pn.Contains("u-bolt")) &&
                                (pn.Contains("spac") || pn.Contains("c-c") || pn.Contains("dist")) &&
                                !pn.Contains("rod") && !pn.Contains("support") && !pn.Contains("dia") && !pn.Contains("clear"))
                            {
                                p.Set(firstSpacingFt);
                            }
                        }
                    }

                    // 6b. Individual Pipe Offsets (from Left Edge / Rod or from Center)
                    if (candidate.PipeOffsetsFromLeftMm != null && candidate.PipeOffsetsFromLeftMm.Count > 0)
                    {
                        for (int k = 0; k < candidate.PipeOffsetsFromLeftMm.Count; k++)
                        {
                            double offsetLeftFeet = candidate.PipeOffsetsFromLeftMm[k] / 304.8;
                            double offsetCenterFeet = (candidate.PipeOffsetsFromCenterMm != null && candidate.PipeOffsetsFromCenterMm.Count > k)
                                ? candidate.PipeOffsetsFromCenterMm[k] / 304.8
                                : offsetLeftFeet;
                            int pNum = k + 1;

                            // Offsets from Left
                            SetParameterValue(instance, offsetLeftFeet,
                                $"Pipe {pNum} Offset",
                                $"Pipe_{pNum}_Offset",
                                $"Offset {pNum}",
                                $"Offset_{pNum}",
                                $"Pipe {pNum} Position",
                                $"Pipe_{pNum}_Position",
                                $"Position {pNum}",
                                $"Position_{pNum}",
                                $"Pos {pNum}",
                                $"Pipe {pNum} Location",
                                $"Clamp {pNum} Offset",
                                $"Clamp_{pNum}_Offset",
                                $"Clamp {pNum} Position",
                                $"Clamp_{pNum}_Position",
                                $"Ring {pNum} Offset",
                                $"Ring_{pNum}_Offset",
                                $"Ring {pNum} Position",
                                $"Ring_{pNum}_Position",
                                $"X{pNum}",
                                $"Pi{pNum} Offset",
                                $"Pi_{pNum}_Offset",
                                $"Pi {pNum} Offset",
                                $"Pi{pNum} Position",
                                $"Pi{pNum} Location",
                                $"Pi{pNum} From Left",
                                $"Offset_{pNum}_From_Left",
                                $"Pipe_{pNum}_From_Left");

                            // Offsets from Center
                            SetParameterValue(instance, offsetCenterFeet,
                                $"Pipe {pNum} Offset from Center",
                                $"Pipe_{pNum}_Offset_Center",
                                $"Pi{pNum} Offset from Center",
                                $"Pi{pNum} Center Offset",
                                $"Offset Center {pNum}",
                                $"Offset_{pNum}_Center",
                                $"Clamp {pNum} Offset from Center",
                                $"Clamp_{pNum}_Offset_Center",
                                $"Ring {pNum} Offset from Center",
                                $"Ring_{pNum}_Offset_Center");
                        }
                    }

                    // 6c. Individual Pipe Diameters / Clamp Sizes
                    if (candidate.PipeDiametersMm != null && candidate.PipeDiametersMm.Count > 0)
                    {
                        for (int k = 0; k < candidate.PipeDiametersMm.Count; k++)
                        {
                            double diaFeet = candidate.PipeDiametersMm[k] / 304.8;
                            double ringDiaFeet = (candidate.RingInnerDiametersMm != null && candidate.RingInnerDiametersMm.Count > k)
                                ? candidate.RingInnerDiametersMm[k] / 304.8
                                : diaFeet;
                            int pNum = k + 1;

                            SetParameterValue(instance, diaFeet,
                                $"Pipe {pNum} Diameter",
                                $"Pipe_{pNum}_Diameter",
                                $"Pipe {pNum} Size",
                                $"Pipe_{pNum}_Size",
                                $"Pipe {pNum} OD",
                                $"Pipe_{pNum}_OD",
                                $"Pipe {pNum} Outer Diameter",
                                $"Diameter {pNum}",
                                $"Diameter_{pNum}",
                                $"Size {pNum}",
                                $"Size_{pNum}",
                                $"D{pNum}",
                                $"Dia {pNum}",
                                $"Dia_{pNum}",
                                $"Clamp {pNum} Size",
                                $"Clamp_{pNum}_Size",
                                $"Clamp {pNum} Diameter",
                                $"Clamp_{pNum}_Diameter");

                            SetParameterValue(instance, ringDiaFeet,
                                $"Pi{pNum} Dia",
                                $"Pi{pNum}_Dia",
                                $"Pi {pNum} Dia",
                                $"Pi_{pNum}_Dia",
                                $"Pi{pNum} Diameter",
                                $"Pi{pNum}_Diameter",
                                $"Pi {pNum} Diameter",
                                $"Pi{pNum} Size",
                                $"Pi{pNum} OD",
                                $"Ring {pNum} Inner Dia",
                                $"Ring_{pNum}_Inner_Dia",
                                $"Ring {pNum} Diameter",
                                $"Ring_{pNum}_Diameter",
                                $"Ring {pNum} Size",
                                $"Ring_{pNum}_Size",
                                $"Support Ring {pNum} Dia",
                                $"Support_Ring_{pNum}_Dia");
                        }
                    }

                    // Diagnostic log of all CHW instance/symbol Length parameters
                    try
                    {
                        var chwSb = new System.Text.StringBuilder();
                        chwSb.AppendLine($"[{DateTime.Now:HH:mm:ss}] CHW Family: {instance.Symbol?.FamilyName} : {instance.Symbol?.Name}");
                        foreach (Parameter p in instance.Parameters)
                        {
                            if (p?.Definition != null && IsLengthParameter(p) && !p.IsReadOnly)
                                chwSb.AppendLine($"  [Inst] {p.Definition.Name} = {p.AsDouble() * 304.8:F1} mm");
                        }
                        if (instance.Symbol != null)
                        {
                            foreach (Parameter p in instance.Symbol.Parameters)
                            {
                                if (p?.Definition != null && IsLengthParameter(p) && !p.IsReadOnly)
                                    chwSb.AppendLine($"  [Type] {p.Definition.Name} = {p.AsDouble() * 304.8:F1} mm");
                            }
                        }
                        System.IO.File.WriteAllText(
                            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MEP_Hangers_CHWParams.log"),
                            chwSb.ToString());
                    }
                    catch { }

                    // 6d. Pipe / Clamp Visibility Bools (Up to 10 pipes)
                    int activeCount = candidate.GroupPipeCount;
                    for (int k = 1; k <= 10; k++)
                    {
                        int isVis = (k <= activeCount) ? 1 : 0;
                        SetIntegerParameterValue(instance, isVis,
                            $"Pipe {k} Visible",
                            $"Pipe_{k}_Visible",
                            $"Clamp {k} Visible",
                            $"Clamp_{k}_Visible",
                            $"Show Clamp {k}",
                            $"Show_Clamp_{k}",
                            $"Ring {k} Visible",
                            $"Ring_{k}_Visible",
                            $"U-Bolt {k}",
                            $"UBolt {k}",
                            $"UBolt_{k}",
                            $"Clamp {k}",
                            $"Clamp_{k}",
                            $"Pipe {k}",
                            $"Pipe_{k}",
                            $"Show Pipe {k}",
                            $"Show_Pipe_{k}");
                    }
                }

                // 7. Combine Group (Shared Multi-Service Trapeze) parameters
                if (candidate.IsCombineGroup)
                {
                    if (candidate.GroupSpanMm > 0)
                    {
                        double spanFeet = candidate.GroupSpanMm / 304.8;
                        SetParameterValue(instance, spanFeet, 
                            "HANGER CHANNEL LENGTH", "HANGER_CHANNEL_LENGTH", "Hanger Channel Length",
                            "Channel Length", "Channel_Length", "Bearer Length", "Bearer_Length",
                            "Trapeze Length", "Trapeze_Length", "Frame Width", "Overall Width",
                            "Group Span", "Span", "Trapeze Span", "Support Width", "LENGTH", "Length");
                    }
                    if (candidate.RodCentersSpanMm > 0)
                    {
                        double combineRodCentersFt = candidate.RodCentersSpanMm / 304.8;
                        SetParameterValue(instance, combineRodCentersFt, 
                            "WIDTH", "Width", "Rod Centers", "Rod_Centers", "Rod Spacing", "Rod_Spacing",
                            "C-C Rods", "Rod Center to Center", "Trapeze Width", "Bearer Width",
                            "Tray Width", "TrayWidth", "Tray_Width", "Cable Tray Width", "CableTrayWidth",
                            "Duct Width", "DuctWidth", "Pipe Diameter", "Pipe Size", "RoundWidth", "Round Width", "W");

                        // 3rd Rod Position (typically at center of rod span)
                        double thirdRodFeet = combineRodCentersFt * 0.5;
                        SetParameterValue(instance, thirdRodFeet, "3rd Rod Position", "3rd_Rod_Position", "Center Rod Position", "Third Rod Position");
                    }
                    if (candidate.PipeToRodClearanceMm > 0)
                    {
                        double combineClearanceFt = candidate.PipeToRodClearanceMm / 304.8;
                        SetParameterValue(instance, combineClearanceFt, "Side Clearance", "Rod Clearance", "Clearance", "Pipe to Rod Clearance", "Rod-to-Service Clearance");
                    }
                    if (candidate.ChannelOverhangMm > 0)
                    {
                        double combineOverhangFt = candidate.ChannelOverhangMm / 304.8;
                        SetParameterValue(instance, combineOverhangFt, "Overhang", "Channel Overhang", "Beam Overhang", "Extension", "Rod to End");
                    }
                }

                // 8. Dynamic User-Configured Parameters (Applied directly from UI to all support categories)
                // NOTE: Width/Channel/Rod-centers parameters are always set in Step 2a/2b above from the
                //       computed MEP geometry. Never overwrite them here from the family's default scan values,
                //       even if IsModifiedByUser happened to be set during the initial family scan.
                if (candidate.DynamicParameters != null && candidate.DynamicParameters.Count > 0)
                {
                    // Names that are managed exclusively by the geometry engine (Steps 2a / 2b)
                    var autoManagedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    {
                        "HANGER CHANNEL LENGTH", "HANGER_CHANNEL_LENGTH", "Hanger Channel Length",
                        "Channel Length", "Channel_Length", "Bearer Length", "Bearer_Length",
                        "Trapeze Length", "Trapeze_Length", "Frame Width", "Overall Width",
                        "Group Span", "Span", "Trapeze Span", "Support Width", "LENGTH", "Length",
                        "WIDTH", "Width", "W",
                        "Rod Centers", "Rod_Centers", "Rod Spacing", "Rod_Spacing",
                        "C-C Rods", "Rod Center to Center", "Trapeze Width", "Bearer Width",
                        "Tray Width", "TrayWidth", "Tray_Width",
                        "Cable Tray Width", "CableTrayWidth",
                        "Duct Width", "DuctWidth",
                        "Pipe Diameter", "Pipe Size",
                        "RoundWidth", "Round Width",
                        "Overhang", "Channel Overhang", "Channel_Overhang", "Beam Overhang", "Extension", "Rod to End",
                        "Rod-to-Service Clearance", "Pipe to Rod Clearance", "Pipe_Rod_Clearance", "Side Clearance", "Rod Clearance", "Clearance",
                        // Rod length parameters are managed exclusively in Step 1 to guarantee equal heights on all rods
                        "Rod Length", "RodLength", "Rod_Length", "Hanger Length", "Rod length",
                        "Rod 1 Length", "Rod 1", "Rod_1_Length", "Rod1Length", "Rod Length 1", "Rod1_Length", "ROD 1 LENGTH", "Rod 1 Height", "Rod1",
                        "Rod 2 Length", "Rod 2", "Rod_2_Length", "Rod2Length", "Rod Length 2", "Rod2_Length", "ROD 2 LENGTH", "Rod 2 Height", "Rod2",
                        "Rod 3 Length", "Rod 3", "Rod_3_Length", "Rod3Length", "Rod Length 3", "Rod3_Length", "ROD 3 LENGTH", "Rod 3 Height", "Rod3",
                        "Rod 4 Length", "Rod 4", "Rod_4_Length", "Rod4Length", "Rod Length 4", "Rod4_Length", "ROD 4 LENGTH", "Rod 4 Height", "Rod4",
                        "Drop Length", "Drop Height", "Hanger Height", "Rod Height", "HANGER ROD LENGTH", "HANGER_ROD_LENGTH", "Hanger Rod Length"
                    };

                    // Rod Length parameters: If physical slab was detected, calculated rod length from slab UNDERSIDE takes precedence.
                    // Only apply user-modified rod length if NO physical slab was detected.
                    if (!hasSlab)
                    {
                        var userModifiedRod = candidate.DynamicParameters.FirstOrDefault(p =>
                            p.IsModifiedByUser && p.IsDoubleType && IsRodLengthParameter(p.Name));

                        if (userModifiedRod != null && userModifiedRod.InternalDoubleValue > 0)
                        {
                            SetAllRodLengthParameters(instance, userModifiedRod.InternalDoubleValue);
                        }
                    }

                    foreach (var dp in candidate.DynamicParameters)
                    {
                        if (dp.IsReadOnly) continue;
                        if (IsRodLengthParameter(dp.Name)) continue; // Rods already uniformly managed above!
                        if (autoManagedNames.Contains(dp.Name)) continue;

                        if (dp.IsModifiedByUser)
                        {
                            if (dp.IsDoubleType)
                            {
                                SetParameterValue(instance, dp.InternalDoubleValue, dp.Name);
                            }
                            else if (dp.IsIntegerType)
                            {
                                SetIntegerParameterValue(instance, dp.IntValue, dp.Name);
                            }
                            else if (dp.IsStringType)
                            {
                                SetStringParameterValue(instance, dp.StringValue, dp.Name);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore parameter assignment failure
            }
        }

        private bool SetStringParameterValue(FamilyInstance instance, string value, params string[] names)
        {
            foreach (var name in names)
            {
                Parameter? p = instance.LookupParameter(name);
                if (p != null && !p.IsReadOnly && p.StorageType == StorageType.String)
                {
                    p.Set(value);
                    return true;
                }
            }

            foreach (var name in names)
            {
                Parameter? p = instance.Symbol.LookupParameter(name);
                if (p != null && !p.IsReadOnly && p.StorageType == StorageType.String)
                {
                    p.Set(value);
                    return true;
                }
            }

            foreach (var name in names)
            {
                foreach (Parameter p in instance.Parameters)
                {
                    if (p.Definition != null && p.Definition.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!p.IsReadOnly && p.StorageType == StorageType.String)
                        {
                            p.Set(value);
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private bool SetIntegerParameterValue(FamilyInstance instance, int value, params string[] names)

        {
            foreach (var name in names)
            {
                Parameter? p = instance.LookupParameter(name);
                if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Integer)
                {
                    p.Set(value);
                    return true;
                }
            }

            foreach (var name in names)
            {
                Parameter? p = instance.Symbol.LookupParameter(name);
                if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Integer)
                {
                    p.Set(value);
                    return true;
                }
            }

            foreach (var name in names)
            {
                foreach (Parameter p in instance.Parameters)
                {
                    if (p.Definition != null && p.Definition.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!p.IsReadOnly && p.StorageType == StorageType.Integer)
                        {
                            p.Set(value);
                            return true;
                        }
                    }
                }
            }

            return false;
        }



        private bool SetParameterValue(FamilyInstance instance, double value, params string[] names)
        {
            var targetNames = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            bool anySet = false;

            // 0. Direct LookupParameter on instance (exact and fast)
            foreach (var name in names)
            {
                Parameter? p = instance.LookupParameter(name);
                if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double)
                {
                    p.Set(value);
                    anySet = true;
                }
            }
            if (anySet) return true;

            // 1. Instance parameters (sets ALL matching parameters on instance)
            foreach (Parameter p in instance.Parameters)
            {
                if (p == null || p.IsReadOnly || p.StorageType != StorageType.Double) continue;
                if (p.Definition != null && targetNames.Contains(p.Definition.Name))
                {
                    p.Set(value);
                    anySet = true;
                }
            }
            if (anySet) return true;

            // 2. Exact match on Symbol
            foreach (var name in names)
            {
                Parameter? p = instance.Symbol?.LookupParameter(name);
                if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double)
                {
                    p.Set(value);
                    return true;
                }
            }

            // 3. Case-insensitive match on Symbol parameters
            if (instance.Symbol != null)
            {
                foreach (Parameter p in instance.Symbol.Parameters)
                {
                    if (p == null || p.IsReadOnly || p.StorageType != StorageType.Double) continue;
                    if (p.Definition != null && targetNames.Contains(p.Definition.Name))
                    {
                        p.Set(value);
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Validates whether a Level is an actual physical building storey floor,
        /// filtering out Site, Master Plan, Survey, Datum, and reference datums.
        /// </summary>
        public static bool IsRealBuildingFloorLevel(Level? level)
        {
            if (level == null) return false;
            string name = level.Name.Trim();

            if (name.IndexOf("Master", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Site", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Datum", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Survey", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Grid", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("T.O.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("T/O", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("B.O.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("B/O", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Benchmark", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Resolves the best host Level for a support candidate.
        /// Priority:
        /// 1. User explicit selection in "Host Floor" dropdown (rule.TargetLevelIdValue).
        /// 2. MEP Element's native reference level (candidate.LevelId) if it is a real floor.
        /// 3. Active ViewPlan's Level.
        /// 4. Floor level physically directly below the element.
        /// </summary>
        private static Level ResolveBestHostLevel(Document doc, SupportCandidate candidate, XYZ targetPt, SupportRule rule)
        {
            var allLevels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();

            var realFloors = allLevels.Where(IsRealBuildingFloorLevel).ToList();
            if (realFloors.Count == 0) realFloors = allLevels;

            // ── Priority 1: User explicit selection in UI "Host Floor" dropdown ──────────
            if (rule != null && rule.TargetLevelIdValue > 0)
            {
                var targetLvl = doc.GetElement(rule.TargetLevelIdValue.ToElementIdCompat()) as Level;
                if (targetLvl != null && IsRealBuildingFloorLevel(targetLvl))
                    return targetLvl;
            }

            // ── Priority 2: Candidate's own LevelId (resolved from real building floor) ──
            // This was set by ResolveAssociatedLevel which now strictly filters datums.
            if (candidate.LevelId != ElementId.InvalidElementId)
            {
                var lvl = doc.GetElement(candidate.LevelId) as Level;
                if (lvl != null && IsRealBuildingFloorLevel(lvl))
                {
                    // Sanity: level must be below or near the element (within 5 m above)
                    double distMm = (targetPt.Z - lvl.Elevation) * 304.8;
                    if (distMm >= -500.0 && distMm <= 10000.0)
                        return lvl;
                }
            }

            // ── Priority 3: Active ViewPlan level — only if element is actually near it ──
            if (doc.ActiveView is ViewPlan vp && vp.GenLevel != null && IsRealBuildingFloorLevel(vp.GenLevel))
            {
                double distVpMm = (targetPt.Z - vp.GenLevel.Elevation) * 304.8;
                if (distVpMm >= -500.0 && distVpMm <= 10000.0)
                    return vp.GenLevel;
            }

            // ── Priority 4: Highest real floor directly below the element ─────────────────
            Level? floorBelow = realFloors
                .Where(l => l.Elevation <= targetPt.Z + (500.0 / 304.8))
                .OrderByDescending(l => l.Elevation)
                .FirstOrDefault();

            return floorBelow
                ?? realFloors.OrderBy(l => Math.Abs(l.Elevation - targetPt.Z)).FirstOrDefault()
                ?? allLevels.FirstOrDefault()!;
        }

        /// <summary>
        /// Analyzes the family symbol's intrinsic 3D geometry in family coordinates to determine:
        /// 1. Whether its origin is at the MEP centerline (e.g. Clevis, Ring, Clamp) or at the bearer channel bottom.
        /// 2. Whether the bearer channel / support width is modelled along Family Local X or Family Local Y.
        /// 3. The minimum and maximum Z extent of the family relative to its insertion origin.
        /// 4. The family-space offset from the family origin to its geometric center.
        /// </summary>
        private static void AnalyzeSymbolGeometry(
            FamilySymbol symbol,
            out bool originIsAtCenterline,
            out bool channelIsAlongY,
            out double familyMinZ,
            out double familyMaxZ,
            out XYZ familyOriginOffsetInFamily)
        {
            originIsAtCenterline = false;
            channelIsAlongY = false;
            familyMinZ = 0.0;
            familyMaxZ = 0.0;
            familyOriginOffsetInFamily = XYZ.Zero;

            if (symbol == null) return;

            // Category-based heuristic: Pipe/Duct Accessories are typically centerline-origin
            if (symbol.Category != null)
            {
                long catId = symbol.Category.Id.GetIdValue();
                if (catId == (long)BuiltInCategory.OST_PipeAccessory ||
                    catId == (long)BuiltInCategory.OST_DuctAccessory)
                {
                    originIsAtCenterline = true;
                }
            }

            try
            {
                Options opt = new Options { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = false };
                GeometryElement? geom = symbol.get_Geometry(opt);
                if (geom == null) return;

                double minX = double.MaxValue, maxX = double.MinValue;
                double minY = double.MaxValue, maxY = double.MinValue;
                double minZ = double.MaxValue, maxZ = double.MinValue;
                bool found = false;
                int verticalRodCount = 0;

                void AccumulateBoundingBox(BoundingBoxXYZ bb, Transform? transform = null)
                {
                    if (bb == null) return;
                    double sMinX = double.MaxValue, sMaxX = double.MinValue;
                    double sMinY = double.MaxValue, sMaxY = double.MinValue;
                    double sMinZ = double.MaxValue, sMaxZ = double.MinValue;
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
                        sMinX = Math.Min(sMinX, tPt.X); sMaxX = Math.Max(sMaxX, tPt.X);
                        sMinY = Math.Min(sMinY, tPt.Y); sMaxY = Math.Max(sMaxY, tPt.Y);
                        sMinZ = Math.Min(sMinZ, tPt.Z); sMaxZ = Math.Max(sMaxZ, tPt.Z);
                    }
                    double sdx = sMaxX - sMinX;
                    double sdy = sMaxY - sMinY;
                    double sdz = sMaxZ - sMinZ;
                    double sHoriz = Math.Max(sdx, sdy);
                    if (sdz > 0.25 && sdz > sHoriz * 2.0 && sHoriz < 0.25)
                    {
                        verticalRodCount++;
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

                if (!found) return;

                familyMinZ = minZ;
                familyMaxZ = maxZ;

                double dx = maxX - minX;
                double dy = maxY - minY;
                double dz = maxZ - minZ;

                // ── Channel Axis Detection ───────────────────────────────────────────────────
                // If Y extent > X extent, the channel span is along family local Y.
                if (dy > dx * 1.2)
                {
                    channelIsAlongY = true;
                }

                // ── Origin Position Detection ────────────────────────────────────────────────
                // Preserve category-based centerline origin (e.g. OST_PipeAccessory / OST_DuctAccessory),
                // and also detect single-pipe clamp/clevis/ring hangers whose ring wraps below Z=0.
                bool isAccessoryCategory = originIsAtCenterline;
                string symName = $"{symbol.FamilyName} {symbol.Name}".ToLowerInvariant();
                bool isClampName = symName.Contains("clamp") || symName.Contains("clevis") ||
                                   symName.Contains("ring") || symName.Contains("band") ||
                                   symName.Contains("u-bolt") || symName.Contains("j-hanger") ||
                                   symName.Contains("tear drop");

                bool straddlesZero = minZ < -0.02 && maxZ > 0.05;
                bool symmetricAroundZ = straddlesZero && Math.Abs(Math.Abs(minZ) - Math.Abs(maxZ)) < (dz * 0.4);

                if (isAccessoryCategory || symmetricAroundZ || (isClampName && minZ < -0.015) || (verticalRodCount == 1 && minZ < -0.015))
                {
                    originIsAtCenterline = true;
                }
                else if (straddlesZero && maxZ > 0.3 && minZ > -0.3)
                {
                    originIsAtCenterline = false;
                }
                else if (minZ < -0.05 && maxZ < 0.05)
                {
                    originIsAtCenterline = false;
                }

                // Geometric center
                double centerX = (minX + maxX) * 0.5;
                double centerY = (minY + maxY) * 0.5;
                double centerZ = (minZ + maxZ) * 0.5;
                familyOriginOffsetInFamily = new XYZ(centerX, centerY, centerZ);
            }
            catch { }
        }

        private static void AnalyzeSymbolGeometry(FamilySymbol symbol, out bool originIsAtCenterline, out bool channelIsAlongY, out XYZ familyOriginOffsetInFamily)
        {
            AnalyzeSymbolGeometry(symbol, out originIsAtCenterline, out channelIsAlongY, out _, out _, out familyOriginOffsetInFamily);
        }

        private static void AnalyzeSymbolGeometry(FamilySymbol symbol, out bool originIsAtCenterline, out bool channelIsAlongY)
        {
            AnalyzeSymbolGeometry(symbol, out originIsAtCenterline, out channelIsAlongY, out _, out _, out _);
        }

        /// <summary>
        /// Symmetrically centers the physical support (suspension rods and bearer channel)
        /// directly over the actual MEP element centerline.
        /// Extracts real 3D solid geometry (ignoring skewed reference planes / annotation bounds)
        /// and aligns the midpoint between suspension rods or bearer channel edges with the MEP center.
        /// </summary>
        private static void CenterSupportOnMep(Document doc, FamilyInstance instance, XYZ placePt, XYZ mepDir)
        {
            try
            {
                XYZ mepDirHoriz = new XYZ(mepDir.X, mepDir.Y, 0.0);
                if (mepDirHoriz.IsZeroLength()) mepDirHoriz = XYZ.BasisX;
                mepDirHoriz = mepDirHoriz.Normalize();

                // Transverse unit vector perpendicular to MEP centerline in the horizontal plane
                XYZ perpDir = new XYZ(-mepDirHoriz.Y, mepDirHoriz.X, 0.0).Normalize();

                // 1. Extract physical 3D solids from the family instance
                Options opt = new Options
                {
                    DetailLevel = ViewDetailLevel.Fine,
                    ComputeReferences = false,
                    IncludeNonVisibleObjects = false
                };

                GeometryElement? geomElem = instance.get_Geometry(opt);
                if (geomElem == null) return;

                var solids = new List<Solid>();
                ExtractPhysicalSolids(geomElem, solids);

                if (solids.Count == 0) return;

                // 2. Identify vertical suspension rods (slender vertical solids oriented in Z)
                var rodCentroids = new List<XYZ>();
                foreach (Solid s in solids)
                {
                    BoundingBoxXYZ? sBox = s.GetBoundingBox();
                    if (sBox == null) continue;

                    double dz = sBox.Max.Z - sBox.Min.Z;
                    double dx = sBox.Max.X - sBox.Min.X;
                    double dy = sBox.Max.Y - sBox.Min.Y;
                    double horizExtent = Math.Max(dx, dy);

                    // A suspension rod has distinct vertical height and small horizontal footprint
                    if (dz > 0.15 && dz > horizExtent * 2.0 && horizExtent < 0.35)
                    {
                        try
                        {
                            XYZ centroid = s.ComputeCentroid();
                            rodCentroids.Add(centroid);
                        }
                        catch { }
                    }
                }

                double supportCenterPerp;

                // If 2 or more vertical rods are detected (standard trapeze support):
                if (rodCentroids.Count >= 2)
                {
                    // Find outermost rods along the perpendicular axis
                    double minRodPerp = rodCentroids.Min(c => (c.X * perpDir.X) + (c.Y * perpDir.Y));
                    double maxRodPerp = rodCentroids.Max(c => (c.X * perpDir.X) + (c.Y * perpDir.Y));
                    supportCenterPerp = (minRodPerp + maxRodPerp) * 0.5;
                }
                else
                {
                    // Fallback to overall physical solid vertices (bearer channel extents)
                    double minPerp = double.MaxValue;
                    double maxPerp = double.MinValue;
                    bool foundPoints = false;

                    foreach (Solid s in solids)
                    {
                        foreach (Edge edge in s.Edges)
                        {
                            XYZ p0 = edge.Evaluate(0);
                            XYZ p1 = edge.Evaluate(1);

                            double proj0 = (p0.X * perpDir.X) + (p0.Y * perpDir.Y);
                            double proj1 = (p1.X * perpDir.X) + (p1.Y * perpDir.Y);

                            if (proj0 < minPerp) minPerp = proj0;
                            if (proj0 > maxPerp) maxPerp = proj0;
                            if (proj1 < minPerp) minPerp = proj1;
                            if (proj1 > maxPerp) maxPerp = proj1;
                            foundPoints = true;
                        }
                    }

                    if (!foundPoints) return;
                    supportCenterPerp = (minPerp + maxPerp) * 0.5;
                }

                // 3. Compute MEP centerline position along perpDir
                double mepCenterPerp = (placePt.X * perpDir.X) + (placePt.Y * perpDir.Y);

                // 4. Calculate exact shift needed to bring support center to MEP centerline
                double deltaPerp = mepCenterPerp - supportCenterPerp;

                // Apply shift if deviation is greater than 0.5 mm (~0.0016 ft)
                if (Math.Abs(deltaPerp) > 0.0016)
                {
                    XYZ shift = perpDir * deltaPerp;
                    ElementTransformUtils.MoveElement(doc, instance.Id, shift);
                    doc.Regenerate();
                }
            }
            catch
            {
                // Fail-safe to ensure placement continues
            }
        }

        private static void ExtractPhysicalSolids(GeometryElement geomElem, List<Solid> solids)
        {
            foreach (GeometryObject obj in geomElem)
            {
                if (obj is Solid s && s.Volume > 1e-6 && s.Faces.Size > 0)
                {
                    solids.Add(s);
                }
                else if (obj is GeometryInstance gi)
                {
                    // GetInstanceGeometry returns solids transformed into the project coordinate system
                    GeometryElement instGeom = gi.GetInstanceGeometry();
                    if (instGeom != null)
                    {
                        ExtractPhysicalSolids(instGeom, solids);
                    }
                }
            }
        }

        // ─────────────────────────────────────────────────────────────────────────────
        // Rod-to-Slab Geometry Verification & Correction
        // ─────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// After the hanger family instance has been placed and all parameters set, this method:
        ///   1. Reads the actual rod solid geometry top Z (the highest point of any vertical rod solid).
        ///   2. Computes the gap = slabBottomZ − rodTopZ.
        ///   3. If gap > 1 mm (tolerance), reads the current rod length parameter, adds the gap,
        ///      and re-sets the parameter so the rod top physically reaches the slab underside.
        ///   4. Regenerates and re-measures to verify the correction.
        ///   5. Returns a diagnostic string regardless of correction outcome.
        /// 
        /// The hanger frame insertion point (Position.Z) is NOT changed — only rod length changes.
        /// </summary>
        private string VerifyAndCorrectRodToSlab(
            Document doc,
            FamilyInstance instance,
            SupportCandidate candidate,
            SupportRule? rule,
            PlacementResult result)
        {
            const double toleranceMm = 1.0;

            double slabBottomZFt = candidate.SlabBottomElevationMm / 304.8;
            double slabBotMm     = candidate.SlabBottomElevationMm;
            double extraRodMm    = (rule != null && rule.EnableManualExtraRodHeight) ? rule.AdditionalRodHeightMm : 0.0;
            double extraRodFt    = extraRodMm / 304.8;

            // ── Step A: Where the instance actually landed after all moves ────────────
            double instanceZFt = (instance.Location is LocationPoint lp) ? lp.Point.Z : candidate.Position.Z;
            double instanceZMm = instanceZFt * 304.8;

            // ── Step A2: Read actual rod solid bottom from placed geometry ────────────
            var initialBounds = GetRodSolidsWorldBounds(instance);
            double actualRodBotZFt;
            double actualRodBotMm;
            bool rodGeomDetected = initialBounds.Count > 0;

            if (rodGeomDetected)
            {
                actualRodBotZFt = initialBounds.Min(r => r.MinZ);
                actualRodBotMm  = actualRodBotZFt * 304.8;
            }
            else
            {
                actualRodBotZFt = instanceZFt;
                actualRodBotMm  = instanceZMm;
            }

            // ── Step B: Floor-based rod length + optional manual extra rod height ─────
            double floorBasedRodFt = slabBottomZFt - actualRodBotZFt;
            double expectedRodFt   = floorBasedRodFt + extraRodFt;
            double expectedRodMm   = expectedRodFt * 304.8;

            candidate.RodBottomOffsetFromOriginMm = (actualRodBotZFt - instanceZFt) * 304.8;
            if (expectedRodMm > 0) candidate.RodLengthMm = expectedRodMm;

            // ── Step C: Current rod length from the placed parameter ─────────────────
            double currentRodFt = GetCurrentRodLengthFt(instance);
            double currentRodMm = currentRodFt * 304.8;

            // ── Diagnostics ──────────────────────────────────────────────────────────
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[RodDiag] Support {candidate.SupportId}");
            sb.AppendLine($"  Slab ElementId          : {candidate.SlabId.GetIdValue()}");
            sb.AppendLine($"  Slab Underside Z        : {slabBotMm:F1} mm");
            sb.AppendLine($"  Instance Placed Z       : {instanceZMm:F1} mm");
            sb.AppendLine($"  Rod Bottom (Geometry)   : {actualRodBotMm:F1} mm  {(rodGeomDetected ? "(from placed solid)" : "(fallback: insertion Z)")}");
            sb.AppendLine($"  Floor-Based Rod Length  : {floorBasedRodFt * 304.8:F1} mm");
            sb.AppendLine($"  Manual Extra Rod Height : {(rule != null && rule.EnableManualExtraRodHeight ? $"{extraRodMm:F1} mm (Enabled)" : "0.0 mm (Disabled)")}");
            sb.AppendLine($"  Required Rod Length     : {expectedRodMm:F1} mm");
            sb.AppendLine($"  Current Rod Param       : {currentRodMm:F1} mm");

            double diffMm = expectedRodMm - currentRodMm;
            sb.AppendLine($"  Difference (exp-cur)    : {diffMm:F1} mm");

            if (expectedRodFt <= 0.001)
            {
                candidate.IsRodGeometryVerified = false;
                candidate.ConnectionVerificationFailureReason = "Expected rod length <= 0";
                sb.AppendLine($"  ERROR: Expected rod length ≤ 0 ({expectedRodMm:F1} mm). " +
                              $"Rod bottom ({actualRodBotMm:F1}) may be at or above slab ({slabBotMm:F1}). No correction.");
                return sb.ToString();
            }

            // ── Step D: Correct if deviation > tolerance ─────────────────────────────
            if (Math.Abs(diffMm) > toleranceMm)
            {
                bool ok = SetAllRodLengthParameters(instance, expectedRodFt);
                doc.Regenerate();
                double afterRodMm = GetCurrentRodLengthFt(instance) * 304.8;
                sb.AppendLine($"  Correction applied → {expectedRodMm:F1} mm (param_set={ok})");
                sb.AppendLine($"  Rod param after correction  : {afterRodMm:F1} mm");
            }
            else
            {
                sb.AppendLine($"  Rod param matches expected — no correction needed. ✓");
            }

            // ── Step E: Geometry-based closed-loop verification & correction ─────────
            var rodBounds = GetRodSolidsWorldBounds(instance);
            double targetSlabZFt = slabBottomZFt;

            if (rodBounds.Count > 0)
            {
                // Detect floor underside independently at each rod's actual XY location
                var rodFloorHits = new List<(double MinZ, double MaxZ, FloorDetectionResult? Hit)>();
                foreach (var rb in rodBounds)
                {
                    var hit = _floorService.DetectFloorAtPoint(doc, new XYZ(rb.CenterX, rb.CenterY, rb.MinZ));
                    rodFloorHits.Add((rb.MinZ, rb.MaxZ, hit));
                }

                var validHits = rodFloorHits.Where(x => x.Hit != null).ToList();
                if (validHits.Count > 0)
                {
                    var governing = validHits.OrderBy(x => x.Hit!.BottomElevationFt).First();
                    targetSlabZFt = governing.Hit!.BottomElevationFt;
                    candidate.SlabId = governing.Hit.FloorElementId;
                    candidate.SlabName = !string.IsNullOrWhiteSpace(governing.Hit.FloorName) ? governing.Hit.FloorName : candidate.SlabName;
                    candidate.SlabLevelName = !string.IsNullOrWhiteSpace(governing.Hit.LevelName) ? governing.Hit.LevelName : candidate.SlabLevelName;
                    candidate.SlabBottomElevationMm = targetSlabZFt * 304.8;
                    candidate.SlabTargetElevationMm = targetSlabZFt * 304.8;
                    slabBotMm = candidate.SlabBottomElevationMm;
                }

                double targetRodTopZFt = targetSlabZFt + extraRodFt;
                double rodTopZFtBefore = rodBounds.Max(r => r.MaxZ);
                double rodBotZFtBefore = rodBounds.Min(r => r.MinZ);
                double gapBeforeFt = targetRodTopZFt - rodTopZFtBefore;
                double gapBeforeMm = gapBeforeFt * 304.8;

                sb.AppendLine($"  Rod Bottom (geometry)       : {rodBotZFtBefore * 304.8:F1} mm");
                sb.AppendLine($"  Rod Top Before Correction   : {rodTopZFtBefore * 304.8:F1} mm");
                sb.AppendLine($"  Target Slab Underside       : {slabBotMm:F1} mm");
                sb.AppendLine($"  Target Rod Top (+Extra)     : {targetRodTopZFt * 304.8:F1} mm");
                sb.AppendLine($"  Gap Before Correction       : {gapBeforeMm:F1} mm");

                if (Math.Abs(gapBeforeMm) > toleranceMm)
                {
                    double paramNowFt = GetCurrentRodLengthFt(instance);
                    double correctedRodFt = paramNowFt + gapBeforeFt;
                    if (correctedRodFt > 0.001)
                    {
                        bool geomCorrOk = SetAllRodLengthParameters(instance, correctedRodFt);
                        doc.Regenerate();
                        sb.AppendLine($"  Geometry correction → {correctedRodFt * 304.8:F1} mm (param_set={geomCorrOk})");
                    }
                }

                // Re-measure actual geometry after regeneration
                var afterBounds = GetRodSolidsWorldBounds(instance);
                if (afterBounds.Count > 0)
                {
                    var bottomRod = afterBounds.OrderBy(r => r.MinZ).First();
                    var topRod = afterBounds.OrderByDescending(r => r.MaxZ).First();
                    double rodTopZFtAfter = topRod.MaxZ;
                    double rodBotZFtAfter = bottomRod.MinZ;

                    candidate.RodBottomXYZ = new XYZ(bottomRod.CenterX, bottomRod.CenterY, rodBotZFtAfter);
                    candidate.RodTopXYZ = new XYZ(topRod.CenterX, topRod.CenterY, rodTopZFtAfter);

                    double rodTopMm = rodTopZFtAfter * 304.8;
                    double remainGapToSlabMm = slabBotMm - rodTopMm;
                    double remainGapToTargetMm = (targetRodTopZFt * 304.8) - rodTopMm;

                    candidate.ActualRodLengthMm = (rodTopZFtAfter - rodBotZFtAfter) * 304.8;
                    candidate.GapMm = remainGapToSlabMm;
                    candidate.RodBottomOffsetFromOriginMm = (rodBotZFtAfter - instanceZFt) * 304.8;

                    bool reachesSlab = rodTopMm >= (slabBotMm - 5.0);
                    bool matchesTarget = Math.Abs(remainGapToTargetMm) <= 5.0;
                    candidate.IsRodGeometryVerified = reachesSlab && matchesTarget;

                    if (candidate.IsRodGeometryVerified)
                    {
                        candidate.ConnectionVerificationFailureReason = string.Empty;
                        sb.AppendLine("  ✓ Rod physically reaches slab underside.");
                    }
                    else if (Math.Abs(rodTopZFtAfter - rodTopZFtBefore) < 0.001 && Math.Abs(gapBeforeMm) > 5.0)
                    {
                        candidate.ConnectionVerificationFailureReason = $"Rod geometry unresponsive ({remainGapToTargetMm:F1} mm)";
                        sb.AppendLine($"  ✗ LIMITATION: Rod geometry did not respond to parameter update ({remainGapToTargetMm:F1} mm gap). Verify family definition.");
                    }
                    else if (!reachesSlab)
                    {
                        candidate.ConnectionVerificationFailureReason = $"Short by {remainGapToSlabMm:F1} mm";
                        sb.AppendLine($"  ✗ LIMITATION: {remainGapToSlabMm:F1} mm gap remains after adjustment.");
                    }
                    else
                    {
                        candidate.ConnectionVerificationFailureReason = $"Target mismatch ({remainGapToTargetMm:F1} mm)";
                        sb.AppendLine($"  ✗ LIMITATION: Rod top differs from target by {remainGapToTargetMm:F1} mm.");
                    }

                    sb.AppendLine($"  Calculated Rod Length       : {candidate.RodLengthMm:F1} mm");
                    sb.AppendLine($"  Actual Rod Length (Geom)    : {candidate.ActualRodLengthMm:F1} mm");
                    sb.AppendLine($"  Rod Top After Correction    : {rodTopMm:F1} mm");
                    sb.AppendLine($"  Remaining Gap (slab-rodTop) : {remainGapToSlabMm:F1} mm");
                }
                else
                {
                    candidate.IsRodGeometryVerified = false;
                    candidate.ConnectionVerificationFailureReason = "Rod geometry lost after regeneration";
                }
            }
            else
            {
                candidate.IsRodGeometryVerified = false;
                candidate.ConnectionVerificationFailureReason = "Rod solid geometry not detected";
                sb.AppendLine($"  Rod solid geometry not detected in family (may use sub-components or reference-line rods).");
                sb.AppendLine($"  Cannot verify physical slab connection.");
            }

            string diagText = sb.ToString();
            try
            {
                string logPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MEP_Hangers_RodDiag.log");
                System.IO.File.AppendAllText(logPath, diagText + Environment.NewLine);
            }
            catch { }
            return diagText;
        }

        private struct RodSolidBounds
        {
            public double CenterX { get; set; }
            public double CenterY { get; set; }
            public double MinZ { get; set; }
            public double MaxZ { get; set; }
        }

        private static List<RodSolidBounds> GetRodSolidsWorldBounds(FamilyInstance instance)
        {
            var results = new List<RodSolidBounds>();
            const double minRodSolidExtentFt = 10.0 / 304.8; // 10 mm minimum height to qualify as vertical rod

            try
            {
                Options opt = new Options
                {
                    DetailLevel = ViewDetailLevel.Fine,
                    ComputeReferences = false,
                    IncludeNonVisibleObjects = false
                };

                var solids = new List<Solid>();
                GeometryElement? geomElem = instance.get_Geometry(opt);
                if (geomElem != null) ExtractPhysicalSolids(geomElem, solids);

                try
                {
                    var subIds = instance.GetSubComponentIds();
                    if (subIds != null)
                    {
                        foreach (var sid in subIds)
                        {
                            if (instance.Document.GetElement(sid) is FamilyInstance subInst)
                            {
                                GeometryElement? subGeom = subInst.get_Geometry(opt);
                                if (subGeom != null) ExtractPhysicalSolids(subGeom, solids);
                            }
                        }
                    }
                }
                catch { }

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

                    double wMinX = double.MaxValue, wMaxX = double.MinValue;
                    double wMinY = double.MaxValue, wMaxY = double.MinValue;
                    double wMinZ = double.MaxValue, wMaxZ = double.MinValue;

                    foreach (var c in corners)
                    {
                        XYZ wc = t.OfPoint(c);
                        if (wc.X < wMinX) wMinX = wc.X;
                        if (wc.X > wMaxX) wMaxX = wc.X;
                        if (wc.Y < wMinY) wMinY = wc.Y;
                        if (wc.Y > wMaxY) wMaxY = wc.Y;
                        if (wc.Z < wMinZ) wMinZ = wc.Z;
                        if (wc.Z > wMaxZ) wMaxZ = wc.Z;
                    }

                    double dz = wMaxZ - wMinZ;
                    double dx = wMaxX - wMinX;
                    double dy = wMaxY - wMinY;
                    double horizExtent = Math.Max(dx, dy);

                    // Slender vertical rod: tall in Z, narrow in XY footprint
                    if (dz > minRodSolidExtentFt && horizExtent < 0.25 && dz > horizExtent * 1.5)
                    {
                        results.Add(new RodSolidBounds
                        {
                            CenterX = (wMinX + wMaxX) * 0.5,
                            CenterY = (wMinY + wMaxY) * 0.5,
                            MinZ = wMinZ,
                            MaxZ = wMaxZ
                        });
                    }
                }
            }
            catch { }

            return results;
        }

        private static bool IsLengthParameter(Parameter p)
        {
            if (p == null || p.StorageType != StorageType.Double || p.Definition == null) return false;
#if REVIT2022_OR_GREATER
            try { return p.Definition.GetDataType() == SpecTypeId.Length; } catch { return true; }
#else
            try { return p.Definition.ParameterType == ParameterType.Length; } catch { return true; }
#endif
        }

        /// <summary>
        /// Reads the current rod length from the placed instance by scanning writable length rod parameters.
        /// Returns 0 if no rod parameter is found.
        /// </summary>
        private static double GetCurrentRodLengthFt(FamilyInstance instance)
        {
            double best = 0.0;
            try
            {
                foreach (Parameter p in instance.Parameters)
                {
                    if (p == null || p.IsReadOnly || !IsLengthParameter(p)) continue;
                    if (IsRodLengthParameter(p.Definition.Name))
                    {
                        double v = p.AsDouble();
                        if (v > best) best = v;
                    }
                }
                if (best <= 0.0 && instance.Symbol != null)
                {
                    foreach (Parameter p in instance.Symbol.Parameters)
                    {
                        if (p == null || p.IsReadOnly || !IsLengthParameter(p)) continue;
                        if (IsRodLengthParameter(p.Definition.Name))
                        {
                            double v = p.AsDouble();
                            if (v > best) best = v;
                        }
                    }
                }
                // Sub-components
                if (best <= 0.0)
                {
                    var subIds = instance.GetSubComponentIds();
                    if (subIds != null)
                    {
                        foreach (var sid in subIds)
                        {
                            if (instance.Document.GetElement(sid) is FamilyInstance sub)
                            {
                                foreach (Parameter p in sub.Parameters)
                                {
                                    if (p == null || p.IsReadOnly || !IsLengthParameter(p)) continue;
                                    if (IsRodLengthParameter(p.Definition.Name))
                                    {
                                        double v = p.AsDouble();
                                        if (v > best) best = v;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return best;
        }

        /// <summary>
        /// Reads the placed family instance's physical 3D solid geometry and returns
        /// the highest Z coordinate of any vertical rod solid (in world coordinates, feet).
        /// Returns 0 if no vertical rod solid is found.
        /// </summary>
        private static double GetRodTopZFromGeometry(FamilyInstance instance)
        {
            var rodBounds = GetRodSolidsWorldBounds(instance);
            if (rodBounds.Count > 0)
            {
                return rodBounds.Max(r => r.MaxZ);
            }
            return 0.0;
        }

        private static bool IsRodLengthParameter(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string n = name.ToLowerInvariant();
            if (n.Contains("dia") || n.Contains("center") || n.Contains("spacing") || n.Contains("clearance") || n.Contains("overhang") || n.Contains("size") || n.Contains("level"))
                return false;

            if (n.Contains("rod") && (n.Contains("length") || n.Contains("height") || n.Contains("drop") ||
                                      n.Contains("offset") || n.Contains("ext") || n.Contains("dim") ||
                                      n.Contains("upper") || n.Contains("thread") ||
                                      n.EndsWith("1") || n.EndsWith("2") || n.EndsWith("l") || n.EndsWith("r") ||
                                      n.EndsWith(" left") || n.EndsWith(" right")))
            {
                return true;
            }

            return n.Equals("rod length") || n.Equals("rodlength") || n.Equals("rod_length") ||
                   n.Equals("hanger length") || n.Equals("drop length") || n.Equals("drop height") ||
                   n.Equals("hanger drop") || n.Equals("suspension length") || n.Equals("support height") ||
                   n.Equals("hanger height") || n.Equals("rod height") || n.Equals("hanger rod length") ||
                   n.Equals("hanger_rod_length") || n.Equals("rod") || n.Equals("rod 1") || n.Equals("rod 2") ||
                   n.Equals("rod1") || n.Equals("rod2") || n.Equals("rod 1 length") || n.Equals("rod 2 length") ||
                   n.Equals("rod_1_length") || n.Equals("rod_2_length");
        }

        private bool SetAllRodLengthParameters(FamilyInstance instance, double rodLengthFeet)
        {
            if (instance == null || rodLengthFeet <= 0) return false;
            bool anySet = false;

            // 1. Explicit standard names on instance
            string[] standardRodNames = new[]
            {
                "Rod Length", "RodLength", "Rod_Length", "Hanger Length", "Rod length", "ROD LENGTH",
                "Drop Length", "Drop Height", "Hanger Height", "Rod Height",
                "HANGER ROD LENGTH", "HANGER_ROD_LENGTH", "Hanger Rod Length",
                "Rod 1 Length", "Rod 1", "Rod_1_Length", "Rod1Length", "Rod Length 1", "Rod1_Length", "ROD 1 LENGTH", "Rod 1 Height", "Rod1", "Rod 1 Drop",
                "Rod 2 Length", "Rod 2", "Rod_2_Length", "Rod2Length", "Rod Length 2", "Rod2_Length", "ROD 2 LENGTH", "Rod 2 Height", "Rod2", "Rod 2 Drop",
                "Rod 3 Length", "Rod 3", "Rod_3_Length", "Rod3Length", "Rod Length 3", "Rod3_Length", "ROD 3 LENGTH", "Rod 3 Height", "Rod3", "Rod 3 Drop",
                "Rod 4 Length", "Rod 4", "Rod_4_Length", "Rod4Length", "Rod Length 4", "Rod4_Length", "ROD 4 LENGTH", "Rod 4 Height", "Rod4", "Rod 4 Drop",
                "Left Rod Length", "Left Rod", "Rod Left", "Right Rod Length", "Right Rod", "Rod Right",
                "Rod L", "Rod R", "Rod_L", "Rod_R", "Threaded Rod Length", "Threaded Rod 1 Length", "Threaded Rod 2 Length"
            };

            foreach (var name in standardRodNames)
            {
                if (SetParameterValue(instance, rodLengthFeet, name)) anySet = true;
            }

            // 2. Scan all instance double length parameters
            foreach (Parameter p in instance.Parameters)
            {
                if (p == null || p.IsReadOnly || !IsLengthParameter(p)) continue;
                if (IsRodLengthParameter(p.Definition.Name))
                {
                    p.Set(rodLengthFeet);
                    anySet = true;
                }
            }

            // 3. Scan symbol parameters ONLY if no instance parameter exists
            if (!anySet && instance.Symbol != null)
            {
                foreach (Parameter sp in instance.Symbol.Parameters)
                {
                    if (sp == null || sp.IsReadOnly || !IsLengthParameter(sp)) continue;
                    if (IsRodLengthParameter(sp.Definition.Name))
                    {
                        sp.Set(rodLengthFeet);
                        anySet = true;
                    }
                }
            }

            // 4. Scan sub-components (nested rod families)
            try
            {
                var subIds = instance.GetSubComponentIds();
                if (subIds != null && subIds.Count > 0)
                {
                    foreach (var subId in subIds)
                    {
                        if (instance.Document.GetElement(subId) is FamilyInstance subInst)
                        {
                            foreach (Parameter subP in subInst.Parameters)
                            {
                                if (subP == null || subP.IsReadOnly || !IsLengthParameter(subP)) continue;
                                if (IsRodLengthParameter(subP.Definition.Name))
                                {
                                    subP.Set(rodLengthFeet);
                                    anySet = true;
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            return anySet;
        }
    }
}
