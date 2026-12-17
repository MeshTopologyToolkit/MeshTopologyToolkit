namespace MeshTopologyToolkit.EditablePoly;

/// <summary>What the Export dialog asks for; applied to the exported container only, never to the document.</summary>
public sealed record ExportOptions
{
    public bool SelectedOnly { get; init; }
    public bool IncludeHidden { get; init; }

    /// <summary>Uniform scale of the exported geometry (0.01 for centimeters).</summary>
    public float Scale { get; init; } = 1f;

    /// <summary>All objects are baked into one mesh at their world positions.</summary>
    public bool MergeObjects { get; init; }

    public bool FlipV { get; init; }

    /// <summary>Each object's transform is baked into its vertices, so every node has an identity transform.</summary>
    public bool PivotAtOrigin { get; init; }

    /// <summary>Normals and tangents are written (needed for normal maps).</summary>
    public bool Tangents { get; init; }

    /// <summary>The skeleton and the skin weights are written (skinned objects are baked to world space; not combined with merging).</summary>
    public bool IncludeRig { get; init; } = true;
}
