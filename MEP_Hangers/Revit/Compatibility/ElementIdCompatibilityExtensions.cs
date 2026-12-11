using Autodesk.Revit.DB;

namespace Autodesk.Revit.DB
{
    /// <summary>
    /// Extension methods providing cross-version compatibility for ElementId
    /// across Autodesk Revit 2021 through Revit 2026+.
    /// </summary>
    public static class ElementIdCompatibilityExtensions
    {
        /// <summary>
        /// Retrieves the 64-bit integer value of the ElementId.
        /// Compatible with Revit 2021-2023 (IntegerValue) and Revit 2024-2026+ (Value).
        /// </summary>
        public static long GetIdValue(this ElementId? id)
        {
            if (id == null) return -1;
#if REVIT2024_OR_GREATER
            return id.Value;
#else
            return id.IntegerValue;
#endif
        }

        /// <summary>
        /// Creates an ElementId from a 64-bit integer ID natively.
        /// Directly invokes Revit API constructor without external runtime dependencies.
        /// </summary>
        public static ElementId ToElementIdCompat(this long id)
        {
#if REVIT2024_OR_GREATER
            return new ElementId(id);
#else
            return new ElementId((int)id);
#endif
        }

        /// <summary>
        /// Creates an ElementId from a 32-bit integer ID natively.
        /// Directly invokes Revit API constructor without external runtime dependencies.
        /// </summary>
        public static ElementId ToElementIdCompat(this int id)
        {
#if REVIT2024_OR_GREATER
            return new ElementId((long)id);
#else
            return new ElementId(id);
#endif
        }
    }
}
