namespace MeshTopologyToolkit.EditablePoly;

/// <summary>
/// How a polygon is mapped onto a trim sheet. Connected polygons with the same <see cref="Group"/> form one chart that is
/// fitted to one trim row as a whole.
/// </summary>
/// <param name="Group">Chart number; keeps neighbouring charts with equal settings apart.</param>
/// <param name="Trim">The row of the trim sheet, or -1 for the row that matches the chart height best.</param>
/// <param name="Rotation">Extra turns of the chart by 90 degrees.</param>
/// <param name="Scale">Scale of the texture along the trim (1 is world scale).</param>
/// <param name="OffsetU">Offset along the trim as a share of the trim width.</param>
/// <param name="CutBevels">The chart is cut at the bevel lines so the bevels keep their true size.</param>
public readonly record struct TrimAssignment(int Group, int Trim = -1, int Rotation = 0, bool FlipU = false, bool FlipV = false, float Scale = 1f, float OffsetU = 0f, bool CutBevels = false);
