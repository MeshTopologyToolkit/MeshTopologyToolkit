using MeshTopologyToolkit.UltimateTrim;

namespace MeshTopologyToolkit.TrimGenerator
{
    internal static class TrimSheetOptions
    {
        /// <summary>The trim sheet from a sheet file or from the trim heights of the command line. Null when neither is given.</summary>
        public static TrimSheet? Resolve(string? sheetFile, int[]? trimHeight, int width, int bevelWidth, float widthInUnits)
        {
            if (!string.IsNullOrEmpty(sheetFile))
                return TrimSheet.Load(sheetFile);
            if (trimHeight == null || trimHeight.Length == 0)
                return null;
            return new TrimSheet(trimHeight, width, bevelWidth, widthInUnits);
        }
    }
}
