using System.Numerics;

namespace MeshTopologyToolkit.Bsp;

/// <summary>An animation sequence of a game model.</summary>
public sealed class GameModelSequence
{
    internal GameModelSequence(string name, float fps, int frameCount, bool looping, int activity, Vector3 linearMovement, IReadOnlyList<GameModelEvent> events)
    {
        Name = name;
        Fps = fps;
        FrameCount = frameCount;
        Looping = looping;
        Activity = activity;
        LinearMovement = linearMovement;
        Events = events;
    }

    public string Name { get; }
    public float Fps { get; }
    public int FrameCount { get; }
    public bool Looping { get; }

    /// <summary>The engine activity number (walk, run, idle, ...); 0 when none.</summary>
    public int Activity { get; }

    /// <summary>Movement over the whole sequence in model units, which the game applies to the entity. It is not part of the clip.</summary>
    public Vector3 LinearMovement { get; }

    public IReadOnlyList<GameModelEvent> Events { get; }

    /// <summary>The clip's name in <see cref="FileContainer.Animations"/>, or null when animations were not read.</summary>
    public string? AnimationName { get; internal set; }
}

/// <summary>An event that fires at a frame of a sequence (a sound, a muzzle flash, a footstep).</summary>
public sealed class GameModelEvent
{
    internal GameModelEvent(int frame, int id, string options)
    {
        Frame = frame;
        Id = id;
        Options = options;
    }

    public int Frame { get; }
    public int Id { get; }
    public string Options { get; }
}

/// <summary>A named point on a bone (Half-Life attachment) or a tag (Quake III).</summary>
public sealed class GameModelAttachment
{
    internal GameModelAttachment(string name, string? bone, Vector3 origin)
    {
        Name = name;
        Bone = bone;
        Origin = origin;
    }

    public string Name { get; }
    public string? Bone { get; }

    /// <summary>The offset in the space of the bone, in model units.</summary>
    public Vector3 Origin { get; }
}

/// <summary>A group of alternative submodels (heads, weapons) of which a model shows one.</summary>
public sealed class GameModelBodyPart
{
    internal GameModelBodyPart(string name, IReadOnlyList<string> models, int selected)
    {
        Name = name;
        Models = models;
        Selected = selected;
    }

    public string Name { get; }
    public IReadOnlyList<string> Models { get; }

    /// <summary>The submodel that is in the scene.</summary>
    public int Selected { get; }
}

/// <summary>A game model read with <see cref="GameModelFileFormat.TryReadModel"/>: the scene and the data of the model that does not fit in a scene.</summary>
public sealed class GameModel
{
    internal GameModel(FileContainer content, string format, SpaceTransform transform)
    {
        Content = content;
        Format = format;
        Transform = transform;
    }

    public FileContainer Content { get; }

    /// <summary>"HalfLife", "Quake", "Quake2", "Quake3" or "Source".</summary>
    public string Format { get; }

    public SpaceTransform Transform { get; }

    public IReadOnlyList<GameModelSequence> Sequences { get; internal set; } = Array.Empty<GameModelSequence>();
    public IReadOnlyList<GameModelAttachment> Attachments { get; internal set; } = Array.Empty<GameModelAttachment>();
    public IReadOnlyList<GameModelBodyPart> BodyParts { get; internal set; } = Array.Empty<GameModelBodyPart>();

    /// <summary>The number of skin families the model offers.</summary>
    public int SkinFamilies { get; internal set; } = 1;

    public Vector3 BoundsMin { get; internal set; }
    public Vector3 BoundsMax { get; internal set; }
    public Vector3 EyePosition { get; internal set; }
}
