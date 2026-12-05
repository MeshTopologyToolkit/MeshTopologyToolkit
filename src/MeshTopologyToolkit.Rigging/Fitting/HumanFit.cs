using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Fitting;

/// <summary>
/// Finds the joints of a standing humanoid in a mesh (in the template frame: left +X, up +Y, forward +Z) from planar cuts of the mesh.
/// The proportions between landmarks come from the human template; the landmarks come from the mesh:
/// the soles, where the two legs join (crotch), where the arms join the torso (armpits), the narrowest part of the neck, the top of the head,
/// the axes of the arms (the centres of the cuts of the arm through the arm region) and their ends (the finger tips).
/// </summary>
internal sealed class HumanFit
{
    private const int Slices = 400;

    // The hand of the template, to scale the fingers: the distance from the hand bone to the tip of the middle finger.
    private readonly float _templateHandLength;
    private readonly Vector3 _templateHandAxis;

    private readonly MeshSlicer _slicer;
    private readonly List<Vector3> _vertices;   // points all over the surface (see MeshSlicer.SurfaceSamples)
    private readonly List<string> _warnings;
    private readonly FingerMode _fingerMode;
    private readonly float _y0;
    private readonly float _y1;
    private readonly float _h;
    private readonly List<SliceRegion>?[] _cache = new List<SliceRegion>?[Slices];
    private float _cx;
    private float _fallbackZ;

    public HumanFit(MeshSlicer slicer, List<string> warnings, FingerMode fingerMode, float templateHandLength, Vector3 templateHandAxis)
    {
        _slicer = slicer;
        _warnings = warnings;
        _fingerMode = fingerMode;
        _templateHandLength = templateHandLength;
        _templateHandAxis = templateHandAxis;
        _y0 = slicer.Min.Y;
        _y1 = slicer.Max.Y;
        _h = _y1 - _y0;
        if (_h <= 0f)
            throw new InvalidOperationException("The mesh is flat");
        _vertices = slicer.SurfaceSamples(0.01f * _h);
    }

    /// <summary>The joint positions by bone name, the hand frames, the extra landmarks and whether fingers are kept.</summary>
    public Dictionary<string, Vector3> Targets { get; } = new Dictionary<string, Vector3>();

    public Dictionary<string, (Matrix4x4 Delta, float Scale)> Hands { get; } = new Dictionary<string, (Matrix4x4, float)>();

    public Dictionary<string, Vector3> Landmarks { get; } = new Dictionary<string, Vector3>();

    public bool KeepFingers { get; private set; }

    private float YAt(int k) => _y0 + _h * (k + 0.5f) / Slices;

    private int IndexOf(float y) => Math.Clamp((int)MathF.Floor((y - _y0) / _h * Slices), 0, Slices - 1);

    private List<SliceRegion> At(int k) => _cache[k] ??= _slicer.SliceHorizontal(YAt(k));

    private static float MidZ(SliceRegion r) => (r.Min.Z + r.Max.Z) * 0.5f;

    private static float MidX(SliceRegion r) => (r.Min.X + r.Max.X) * 0.5f;

    public void Run()
    {
        float h = _h;

        // ---- Legs and crotch. Two leg regions low on the body, the crotch is where one region covers both.
        SliceRegion? rightLeg = null, leftLeg = null;
        int kRef = -1;
        foreach (float rel in new[] { 0.25f, 0.2f, 0.3f, 0.15f, 0.35f })
        {
            int k = IndexOf(_y0 + rel * h);
            var legs = At(k).Where(r => r.Perimeter > 0.05f * h).OrderByDescending(r => r.Perimeter).Take(2).OrderBy(r => r.Centroid.X).ToList();
            if (legs.Count == 2)
            {
                rightLeg = legs[0];
                leftLeg = legs[1];
                kRef = k;
                break;
            }
        }
        if (rightLeg == null || leftLeg == null)
            throw new InvalidOperationException("Could not find two separate legs: the character needs a gap between its legs low down.");

        float rightX = rightLeg.Centroid.X, leftX = leftLeg.Centroid.X;
        int kCrotch = -1;
        for (int k = kRef; k < Slices; ++k)
        {
            // The legs have joined when only one piece of leg size is left between the outer edges of the legs.
            if (At(k).Count(r => r.Perimeter > 0.05f * h) == 1)
            {
                kCrotch = k;
                break;
            }
        }
        if (kCrotch < 0)
            throw new InvalidOperationException("Could not find where the legs join.");
        float crotchY = YAt(kCrotch);
        float cx = (leftX + rightX) * 0.5f;
        _cx = cx;
        _fallbackZ = MidZ(leftLeg);

        // ---- Armpits: the highest cut in which an arm is a region of its own on each side.
        int kArmpit = -1;
        for (int k = IndexOf(_y0 + 0.9f * h); k > IndexOf(crotchY + 0.08f * h); --k)
        {
            var regions = At(k);
            if (regions.Any(r => IsArmRegion(r, cx, +1)) && regions.Any(r => IsArmRegion(r, cx, -1)))
            {
                kArmpit = k;
                break;
            }
        }
        bool armsSeparate = kArmpit >= 0;
        if (!armsSeparate)
        {
            // The arms are tubes joined to the torso all along (a T pose): the armpit is where the underside of the arms near the shoulders is.
            var undersides = new List<float>();
            foreach (int side in new[] { +1, -1 })
            {
                var near = _vertices.Where(p => side * (p.X - cx) > 0.16f * h && side * (p.X - cx) < 0.24f * h && p.Y > crotchY + 0.15f * h && p.Y < _y1 - 0.08f * h).ToList();
                if (near.Count > 0)
                    undersides.Add(near.Min(p => p.Y));
            }
            float guess = undersides.Count > 0 ? undersides.Average() : crotchY + 0.26f * h;
            if (undersides.Count == 0)
                _warnings.Add("The arms touch the torso everywhere and are not out to the sides (not an A or T pose); the armpit height is a guess.");
            kArmpit = IndexOf(guess);
        }
        float armpitY = YAt(kArmpit);

        // The torso half-width just under the armpit.
        float torsoHalfWidth = 0.1f * h;
        {
            var central = CentralRegion(At(Math.Max(0, kArmpit - 3)), cx);
            if (central != null)
                torsoHalfWidth = (central.Max.X - central.Min.X) * 0.5f;
        }

        // ---- Neck: the narrowest part of the single region between the shoulders and the top of the head.
        int kNeckLow = IndexOf(armpitY + 0.04f * h), kNeckHigh = IndexOf(_y1 - 0.09f * h);
        float neckWidth = float.MaxValue;
        var widths = new List<(int K, float W)>();
        for (int k = kNeckLow; k <= kNeckHigh; ++k)
        {
            var central = CentralRegion(At(k), cx);
            if (central == null)
                continue;
            float w = (central.Max.X - central.Min.X) * 0.5f;
            widths.Add((k, w));
            neckWidth = Math.Min(neckWidth, w);
        }
        float neckMinY = widths.Count > 0
            ? widths.Where(_ => _.W <= neckWidth * 1.1f).Average(_ => YAt(_.K))
            : _y0 + 0.83f * h;
        float neckBottomY = Math.Max(neckMinY - 0.035f * h, armpitY + 0.01f * h);
        float headY = Math.Min(neckMinY + 0.035f * h, _y1 - 0.1f * h);

        // ---- Legs.
        var leg = new Dictionary<int, LegJoints>();
        foreach (int side in new[] { +1, -1 })
            leg[side] = FitLeg(side, cx, crotchY);

        var hipMid = (leg[+1].Hip + leg[-1].Hip) * 0.5f;
        var pelvis = new Vector3(cx, hipMid.Y - 0.009f * h, TorsoZ(hipMid.Y) - 0.03f * h);
        var neckBase = new Vector3(cx, neckBottomY, TorsoZ(neckBottomY));
        Targets["root"] = new Vector3(cx, _y0, pelvis.Z);
        Targets["pelvis"] = pelvis;
        float[] spineFractions = { 0.187f, 0.417f, 0.682f };
        for (int i = 0; i < 3; ++i)
        {
            float y = pelvis.Y + (neckBase.Y - pelvis.Y) * spineFractions[i];
            Targets[$"spine_0{i + 1}"] = new Vector3(cx, y, TorsoZ(y) - 0.015f * h);
        }
        Targets["neck_01"] = neckBase;
        Targets["head"] = new Vector3(cx, headY, TorsoZ(headY));
        var headRegion = CentralRegion(At(IndexOf((headY + _y1) * 0.5f)), cx);
        Targets["head_leaf"] = new Vector3(cx, _y1 - 0.005f * h, headRegion != null ? MidZ(headRegion) : TorsoZ(headY));

        foreach (int side in new[] { +1, -1 })
        {
            string s = side > 0 ? "l" : "r";
            Targets[$"thigh_{s}"] = leg[side].Hip;
            Targets[$"calf_{s}"] = leg[side].Knee;
            Targets[$"foot_{s}"] = leg[side].Ankle;
            Targets[$"ball_{s}"] = leg[side].Ball;
            Targets[$"ball_leaf_{s}"] = leg[side].Toe;
        }

        // ---- Arms.
        float shoulderHalfWidth = Math.Clamp(torsoHalfWidth + 0.02f * h, 0.09f * h, 0.14f * h);
        foreach (int side in new[] { +1, -1 })
            FitArm(side, cx, crotchY, armsSeparate ? kArmpit : -1, armpitY, shoulderHalfWidth);

        Landmarks["crotch"] = new Vector3(cx, crotchY, TorsoZ(crotchY));
        Landmarks["armpit"] = new Vector3(cx, armpitY, TorsoZ(armpitY));
        Landmarks["neck_min"] = new Vector3(cx, neckMinY, TorsoZ(neckMinY));
        foreach (var pair in Targets)
            Landmarks[pair.Key] = pair.Value;
    }

    /// <summary>The middle line of the torso: the centre of the body in the front-back direction at a height.</summary>
    private float TorsoZ(float y)
    {
        var central = CentralRegion(At(IndexOf(y)), _cx);
        return central != null ? MidZ(central) : _fallbackZ;
    }

    /// <summary>A region far enough to the side to be an arm (and not the torso, a leg or a bit of hair) that has some size.</summary>
    private bool IsArmRegion(SliceRegion r, float cx, int side)
        => r.Perimeter > 0.1f * _h && side * (r.Centroid.X - cx) > 0.1f * _h;

    private static SliceRegion? CentralRegion(List<SliceRegion> regions, float cx)
    {
        SliceRegion? best = null;
        float bestScore = float.MinValue;
        foreach (var r in regions)
        {
            // The region that contains the middle line, else the largest nearest to it.
            float score = r.Perimeter - 10f * Math.Abs(MidX(r) - cx);
            if (r.Min.X <= cx && r.Max.X >= cx)
                score += 1000f;
            if (score > bestScore)
            {
                bestScore = score;
                best = r;
            }
        }
        return best;
    }

    private struct LegJoints
    {
        public Vector3 Hip, Knee, Ankle, Ball, Toe;
    }

    private LegJoints FitLeg(int side, float cx, float crotchY)
    {
        float h = _h;
        SliceRegion? RegionAt(float y, Vector3 near)
        {
            SliceRegion? best = null;
            float bestDistance = float.MaxValue;
            foreach (var r in At(IndexOf(y)))
            {
                if (side * (r.Centroid.X - cx) <= 0f || r.Perimeter < 0.03f * h)
                    continue;
                float d = Math.Abs(r.Centroid.X - near.X);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = r;
                }
            }
            return best;
        }

        var result = new LegJoints();

        var thigh = RegionAt(crotchY - 0.03f * h, new Vector3(cx + side * 0.06f * h, 0, 0));
        var thighCentre = thigh != null ? new Vector3(thigh.Centroid.X, 0f, MidZ(thigh)) : new Vector3(cx + side * 0.06f * h, 0f, 0f);
        result.Hip = new Vector3(thighCentre.X, crotchY + 0.055f * h, thighCentre.Z);

        float ankleY = _y0 + 0.065f * h;
        var shin = RegionAt(ankleY, new Vector3(thighCentre.X, 0, 0));
        result.Ankle = shin != null
            ? new Vector3(shin.Centroid.X, ankleY, shin.Centroid.Z)
            : new Vector3(thighCentre.X, ankleY, thighCentre.Z);

        // The toe tip: the front of the foot on this side.
        float toeZ = result.Ankle.Z + 0.15f * h;
        float soleBand = _y0 + 0.04f * h;
        bool found = false;
        float maxZ = float.MinValue;
        foreach (var p in _vertices)
        {
            if (p.Y > soleBand || side * (p.X - cx) <= 0f || Math.Abs(p.X - result.Ankle.X) > 0.1f * h)
                continue;
            maxZ = Math.Max(maxZ, p.Z);
            found = true;
        }
        if (found && maxZ > result.Ankle.Z)
            toeZ = maxZ;
        else
            _warnings.Add($"Could not find the toes of the {(side > 0 ? "left" : "right")} foot; the toe is a guess.");

        result.Ball = new Vector3(result.Ankle.X, _y0 + 0.012f * h, result.Ankle.Z + 0.65f * (toeZ - result.Ankle.Z));
        result.Toe = new Vector3(result.Ankle.X, _y0 + 0.008f * h, toeZ);

        // The knee: on the line from the hip to the ankle at the template's proportion, put in the middle of the cut of the leg there.
        var knee = result.Hip + (result.Ankle - result.Hip) * 0.484f;
        var cut = NearestRegion(_slicer.Slice(knee, result.Ankle - result.Hip), knee, 0.08f * h);
        result.Knee = cut != null ? cut.Centroid : knee;
        return result;
    }

    private static SliceRegion? NearestRegion(List<SliceRegion> regions, Vector3 point, float maxDistance)
    {
        SliceRegion? best = null;
        float bestDistance = maxDistance;
        foreach (var r in regions)
        {
            float d = Vector3.Distance(r.Centroid, point);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = r;
            }
        }
        return best;
    }

    private void FitArm(int side, float cx, float crotchY, int kArmpit, float armpitY, float shoulderHalfWidth)
    {
        float h = _h;
        string s = side > 0 ? "l" : "r";
        string sideName = side > 0 ? "left" : "right";

        // The axis of the arm: the main direction of the vertices well out to the side of the torso (cuts would give a vertical axis for an arm held
        // horizontally, whose cuts differ in height only).
        var samples = new List<(Vector3 P, float W)>();
        foreach (var p in _vertices)
        {
            if (side * (p.X - cx) > 0.16f * h && p.Y > crotchY + 0.02f * h && p.Y < _y1 - 0.08f * h)
                samples.Add((p, 1f));
        }

        Vector3 axisPoint, axis;
        if (samples.Count >= 20)
        {
            axis = PrincipalAxis(samples, out axisPoint);
        }
        else
        {
            _warnings.Add($"The {sideName} arm could not be traced; it is a guess towards the side.");
            axisPoint = new Vector3(cx + side * 0.2f * h, armpitY, 0f);
            axis = new Vector3(side, 0f, 0f);
        }
        if (side * axis.X < 0f)
            axis = -axis;

        // The end of the arm: the farthest point along the axis among the vertices near it.
        float tMax = float.MinValue;
        foreach (var p in _vertices)
        {
            if (side * (p.X - cx) < 0.1f * h || p.Y < crotchY - 0.05f * h || p.Y > armpitY + 0.2f * h)
                continue;
            var rel = p - axisPoint;
            float t = Vector3.Dot(rel, axis);
            if ((rel - axis * t).Length() > 0.1f * h)
                continue;
            tMax = Math.Max(tMax, t);
        }
        var tipSum = Vector3.Zero;
        int tipCount = 0;
        foreach (var p in _vertices)
        {
            if (side * (p.X - cx) < 0.1f * h || p.Y < crotchY - 0.05f * h || p.Y > armpitY + 0.2f * h)
                continue;
            var rel = p - axisPoint;
            float t = Vector3.Dot(rel, axis);
            if ((rel - axis * t).Length() > 0.1f * h || t < tMax - 0.02f * h)
                continue;
            tipSum += p;
            ++tipCount;
        }
        var tip = tipCount > 0 ? tipSum / tipCount : axisPoint + axis * 0.4f * h;

        // The shoulder joint: where the axis is a shoulder's width from the middle line.
        Vector3 shoulder;
        if (Math.Abs(axis.X) > 0.3f)
        {
            float ts = (cx + side * shoulderHalfWidth - axisPoint.X) / axis.X;
            shoulder = axisPoint + axis * ts;
        }
        else
        {
            shoulder = new Vector3(cx + side * shoulderHalfWidth, armpitY + 0.025f * h, axisPoint.Z);
        }

        // The line of the arm bends (the forearm often swings forward), so it says where the shoulder is across and up, not how far forward:
        // the joint is in the body, a little behind its middle.
        shoulder.Z = TorsoZ(shoulder.Y) - 0.02f * h;

        var shoulderToTip = tip - shoulder;
        float length = shoulderToTip.Length();
        var direction = shoulderToTip / Math.Max(length, 1e-6f);

        // The wrist: the thinnest cut of the arm where the forearm ends and the hand begins. The size of a cut is the outline of everything near the axis
        // (a hand with separate fingers is several pieces).
        float wristFraction = 0.74f;
        {
            const float First = 0.6f, Step = 0.02f;
            var sizes = new List<float>();
            for (float f = First; f <= 0.9f + 1e-4f; f += Step)
            {
                var point = shoulder + shoulderToTip * f;
                float size = _slicer.Slice(point, direction).Where(r => Vector3.Distance(r.Centroid, point) < 0.08f * h).Sum(r => r.Perimeter);
                sizes.Add(size);
            }
            int best = 0;
            for (int i = 1; i < sizes.Count; ++i)
            {
                if (sizes[i] < sizes[best])
                    best = i;
            }
            SkeletonFitter.Log?.Invoke($"{sideName} wrist profile: " + string.Join(" ", sizes.Select((v, i) => $"{First + Step * i:0.00}:{v / h:0.000}")));
            if (best > 1 && best < sizes.Count - 2)
                wristFraction = First + Step * best;
            else
                _warnings.Add($"The wrist of the {sideName} arm is not clear in the mesh; it is at the template's proportion.");
        }
        var wrist = shoulder + shoulderToTip * wristFraction;
        var wristCut = NearestRegion(_slicer.Slice(wrist, direction), wrist, 0.06f * h);
        if (wristCut != null)
            wrist = wristCut.Centroid;

        var elbow = shoulder + shoulderToTip * 0.376f;
        var elbowCut = NearestRegion(_slicer.Slice(elbow, direction), elbow, 0.06f * h);
        if (elbowCut != null)
            elbow = elbowCut.Centroid;

        // The clavicle starts near the middle line a little under and in front of the shoulder.
        var clavicle = new Vector3(cx + side * 0.012f * h, shoulder.Y - 0.013f * h, shoulder.Z + 0.075f * h);

        Targets[$"clavicle_{s}"] = clavicle;
        Targets[$"upperarm_{s}"] = shoulder;
        Targets[$"lowerarm_{s}"] = elbow;
        Targets[$"hand_{s}"] = wrist;
        Landmarks[$"tip_{s}"] = tip;

        FitHand(side, s, wrist, tip, direction);
    }

    private void FitHand(int side, string s, Vector3 wrist, Vector3 tip, Vector3 armDirection)
    {
        float h = _h;
        var handVector = tip - wrist;
        float handLength = handVector.Length();
        var d = handLength > 1e-6f ? handVector / handLength : armDirection;

        // The way the fingers spread: the main direction of the hand's vertices across its axis.
        var points = new List<(Vector3 P, float W)>();
        foreach (var p in _vertices)
        {
            var rel = p - wrist;
            float t = Vector3.Dot(rel, d);
            if (t < 0f || t > handLength * 1.02f || (rel - d * t).Length() > 0.5f * handLength)
                continue;
            var across = rel - d * t;
            points.Add((across, 1f));
        }
        Vector3 spread;
        if (points.Count >= 6)
            spread = PrincipalAxis(points, out _);
        else
            spread = Vector3.UnitZ;

        // The template's hand: its axis side-to-side and its spread across.
        var arc = TemplatePoser.Arc(side > 0 ? _templateHandAxis : new Vector3(-_templateHandAxis.X, _templateHandAxis.Y, _templateHandAxis.Z), d);
        var templateSpread = Vector3.TransformNormal(Vector3.UnitZ, arc);
        var a = templateSpread - d * Vector3.Dot(templateSpread, d);
        var b = spread - d * Vector3.Dot(spread, d);
        if (a.LengthSquared() < 1e-12f || b.LengthSquared() < 1e-12f)
        {
            Hands[$"hand_{s}"] = (arc, handLength / _templateHandLength);
        }
        else
        {
            if (Vector3.Dot(a, b) < 0f)
                b = -b;
            float angle = MathF.Atan2(Vector3.Dot(d, Vector3.Cross(a, b)), Vector3.Dot(a, b));
            Hands[$"hand_{s}"] = (arc * TemplatePoser.Twist(d, angle), handLength / _templateHandLength);
        }

        // Fingers: separate pieces in the cuts across the outer part of the hand.
        int maxPieces = 0;
        foreach (float u in new[] { 0.5f, 0.65f, 0.8f, 0.92f })
        {
            var cut = _slicer.Slice(wrist + handVector * u, d);
            int pieces = cut.Count(r => r.Perimeter > 0.008f * h && Vector3.Distance(r.Centroid, wrist + handVector * u) < 0.5f * handLength);
            maxPieces = Math.Max(maxPieces, pieces);
        }
        Landmarks[$"hand_pieces_{s}"] = new Vector3(maxPieces, 0f, 0f);
        bool separate = maxPieces >= 3;
        switch (_fingerMode)
        {
            case FingerMode.Full:
                KeepFingers = true;
                break;
            case FingerMode.None:
                break;
            default:
                // Both hands decide together: the first one to say yes keeps the fingers.
                if (separate)
                    KeepFingers = true;
                break;
        }
    }

    /// <summary>The main direction of weighted points (power iteration on their covariance) and their weighted centre.</summary>
    private static Vector3 PrincipalAxis(IReadOnlyList<(Vector3 P, float W)> points, out Vector3 centre)
    {
        double total = 0, mx = 0, my = 0, mz = 0;
        foreach (var (p, w) in points)
        {
            total += w;
            mx += w * p.X; my += w * p.Y; mz += w * p.Z;
        }
        if (total <= 0)
        {
            centre = Vector3.Zero;
            return Vector3.UnitX;
        }
        mx /= total; my /= total; mz /= total;
        double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach (var (p, w) in points)
        {
            double dx = p.X - mx, dy = p.Y - my, dz = p.Z - mz;
            xx += w * dx * dx; xy += w * dx * dy; xz += w * dx * dz;
            yy += w * dy * dy; yz += w * dy * dz; zz += w * dz * dz;
        }
        double vx = 1, vy = 0.1, vz = 0.01;
        for (int i = 0; i < 64; ++i)
        {
            double nx = xx * vx + xy * vy + xz * vz;
            double ny = xy * vx + yy * vy + yz * vz;
            double nz = xz * vx + yz * vy + zz * vz;
            double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-20)
                break;
            vx = nx / len; vy = ny / len; vz = nz / len;
        }
        centre = new Vector3((float)mx, (float)my, (float)mz);
        return new Vector3((float)vx, (float)vy, (float)vz);
    }
}
