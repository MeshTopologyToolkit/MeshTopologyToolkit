using System.Numerics;

namespace MeshTopologyToolkit.Viewer.Playback;

using Animation = MeshTopologyToolkit.Animation;

/// <summary>
/// Plays one <see cref="MeshTopologyToolkit.Animation"/> at a time on a scene by writing <see cref="Node.Transform"/>
/// of the animated nodes. The scene is expected to be owned by the viewer (it is modified). The original transforms of every
/// animated node are remembered so that stopping, seeking or switching clips restores the rest pose exactly.
/// </summary>
public sealed class AnimationPlayer
{
    private readonly IReadOnlyList<Animation> _clips;
    private readonly Dictionary<Node, ITransform> _rest = new();
    private readonly Dictionary<Node, float[]?> _restMorphWeights = new();
    private float _time;

    public AnimationPlayer(Node sceneRoot, IReadOnlyList<Animation> clips)
    {
        _clips = clips;
        foreach (var clip in clips)
        {
            clip.Bind(sceneRoot);
            foreach (var track in clip.Tracks)
            {
                if (track.Target != null && !_rest.ContainsKey(track.Target))
                    _rest.Add(track.Target, track.Target.Transform);
                if (track.Target != null && track.MorphWeights != null && !_restMorphWeights.ContainsKey(track.Target))
                    _restMorphWeights.Add(track.Target, track.Target.MorphWeights);
            }
        }
    }

    public IReadOnlyList<Animation> Clips => _clips;

    /// <summary>Index of the current clip in <see cref="Clips"/>, or -1 when nothing is selected.</summary>
    public int CurrentIndex { get; private set; } = -1;

    public Animation? Current => CurrentIndex >= 0 && CurrentIndex < _clips.Count ? _clips[CurrentIndex] : null;

    /// <summary>Playback position in seconds from the start of the current clip (0..<see cref="Duration"/>).</summary>
    public float Time => _time;

    public float Duration => Current?.Duration ?? 0f;

    /// <summary>Playback speed multiplier; negative values play backwards.</summary>
    public float Speed { get; set; } = 1f;

    public bool Loop { get; set; } = true;

    public bool IsPlaying { get; private set; }

    /// <summary>Raised every time the pose of the scene was rewritten.</summary>
    public event Action? PoseChanged;

    /// <summary>Selects a clip, restores the rest pose and starts playing it from the beginning.</summary>
    public void Play(int clipIndex)
    {
        if (clipIndex < 0 || clipIndex >= _clips.Count)
            throw new ArgumentOutOfRangeException(nameof(clipIndex));
        RestorePose();
        CurrentIndex = clipIndex;
        _time = Speed < 0f ? Duration : 0f;
        IsPlaying = true;
        ApplyPose();
    }

    public void Pause() => IsPlaying = false;

    /// <summary>Continues playback. When a non-looping clip is parked at its end it restarts from the opposite end.</summary>
    public void Resume()
    {
        if (Current == null)
            return;
        if (!Loop)
        {
            if (Speed > 0f && _time >= Duration)
                _time = 0f;
            else if (Speed < 0f && _time <= 0f)
                _time = Duration;
        }
        IsPlaying = true;
    }

    /// <summary>Stops playback, deselects the clip and restores the rest pose.</summary>
    public void Stop()
    {
        IsPlaying = false;
        CurrentIndex = -1;
        _time = 0f;
        RestorePose();
        PoseChanged?.Invoke();
    }

    /// <summary>Moves to <paramref name="time"/> (wrapped when <see cref="Loop"/> is set, clamped otherwise) and applies the pose.</summary>
    public void Seek(float time)
    {
        if (Current == null)
            return;
        _time = Normalize(time, out _);
        ApplyPose();
    }

    /// <summary>Advances playback by <paramref name="deltaSeconds"/> and applies the pose. Returns true if the pose was rewritten.</summary>
    public bool Update(float deltaSeconds)
    {
        if (!IsPlaying || Current == null)
            return false;

        float next = _time + deltaSeconds * Speed;
        _time = Normalize(next, out bool hitEnd);
        if (hitEnd)
            IsPlaying = false;
        ApplyPose();
        return true;
    }

    private float Normalize(float time, out bool hitEnd)
    {
        hitEnd = false;
        float duration = Duration;
        if (duration <= 0f)
        {
            hitEnd = !Loop;
            return 0f;
        }
        if (Loop)
        {
            if (time >= 0f && time <= duration)
                return time;
            float m = time % duration;
            return m < 0f ? m + duration : m;
        }
        if (time >= duration)
        {
            hitEnd = true;
            return duration;
        }
        if (time <= 0f)
        {
            hitEnd = true;
            return 0f;
        }
        return time;
    }

    /// <summary>
    /// Runs <paramref name="action"/> (for example saving the scene) with the rest pose applied, then puts the pose of the
    /// current clip and time back. Playback state is not changed.
    /// </summary>
    public void WithRestPose(Action action)
    {
        RestorePose();
        try
        {
            action();
        }
        finally
        {
            if (Current != null)
                ApplyPose();
        }
    }

    private void RestorePose()
    {
        foreach (var pair in _rest)
            pair.Key.Transform = pair.Value;
        foreach (var pair in _restMorphWeights)
            pair.Key.MorphWeights = pair.Value;
    }

    private void ApplyPose()
    {
        var clip = Current;
        if (clip != null)
        {
            float t = clip.StartTime + _time;
            foreach (var track in clip.Tracks)
            {
                var node = track.Target;
                if (node == null || !_rest.TryGetValue(node, out var restTransform))
                    continue;
                var rest = restTransform.ToTRS();
                Vector3 translation = track.Translation != null ? track.Translation.Evaluate(t) : rest.Translation;
                Quaternion rotation = track.Rotation != null ? track.Rotation.Evaluate(t) : rest.Rotation;
                Vector3 scale = track.Scale != null ? track.Scale.Evaluate(t) : rest.Scale;
                node.Transform = new TRSTransform(translation, rotation, scale);

                if (track.MorphWeights != null && track.MorphWeights.WeightCount > 0)
                {
                    // A new array each time: the rest weights may be the array the node had before the first clip.
                    var weights = new float[track.MorphWeights.WeightCount];
                    track.MorphWeights.Evaluate(t, weights);
                    node.MorphWeights = weights;
                }
            }
        }
        PoseChanged?.Invoke();
    }
}
