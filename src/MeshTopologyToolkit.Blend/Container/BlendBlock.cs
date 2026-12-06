namespace MeshTopologyToolkit.Blend;

/// <summary>
/// One block of a .blend file: an array of <see cref="Count"/> structs (or raw bytes when <see cref="SdnaIndex"/> is 0).
/// </summary>
public sealed class BlendBlock
{
    /// <summary>Four character block code, e.g. "DATA", "GLOB", "DNA1", or a two character ID code such as "OB" or "ME".</summary>
    public string Code { get; internal set; } = "";

    /// <summary>Index into the SDNA struct table.</summary>
    public int SdnaIndex { get; internal set; }

    /// <summary>Address the block had in memory when the file was written. Pointers in other blocks refer to this.</summary>
    public ulong OldPointer { get; internal set; }

    /// <summary>Number of bytes in the block.</summary>
    public long Length { get; internal set; }

    /// <summary>Number of structs in the block.</summary>
    public long Count { get; internal set; }

    /// <summary>Offset of the block's payload in <see cref="BlendFile.Data"/>.</summary>
    public int DataOffset { get; internal set; }

    /// <summary>Index of the ID block (OB, ME, ...) this block belongs to, or -1. Old pointers of DATA blocks are only unique per owner.</summary>
    public int OwnerIndex { get; internal set; }

    /// <summary>True for ID blocks: the code has two characters.</summary>
    public bool IsId { get; internal set; }

    public override string ToString() => $"{Code} sdna={SdnaIndex} count={Count} len={Length}";
}
