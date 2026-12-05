namespace MeshTopologyToolkit.Bsp;

/// <summary>
/// Reader for the model formats of the Quake engine family: Half-Life MDL (version 10, skeletal animation), Quake MDL (version 6) and Quake II MD2 (version 8) and Quake III MD3 (version 15) and Source MDL (versions 44 to 49, skeletal); the Quake ones animate vertices, which become morph targets.
/// Other formats of <c>.mdl</c> (Urho3D, ...) are not claimed: the reader checks the magic number and returns false for them.
/// Geometry is returned in model space; <see cref="FileContainer.FileToGltfTransform"/> converts Z-up model units to Y-up metres.
/// </summary>
public class GameModelFileFormat : IFileFormat
{
    static readonly SupportedExtension[] _extensions = new[] {
        new SupportedExtension("Half-Life / Quake / Source model", ".mdl"),
        new SupportedExtension("Quake II model", ".md2"),
        new SupportedExtension("Quake III model", ".md3"),
    };

    public GameModelFileFormat() : this(new GameModelReadOptions())
    {
    }

    public GameModelFileFormat(GameModelReadOptions options)
    {
        Options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public GameModelReadOptions Options { get; }

    public SpaceTransform FormatToGltfTransform => new SpaceTransform(SpaceTransform.X_ZY, Options.Scale);

    public IReadOnlyList<SupportedExtension> SupportedExtensions => _extensions;

    public bool TryRead(IFileSystemEntry entry, out FileContainer content)
    {
        if (TryReadModel(entry, out var model))
        {
            content = model.Content;
            return true;
        }
        content = new FileContainer();
        return false;
    }

    /// <summary>Reads a model like <see cref="TryRead"/>, and also returns the data a game needs besides the geometry: sequences, attachments, body parts, skin families.</summary>
    public bool TryReadModel(IFileSystemEntry entry, out GameModel model)
    {
        model = null!;
        byte[] raw;
        using (var stream = entry.OpenRead())
        {
            if (stream == null) return false;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            raw = ms.ToArray();
        }

        if (HalfLifeMdlReader.IsHalfLife(raw))
            return HalfLifeMdlReader.TryRead(entry, raw, Options, out model);
        if (SourceMdlReader.IsSource(raw))
            return SourceMdlReader.TryRead(entry, raw, Options, out model);
        if (QuakeMdlReader.IsQuake(raw))
            return QuakeMdlReader.TryRead(entry, raw, Options, out model);
        if (Md3Reader.IsMd3(raw))
            return Md3Reader.TryRead(entry, raw, Options, out model);
        if (Md2Reader.IsMd2(raw))
            return Md2Reader.TryRead(entry, raw, Options, out model);
        return false;
    }

    public bool TryWrite(IFileSystemEntry entry, FileContainer content) => false;
}
