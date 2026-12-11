namespace MEP_Hangers.Domain.Enums
{
    public enum MepCategory
    {
        Pipe,
        Duct,
        CableTray
    }

    public enum SelectionScope
    {
        SelectedElements,
        ActiveView,
        EntireModel
    }

    public enum SupportStatus
    {
        Clear,
        Warning,
        Clash,
        NoSlabFound,
        Placed,
        Failed,
        Invalid
    }

    public enum ClashStatus
    {
        Clear,
        Warning,
        Clash
    }

    public enum DuctShape
    {
        Rectangular,
        Round,
        Oval,
        Unknown
    }
}
