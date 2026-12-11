using Autodesk.Revit.DB;
using MEP_Hangers.Domain.Enums;

namespace MEP_Hangers.Domain.Models
{
    public class SupportCandidate
    {
        public string SupportId { get; set; } = string.Empty;
        public ElementId MepElementId { get; set; } = ElementId.InvalidElementId;
        public MepCategory MepCategory { get; set; }
        
        public XYZ Position { get; set; } = XYZ.Zero;          // Support placement point (at bottom boundary)
        public XYZ CenterlinePosition { get; set; } = XYZ.Zero; // MEP centerline point at this station
        public double BottomOffsetMm { get; set; }              // Offset from centerline to bottom boundary (+ clearance)
        public double BottomBoundaryElevationMm { get; set; }   // Elevation of bottom boundary
        
        public XYZ Direction { get; set; } = XYZ.BasisX;
        public XYZ UpDirection { get; set; } = XYZ.BasisZ;
        public XYZ MepDirection { get; set; } = XYZ.BasisX;  // MEP run direction (unit vector)
        public bool IsVertical { get; set; }                  // True when MEP element runs along Z

        // Effective boundary dimensions derived from MEP geometry + insulation + clearance offset
        public double EffectiveWidthMm { get; set; }
        public double EffectiveHeightMm { get; set; }
        public double EffectiveDiameterMm { get; set; }
        
        public double DistanceFromStartMm { get; set; }
        public double DistanceFromEndMm { get; set; }
        public double ElevationMm { get; set; }
        public double ElevationFromLevelMm { get; set; }
        
        public ElementId LevelId { get; set; } = ElementId.InvalidElementId;
        public string LevelName { get; set; } = string.Empty;
        
        public bool RequiresSlab { get; set; } = true;
        public ElementId SlabId { get; set; } = ElementId.InvalidElementId;
        public string SlabName { get; set; } = "None";
        public string SlabLevelName { get; set; } = string.Empty;
        public double SlabBottomElevationMm { get; set; }
        public double SlabTopElevationMm { get; set; }
        public double SlabTargetElevationMm { get; set; }
        public double RodLengthMm { get; set; }
        public double RodDiameterMm { get; set; } = 10.0;
        
        public ElementId FamilySymbolId { get; set; } = ElementId.InvalidElementId;
        public string FamilyName { get; set; } = string.Empty;
        public string TypeName { get; set; } = string.Empty;
        
        public SupportStatus Status { get; set; } = SupportStatus.Clear;
        public ClashStatus ClashStatus { get; set; } = ClashStatus.Clear;
        public List<string> Warnings { get; set; } = new();
        public List<ClashResult> Clashes { get; set; } = new();

        public ElementId PlacedInstanceId { get; set; } = ElementId.InvalidElementId;

        // Multi-Layer Support properties
        public bool IsMultiLayer { get; set; }
        public int LayerCount { get; set; } = 1;
        public string LayerDetails { get; set; } = string.Empty;
        public List<ElementId> MappedTrayIds { get; set; } = new();
        public Dictionary<int, double> LayerElevationsMm { get; set; } = new();

        // Combine Selection (Shared Multi-Service Trapeze) properties
        public bool IsCombineGroup { get; set; }
        public List<ElementId> ContainedElementIds { get; set; } = new();
        public string CombineArrangementDetails { get; set; } = string.Empty;

        // Chilled Water Multi-Pipe Group properties
        public bool IsChilledWaterGroup { get; set; }
        public string GroupId { get; set; } = string.Empty;
        public int GroupPipeCount { get; set; } = 1;
        public double GroupSpanMm { get; set; }
        public double RodCentersSpanMm { get; set; }
        public double PipeToRodClearanceMm { get; set; }
        public double ChannelOverhangMm { get; set; }
        public double RingClearanceMm { get; set; } = 0.5;
        public XYZ GroupCenterPosition { get; set; } = XYZ.Zero;
        public string PipeSpacingDetails { get; set; } = string.Empty;
        public List<ElementId> ContainedPipeIds { get; set; } = new();
        public List<XYZ> PipeCenterPoints { get; set; } = new();
        public List<double> PipeDiametersMm { get; set; } = new();
        public List<double> RingInnerDiametersMm { get; set; } = new();
        public List<double> RingInnerRadiiMm { get; set; } = new();
        public List<double> PipeSpacingsMm { get; set; } = new();
        public List<double> PipeOffsetsFromLeftMm { get; set; } = new();
        public List<double> PipeOffsetsFromCenterMm { get; set; } = new();
        public List<DynamicFamilyParameter> DynamicParameters { get; set; } = new();

        // ── Computed display properties for DataGrid columns ──────────────────────
        /// <summary>Short display ID: "TRAP-0001" or "SUP-0001".</summary>
        public string DisplayId => string.IsNullOrEmpty(SupportId) ? "(no id)" : SupportId;

        /// <summary>Human-readable XY location: "X=12345, Y=67890" in mm.</summary>
        public string LocationText
        {
            get
            {
                if (Position == null || Position.IsZeroLength()) return "—";
                double xMm = Math.Round(Position.X * 304.8, 0);
                double yMm = Math.Round(Position.Y * 304.8, 0);
                return $"X={xMm:F0}, Y={yMm:F0}";
            }
        }

        /// <summary>Frame / channel width in mm: GroupSpanMm if set, else EffectiveWidthMm.</summary>
        public double FrameWidthMm => GroupSpanMm > 0 ? GroupSpanMm : EffectiveWidthMm;

        /// <summary>Rod-centres distance in mm.</summary>
        public double RodDistanceMm => RodCentersSpanMm;

        /// <summary>Level name + relative elevation for display.</summary>
        public string LevelElevText
        {
            get
            {
                if (string.IsNullOrEmpty(LevelName)) return $"{ElevationFromLevelMm:F0} mm";
                return $"{LevelName} | +{ElevationFromLevelMm:F0} mm";
            }
        }

        // ── 9 User-Requested Connection & Diagnostic Properties ───────────────────
        /// <summary>1. Selected MEP ElementId display string.</summary>
        public string MepElementIdText => MepElementId != ElementId.InvalidElementId ? MepElementId.GetIdValue().ToString() : "—";

        /// <summary>2. MEP Level display string.</summary>
        public string MepLevelText => !string.IsNullOrWhiteSpace(LevelName) ? LevelName : "—";

        /// <summary>3. Detected Floor ElementId display string.</summary>
        public string DetectedFloorIdText => SlabId != ElementId.InvalidElementId ? SlabId.GetIdValue().ToString() : "No Floor";

        /// <summary>4. Detected Floor Level display string.</summary>
        public string DetectedFloorLevelText => !string.IsNullOrWhiteSpace(SlabLevelName) ? SlabLevelName : (!string.IsNullOrWhiteSpace(LevelName) ? LevelName : "—");

        /// <summary>5. Actual Floor Underside Elevation in mm.</summary>
        public string ActualFloorUndersideText => SlabBottomElevationMm > 0 ? $"{SlabBottomElevationMm:F0} mm" : "—";

        /// <summary>Offset (mm) from family insertion origin to actual rod bottom in family local geometry.</summary>
        public double RodBottomOffsetFromOriginMm { get; set; }

        /// <summary>6. Actual Rod Bottom Connection Elevation in mm.</summary>
        public double RodBottomElevationMm =>
            (Position != null ? (Position.Z * 304.8) : BottomBoundaryElevationMm) + RodBottomOffsetFromOriginMm;
        public string RodBottomElevationText => $"{RodBottomElevationMm:F0} mm";

        /// <summary>7. Calculated Rod Length in mm (Floor Underside - Actual Rod Bottom).</summary>
        public string CalculatedRodLengthText => RodLengthMm > 0 ? $"{RodLengthMm:F0} mm" : "—";

        /// <summary>Actual placed rod length in mm measured from Revit solid geometry after placement.</summary>
        public double ActualRodLengthMm { get; set; }

        /// <summary>Actual rod bottom XYZ in Revit internal units (feet) from placed solid geometry.</summary>
        public XYZ? RodBottomXYZ { get; set; }

        /// <summary>Actual rod top XYZ in Revit internal units (feet) from placed solid geometry.</summary>
        public XYZ? RodTopXYZ { get; set; }

        /// <summary>Remaining gap (mm) between slab underside and actual placed rod top.</summary>
        public double RemainingGapMm { get; set; }

        /// <summary>Alias for RemainingGapMm (mm) between slab underside and actual placed rod top.</summary>
        public double GapMm
        {
            get => RemainingGapMm;
            set => RemainingGapMm = value;
        }

        /// <summary>True only when final physical rod geometry has been verified after regeneration.</summary>
        public bool IsRodGeometryVerified { get; set; }

        /// <summary>Reason why physical rod geometry verification failed, if applicable.</summary>
        public string ConnectionVerificationFailureReason { get; set; } = string.Empty;

        /// <summary>Display string for post-placement actual rod length.</summary>
        public string ActualRodLengthText =>
            ActualRodLengthMm > 0
                ? $"{ActualRodLengthMm:F0} mm (Gap: {RemainingGapMm:F1} mm)"
                : "— (Not Placed)";

        /// <summary>Actual Rod Bottom XYZ in mm.</summary>
        public string RodBottomXyzText
        {
            get
            {
                if (RodBottomXYZ == null) return "— (Not Placed)";
                return $"X={RodBottomXYZ.X * 304.8:F0}, Y={RodBottomXYZ.Y * 304.8:F0}, Z={RodBottomXYZ.Z * 304.8:F0}";
            }
        }

        /// <summary>8. Final Rod Top XYZ in mm.</summary>
        public string FinalRodTopXyzText
        {
            get
            {
                if (RodTopXYZ == null) return "— (Not Placed)";
                return $"X={RodTopXYZ.X * 304.8:F0}, Y={RodTopXYZ.Y * 304.8:F0}, Z={RodTopXYZ.Z * 304.8:F0}";
            }
        }

        /// <summary>9. Floor Connection Status — only reports Connected after physical rod geometry verification.</summary>
        public string FloorConnectionStatus
        {
            get
            {
                if (SlabId == ElementId.InvalidElementId || SlabBottomElevationMm <= 0)
                    return "No Floor Detected";

                if (PlacedInstanceId == ElementId.InvalidElementId)
                    return "Floor Detected (Not Placed)";

                if (IsRodGeometryVerified)
                {
                    return string.IsNullOrWhiteSpace(SlabName) || SlabName == "Structural Slab"
                        ? $"Connected (#{SlabId.GetIdValue()})"
                        : $"Connected ({SlabName})";
                }

                return string.IsNullOrWhiteSpace(ConnectionVerificationFailureReason)
                    ? $"Not Connected (Gap: {RemainingGapMm:F1} mm)"
                    : $"Not Connected ({ConnectionVerificationFailureReason})";
            }
        }
    }
}





