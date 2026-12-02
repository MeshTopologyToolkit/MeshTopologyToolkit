using System.Numerics;

namespace MeshTopologyToolkit.Viewer.Playback;

using Animation = MeshTopologyToolkit.Animation;

/// <summary>Outcome of <see cref="AnimationImport.AddClips"/>.</summary>
public sealed class ImportResult
{
    /// <summary>Clips that were added to the target (a clip without any matching track is skipped).</summary>
    public List<Animation> Added { get; } = new();

    /// <summary>Names of the clips skipped because none of their tracks matched a node.</summary>
    public List<string> Skipped { get; } = new();

    public int TracksMatched { get; set; }
    public int TracksUnmatched { get; set; }

    /// <summary>Distinct node names of the tracks that were dropped.</summary>
    public List<string> UnmatchedNodes { get; } = new();

    public int ClipsAdded => Added.Count;

    public string Describe(string? source = null)
    {
        if (ClipsAdded == 0)
            return $"No clips imported{(source != null ? " from " + source : "")}: no bone names matched the model.";
        var text = $"Imported {ClipsAdded} clip{(ClipsAdded == 1 ? "" : "s")}{(source != null ? " from " + source : "")} ({TracksMatched} tracks matched";
        if (TracksUnmatched > 0)
        {
            var sample = string.Join(", ", UnmatchedNodes.Take(3));
            text += $", {TracksUnmatched} unmatched: {sample}{(UnmatchedNodes.Count > 3 ? ", ..." : "")}";
        }
        return text + ")";
    }
}

/// <summary>Moves animation clips between files by node name.</summary>
public static class AnimationImport
{
    /// <summary>Deep copy of a clip that is not bound to any scene: tracks keep only the name of the node they animate.</summary>
    public static Animation Detach(Animation source, string? name = null)
    {
        var result = new Animation(name ?? source.Name);
        foreach (var track in source.Tracks)
        {
            result.Tracks.Add(new AnimationTrack(null, track.NodeName)
            {
                Translation = CopyVector3(track.Translation),
                Rotation = CopyQuaternion(track.Rotation),
                Scale = CopyVector3(track.Scale),
            });
        }
        return result;
    }

    /// <summary>
    /// Copies <paramref name="clips"/> into <paramref name="target"/>, binding their tracks to the nodes of
    /// <paramref name="targetRoot"/> by name. Tracks without a matching node are dropped; clips left without tracks are skipped.
    /// Clip names are made unique among the animations of the target.
    /// </summary>
    public static ImportResult AddClips(FileContainer target, Node targetRoot, IEnumerable<Animation> clips, string? fallbackName = null)
    {
        var result = new ImportResult();
        var unmatchedNames = new HashSet<string>();
        int index = 0;
        foreach (var source in clips)
        {
            ++index;
            var baseName = !string.IsNullOrEmpty(source.Name) ? source.Name! : (fallbackName ?? "Clip") + (index > 1 ? $" {index}" : "");
            var clip = Detach(source, baseName);
            clip.Bind(targetRoot);

            int matched = 0;
            for (int i = clip.Tracks.Count - 1; i >= 0; --i)
            {
                var track = clip.Tracks[i];
                if (track.Target != null)
                {
                    ++matched;
                    continue;
                }
                result.TracksUnmatched++;
                var unmatched = track.NodeName ?? "(unnamed)";
                if (unmatchedNames.Add(unmatched))
                    result.UnmatchedNodes.Add(unmatched);
                clip.Tracks.RemoveAt(i);
            }

            if (matched == 0)
            {
                result.Skipped.Add(baseName);
                continue;
            }

            clip.Name = UniqueName(target, baseName);
            result.TracksMatched += matched;
            target.Animations.Add(clip);
            result.Added.Add(clip);
        }
        return result;
    }

    private static string UniqueName(FileContainer target, string name)
    {
        var existing = new HashSet<string?>(target.Animations.Select(a => a.Name));
        if (!existing.Contains(name))
            return name;
        for (int n = 2; ; ++n)
        {
            var candidate = $"{name} ({n})";
            if (!existing.Contains(candidate))
                return candidate;
        }
    }

    private static AnimationCurve<Vector3>? CopyVector3(AnimationCurve<Vector3>? curve)
    {
        if (curve == null)
            return null;
        var copy = AnimationCurve.CreateVector3(curve.Interpolation);
        copy.Keys.AddRange(curve.Keys);
        return copy;
    }

    private static AnimationCurve<Quaternion>? CopyQuaternion(AnimationCurve<Quaternion>? curve)
    {
        if (curve == null)
            return null;
        var copy = AnimationCurve.CreateQuaternion(curve.Interpolation);
        copy.Keys.AddRange(curve.Keys);
        return copy;
    }
}
