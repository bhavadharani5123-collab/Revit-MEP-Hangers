using MEP_Hangers.Domain.Enums;

namespace MEP_Hangers.Domain.Models
{
    public class SupportRule
    {
        public MepCategory MepCategory { get; set; } = MepCategory.Pipe;
        public string TargetFamilyCategory { get; set; } = "Pipe Accessories";
        public string SelectedFamilyName { get; set; } = string.Empty;
        public string SelectedTypeName { get; set; } = string.Empty;
        public long SelectedSymbolIdValue { get; set; }
        public long TargetLevelIdValue { get; set; } = 0;
        public string TargetLevelName { get; set; } = string.Empty;

        // Spacing rules (in mm)
        public double SupportSpacingMm { get; set; } = 1200.0;
        public double FirstOffsetMm { get; set; } = 200.0;
        public double LastOffsetMm { get; set; } = 0.0; // Default is 0 per requirements
        public bool PlaceNearBothEnds { get; set; } = true;
        public bool SelectContinuousRun { get; set; } = true; // Tab / whole continuity run selection
        public double FittingAvoidanceOffsetMm { get; set; } = 50.0; // Shift 30-60mm when candidate falls in/near fitting

        // Boundary & Elevation Rules (in mm)
        public double BoundaryOffsetMm { get; set; } = 25.0;
        public double SideClearanceMm { get; set; } = 10.0; // Added 10mm left side and right side for support width (default: 10mm, user adjustable)
        public double ChannelOverhangMm { get; set; } = 20.0; // Overhang past rod centers
        public double PipeClearanceMm { get; set; } = 0.0;
        public double CableTrayClearanceMm { get; set; } = 0.5;
        public double DuctClearanceMm { get; set; } = 1.0;
        public bool IncludeInsulation { get; set; } = true;
        public bool IncludeFittings { get; set; } = true;
        public bool IncludeBoundaryInClashDetection { get; set; } = true;

        // Elevation settings
        public string ElevationSource { get; set; } = "Actual MEP Geometry";
        public bool UseIndividualElementElevation { get; set; } = true;
        public bool CalculateCenterAutomatically { get; set; } = true;
        public bool Rotate90Degrees { get; set; } = true;
        public double CustomRotationAngleDeg { get; set; } = 0.0;

        // Structural Floor & Rod rules
        public bool DetectStructuralFloor { get; set; } = true;
        public string RodFixedTo { get; set; } = "Top of Floor (Slab)";
        public bool EnableManualExtraRodHeight { get; set; } = false;
        public double AdditionalRodHeightMm { get; set; } = 24.0;

        // Clash rules
        public bool SkipClashingSupports { get; set; } = true;

        // Multi-Layer Support rules
        public bool EnableMultiLayerSupport { get; set; }
        public string MultiLayerSupportType { get; set; } = "3Layer";
        public int MultiLayerCount { get; set; } = 3;
        public bool IsManualLayerMapping { get; set; } = true;
        public double LayerSpacingL1ToL2Mm { get; set; } = 150.0;
        public double LayerSpacingL2ToL3Mm { get; set; } = 150.0;
        public bool ValidateLayerOrder { get; set; } = true;
        public bool FollowActualTrayElevation { get; set; } = true;
        public bool DetectVerticalTransitions { get; set; } = true;

        // Chilled Water Supports rules
        public bool GroupParallelPipes { get; set; } = true;
        public bool SameDirection { get; set; } = true;
        public bool SameElevation { get; set; } = true;
        public bool CenterSupportOnPipeGroup { get; set; } = true;
        public bool MaintainPipeSeparation { get; set; } = true;
        public bool FollowSlopedPipes { get; set; } = true;
        public double ChilledWaterElevationToleranceMm { get; set; } = 50.0;
        public double ChilledWaterMaxPipeSpacingMm { get; set; } = 600.0;
        public double ChilledWaterBoundaryOffsetMm { get; set; } = 50.0;
        public double ChilledWaterPipeToRodClearanceMm { get; set; } = 10.0;
        public double ChilledWaterChannelOverhangMm { get; set; } = 20.0;
        public double ChilledWaterBottomClearanceMm { get; set; } = 0.0;
        public double ChilledWaterRingClearanceMm { get; set; } = 0.5;
        public double ChilledWaterDefaultInsulationThicknessMm { get; set; } = 25.0;
        public double ChilledWaterFirstOffsetMm { get; set; } = 200.0;
        public double ChilledWaterSupportSpacingMm { get; set; } = 1200.0;
        public string ChilledWaterFamilyName { get; set; } = string.Empty;
        public string ChilledWaterTypeName { get; set; } = string.Empty;
        public long ChilledWaterSymbolIdValue { get; set; }

        // Combine Selection (Shared Trapeze Multi-Service) rules
        public double CombineSupportSpacingMm { get; set; } = 1200.0;
        public double CombineFirstOffsetMm { get; set; } = 200.0;
        public double CombineLastOffsetMm { get; set; } = 0.0;
        public double CombineRodToServiceClearanceMm { get; set; } = 10.0;
        public double CombineChannelOverhangMm { get; set; } = 20.0;
        public double CombineElevationToleranceMm { get; set; } = 150.0;
        public double CombineMaxServiceSpacingMm { get; set; } = 800.0;
        public string CombineFamilyCategory { get; set; } = "Structural Framing";
        public string CombineFamilyName { get; set; } = string.Empty;
        public string CombineTypeName { get; set; } = string.Empty;
        public long CombineSymbolIdValue { get; set; }

        // Dynamic Parameter Overrides
        public List<DynamicFamilyParameter> DynamicParameters { get; set; } = new();
    }
}




