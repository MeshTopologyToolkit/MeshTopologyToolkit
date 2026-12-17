using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>
/// One bone of a <see cref="Rig"/>. The rest transform is <b>local</b> (relative to the parent bone; a root bone is relative to the world),
/// in canonical space.
/// </summary>
public sealed record RigBone(int Id, string Name, int Parent, Vector3 Position, Quaternion Rotation);

/// <summary>
/// A skeleton: bones in depth first order (parents before children), plus an optional pose (a local rotation per bone on top of the rest
/// pose). Immutable: every change returns a new rig.
/// </summary>
public sealed class Rig
{
    private readonly Dictionary<int, int> _index = new();
    private readonly Matrix4x4[] _worldRest;

    public Rig(IEnumerable<RigBone> bones, string? template = null, IReadOnlyDictionary<int, Quaternion>? pose = null)
    {
        Bones = Order(bones.ToList());
        Template = template;
        Pose = pose == null ? new Dictionary<int, Quaternion>() : pose.Where(p => Bones.Any(b => b.Id == p.Key) && p.Value != Quaternion.Identity).ToDictionary(p => p.Key, p => p.Value);
        for (int i = 0; i < Bones.Count; ++i)
            _index[Bones[i].Id] = i;
        _worldRest = new Matrix4x4[Bones.Count];
        for (int i = 0; i < Bones.Count; ++i)
        {
            var local = Local(Bones[i].Position, Bones[i].Rotation);
            _worldRest[i] = Bones[i].Parent >= 0 && _index.TryGetValue(Bones[i].Parent, out var p) ? local * _worldRest[p] : local;
        }
    }

    public IReadOnlyList<RigBone> Bones { get; }

    /// <summary>The name of the template the skeleton came from (a <c>SkeletonType</c>), or null for a hand made one.</summary>
    public string? Template { get; }

    /// <summary>The local pose rotations by bone ID; bones that are not listed are at rest.</summary>
    public IReadOnlyDictionary<int, Quaternion> Pose { get; }

    public bool IsPosed => Pose.Count > 0;

    public RigBone? Find(int id) => _index.TryGetValue(id, out var i) ? Bones[i] : null;

    public int IndexOf(int id) => _index.TryGetValue(id, out var i) ? i : -1;

    public IEnumerable<RigBone> Children(int id) => Bones.Where(b => b.Parent == id);

    public int NextId => Bones.Count == 0 ? 0 : Bones.Max(b => b.Id) + 1;

    private static Matrix4x4 Local(Vector3 position, Quaternion rotation) =>
        Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(rotation)) * Matrix4x4.CreateTranslation(position);

    /// <summary>The rest transform of a bone in world space (row-vector convention).</summary>
    public Matrix4x4 WorldRest(int id) => _worldRest[_index[id]];

    public Vector3 WorldRestPosition(int id) => WorldRest(id).Translation;

    public Quaternion WorldRestRotation(int id) => Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(WorldRest(id)));

    /// <summary>The posed transform of every bone in world space, in <see cref="Bones"/> order.</summary>
    public Matrix4x4[] WorldPose()
    {
        var world = new Matrix4x4[Bones.Count];
        for (int i = 0; i < Bones.Count; ++i)
        {
            var b = Bones[i];
            var rotation = Pose.TryGetValue(b.Id, out var q) ? q * b.Rotation : b.Rotation;
            var local = Local(b.Position, rotation);
            world[i] = b.Parent >= 0 && _index.TryGetValue(b.Parent, out var p) ? local * world[p] : local;
        }
        return world;
    }

    public Matrix4x4[] WorldRestAll() => (Matrix4x4[])_worldRest.Clone();

    // ---- edits (each returns a new rig) ----

    public Rig WithPose(IReadOnlyDictionary<int, Quaternion> pose) => new(Bones, Template, pose);

    public Rig WithBonePose(int id, Quaternion rotation)
    {
        var pose = new Dictionary<int, Quaternion>(Pose);
        if (rotation == Quaternion.Identity)
            pose.Remove(id);
        else
            pose[id] = Quaternion.Normalize(rotation);
        return new Rig(Bones, Template, pose);
    }

    public Rig ClearPose() => IsPosed ? new Rig(Bones, Template) : this;

    public Rig WithTemplate(string? template) => new(Bones, template, Pose);

    public Rig Rename(int id, string name) =>
        Find(id) is { } b && !string.IsNullOrWhiteSpace(name) ? Replace(b with { Name = name.Trim() }) : this;

    /// <summary>Adds a bone with its joint at <paramref name="worldPosition"/>, under <paramref name="parent"/> (-1 for a root), keeping the parent's orientation.</summary>
    public Rig AddBone(string name, int parent, Vector3 worldPosition, out int id)
    {
        id = NextId;
        var parentWorld = parent >= 0 && _index.ContainsKey(parent) ? WorldRest(parent) : Matrix4x4.Identity;
        parent = parent >= 0 && _index.ContainsKey(parent) ? parent : -1;
        Matrix4x4.Invert(parentWorld, out var inverse);
        // The new bone has no rotation of its own, so its world orientation is its parent's.
        var local = Vector3.Transform(worldPosition, inverse);
        var bones = Bones.Append(new RigBone(id, name, parent, local, Quaternion.Identity));
        return new Rig(bones, Template, Pose);
    }

    /// <summary>Removes a bone; its children move up to its parent and keep their world position and orientation.</summary>
    public Rig RemoveBone(int id)
    {
        if (Find(id) is not { } removed)
            return this;
        var bones = new List<RigBone>();
        var worldOfChildren = Children(id).ToDictionary(c => c.Id, c => WorldRest(c.Id));
        foreach (var b in Bones)
            if (b.Id != id)
                bones.Add(b);
        var withoutBone = new Rig(bones.Select(b => b.Parent == id ? b with { Parent = removed.Parent } : b), Template, Pose.Where(p => p.Key != id).ToDictionary(p => p.Key, p => p.Value));
        var result = withoutBone;
        foreach (var (childId, world) in worldOfChildren)
            result = result.WithWorld(childId, world);
        return result;
    }

    /// <summary>Moves the joint of a bone to a world position. Its children keep their world position (their local offsets change).</summary>
    public Rig MoveJoint(int id, Vector3 worldPosition)
    {
        if (Find(id) is not { } b)
            return this;
        var worldOfChildren = Descendants(id).ToDictionary(c => c, c => WorldRest(c));
        var parentWorld = b.Parent >= 0 && _index.ContainsKey(b.Parent) ? WorldRest(b.Parent) : Matrix4x4.Identity;
        Matrix4x4.Invert(parentWorld, out var inverse);
        var moved = Replace(b with { Position = Vector3.Transform(worldPosition, inverse) });
        foreach (var child in Children(id).Select(c => c.Id))
            moved = moved.WithWorld(child, worldOfChildren[child]);
        return moved;
    }

    /// <summary>Gives a bone another parent (-1 for none) without moving it in world space.</summary>
    public Rig Reparent(int id, int parent)
    {
        if (Find(id) is not { } b || parent == id || Descendants(id).Contains(parent) || b.Parent == parent)
            return this;
        var world = WorldRest(id);
        return Replace(b with { Parent = parent }).WithWorld(id, world);
    }

    public IEnumerable<int> Descendants(int id)
    {
        foreach (var child in Children(id))
        {
            yield return child.Id;
            foreach (var d in Descendants(child.Id))
                yield return d;
        }
    }

    private Rig Replace(RigBone bone) => new(Bones.Select(b => b.Id == bone.Id ? bone : b), Template, Pose);

    /// <summary>Sets the local transform of a bone so that its world rest transform is <paramref name="world"/> (with its current parent).</summary>
    private Rig WithWorld(int id, Matrix4x4 world)
    {
        var b = Find(id)!;
        var parentWorld = b.Parent >= 0 && _index.ContainsKey(b.Parent) ? WorldRest(b.Parent) : Matrix4x4.Identity;
        Matrix4x4.Invert(parentWorld, out var inverse);
        var local = world * inverse;
        Matrix4x4.Decompose(local, out _, out var rotation, out var translation);
        return Replace(b with { Position = translation, Rotation = Quaternion.Normalize(rotation) });
    }

    private static List<RigBone> Order(List<RigBone> bones)
    {
        var ids = bones.Select(b => b.Id).ToHashSet();
        var result = new List<RigBone>(bones.Count);
        var added = new HashSet<int>();
        void Visit(RigBone bone)
        {
            if (!added.Add(bone.Id))
                return;
            result.Add(bone);
            foreach (var child in bones.Where(b => b.Parent == bone.Id))
                Visit(child);
        }
        // Roots: no parent, or a parent that does not exist.
        foreach (var root in bones.Where(b => b.Parent < 0 || !ids.Contains(b.Parent)))
            Visit(root with { Parent = ids.Contains(root.Parent) ? root.Parent : -1 });
        return result;
    }
}
