using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

// The same tracker the sword box uses, copied under another name so TangibleBox stays untouched.
// Joins several marker poses into one box pose, smooths it and predicts ahead.
// It learns where each face sits by watching pairs of faces, so the box needs no measuring.
public class ShieldBox
{
    public struct Seen
    {
        public int Id;
        public Vector3 Pos;
        public Quaternion Rot;
        public float Facing; // 1 = marker faces the camera, 0 = edge-on
        public float Error;  // fit error in pixels
    }

    public struct Face { public Vector3 Pos; public Quaternion Rot; }

    class Lesson { public List<Vector3> P = new List<Vector3>(); public List<Quaternion> Q = new List<Quaternion>(); }

    public int AnchorId = 30;
    public Vector3 Centre = new Vector3(0, 0, -0.045f); // middle of the box, seen from the anchor marker
    public float MinCutoff = 1.5f, SpeedGain = 60f, TurnGain = 6f;
    public readonly SortedDictionary<int, Face> Faces = new SortedDictionary<int, Face>();
    public bool HasPose;
    public float LastTime = -99f;
    public int Rejected;
    public float RawJitterMm, FilteredJitterMm;

    readonly Dictionary<int, Lesson> lessons = new Dictionary<int, Lesson>();
    const int LessonSize = 20;
    Vector3 pos, vel, spin, rawPos; // spin: axis times radians per second
    Quaternion rot, rawRot;
    int jumps;

    public void Measure(List<Seen> seen, float time)
    {
        if (!Faces.ContainsKey(AnchorId))
            foreach (var s in seen)
                if (s.Id == AnchorId)
                {
                    Faces[AnchorId] = new Face { Pos = Vector3.zero, Rot = Quaternion.identity };
                    break;
                }

        // 1. Every known face votes for where the box is.
        Vector3 p = Vector3.zero;
        Quaternion q = Quaternion.identity;
        float total = 0f;
        for (int pass = 0; pass < 2; pass++)
        {
            Vector3 sum = Vector3.zero;
            Quaternion mean = Quaternion.identity;
            float w = 0f;
            foreach (var s in seen)
            {
                Face f;
                if (!Faces.TryGetValue(s.Id, out f)) continue;
                Quaternion bq = s.Rot * Quaternion.Inverse(f.Rot);
                Vector3 bp = s.Pos + bq * (Centre - f.Pos);
                float vote = Mathf.Clamp(s.Facing, 0.05f, 1f) / (0.5f + s.Error);
                // Second pass: ignore a face that disagrees with the rest.
                if (pass == 1 && (Quaternion.Angle(bq, q) > 12f || Vector3.Distance(bp, p) > 0.025f)) vote *= 0.05f;
                w += vote;
                sum += bp * vote;
                mean = w == vote ? bq : Quaternion.Slerp(mean, bq, vote / w);
            }
            if (w <= 0f) return;
            p = sum * (1f / w);
            q = mean;
            total = w;
        }
        if (total <= 0f) return;

        Learn(seen, p, q);
        Filter(p, q, time);
    }

    void Learn(List<Seen> seen, Vector3 p, Quaternion q)
    {
        bool good = false;
        foreach (var s in seen) if (Faces.ContainsKey(s.Id) && s.Facing > 0.35f && s.Error < 2f) good = true;
        if (!good) return;
        Quaternion inv = Quaternion.Inverse(q);
        foreach (var s in seen)
        {
            if (Faces.ContainsKey(s.Id) || s.Facing < 0.35f || s.Error > 2f) continue;
            Lesson l;
            if (!lessons.TryGetValue(s.Id, out l)) lessons[s.Id] = l = new Lesson();
            l.P.Add(Centre + inv * (s.Pos - p));
            l.Q.Add(inv * s.Rot);
            if (l.P.Count < LessonSize) continue;

            Vector3 mp = Vector3.zero;
            Quaternion mq = l.Q[0];
            for (int i = 0; i < l.P.Count; i++)
            {
                mp += l.P[i] * (1f / l.P.Count);
                if (i > 0) mq = Quaternion.Slerp(mq, l.Q[i], 1f / (i + 1));
            }
            int agree = 0;
            for (int i = 0; i < l.P.Count; i++)
                if (Vector3.Distance(l.P[i], mp) < 0.012f && Quaternion.Angle(l.Q[i], mq) < 8f) agree++;
            if (agree >= LessonSize * 0.8f)
            {
                Faces[s.Id] = new Face { Pos = mp, Rot = mq };
                lessons.Remove(s.Id);
                return;
            }
            l.P.RemoveRange(0, LessonSize / 2);
            l.Q.RemoveRange(0, LessonSize / 2);
        }
    }

    void Filter(Vector3 p, Quaternion q, float time)
    {
        float dt = time - LastTime;
        if (!HasPose || dt > 0.4f) { Restart(p, q, time); return; }
        if (dt <= 0.001f) return;

        Vector3 guess = pos + vel * dt;
        if (Vector3.Distance(p, guess) > 0.12f || Quaternion.Angle(q, Turn(rot, spin, dt)) > 50f)
        {
            // One wild reading is a mistake; three in a row means the box really moved.
            Rejected++;
            if (++jumps >= 3) Restart(p, q, time);
            return;
        }
        jumps = 0;

        Vector3 rawVel = (p - rawPos) * (1f / dt);
        Vector3 rawSpin = Spin(rawRot, q) * (1f / dt);
        float a = Alpha(6f, dt);
        vel = Vector3.Lerp(vel, rawVel, a);
        spin = Vector3.Lerp(spin, rawSpin, a);

        Vector3 before = pos;
        // Steady when still, quick when moving (the One Euro filter idea).
        pos = Vector3.Lerp(pos, p, Alpha(MinCutoff + SpeedGain * vel.magnitude, dt));
        rot = Quaternion.Slerp(rot, q, Alpha(MinCutoff + TurnGain * spin.magnitude, dt));
        if (vel.magnitude < 0.03f)
        {
            RawJitterMm = Mathf.Lerp(RawJitterMm, 1000f * Vector3.Distance(p, rawPos), 0.03f);
            FilteredJitterMm = Mathf.Lerp(FilteredJitterMm, 1000f * Vector3.Distance(pos, before), 0.03f);
        }
        rawPos = p;
        rawRot = q;
        LastTime = time;
    }

    void Restart(Vector3 p, Quaternion q, float time)
    {
        pos = rawPos = p;
        rot = rawRot = q;
        vel = spin = Vector3.zero;
        LastTime = time;
        HasPose = true;
        jumps = 0;
    }

    // 0 = still, 1 = clearly moving
    public float Moving
    {
        get { return Mathf.Clamp01(Mathf.Max((vel.magnitude - 0.05f) / 0.15f, (spin.magnitude - 0.3f) / 0.7f)); }
    }

    public void Predict(float now, float amount, out Vector3 p, out Quaternion q)
    {
        float lead = Mathf.Clamp(now - LastTime, 0f, 0.12f) * amount;
        // Fade prediction out when nearly still, so it does not magnify noise.
        p = pos + vel * (lead * Mathf.Clamp01((vel.magnitude - 0.03f) / 0.07f));
        q = Turn(rot, spin, lead * Mathf.Clamp01((spin.magnitude - 0.2f) / 0.5f));
    }

    static float Alpha(float cutoff, float dt)
    {
        float tau = 1f / (6.2832f * cutoff);
        return dt / (dt + tau);
    }

    static Vector3 Spin(Quaternion a, Quaternion b)
    {
        Quaternion d = b * Quaternion.Inverse(a);
        if (d.w < 0f) d = new Quaternion(-d.x, -d.y, -d.z, -d.w);
        var v = new Vector3(d.x, d.y, d.z);
        float s = v.magnitude;
        if (s < 1e-6f) return Vector3.zero;
        return v * (2f * Mathf.Atan2(s, d.w) / s);
    }

    static Quaternion Turn(Quaternion q, Vector3 spin, float t)
    {
        float r = spin.magnitude * t;
        if (r < 1e-6f) return q;
        return Quaternion.AngleAxis(r * 57.29578f, spin.normalized) * q;
    }

    public string[] Save()
    {
        var c = CultureInfo.InvariantCulture;
        var lines = new List<string>();
        foreach (var kv in Faces)
        {
            var f = kv.Value;
            lines.Add(string.Format(c, "{0},{1:R},{2:R},{3:R},{4:R},{5:R},{6:R},{7:R}", kv.Key,
                f.Pos.x, f.Pos.y, f.Pos.z, f.Rot.x, f.Rot.y, f.Rot.z, f.Rot.w));
        }
        return lines.ToArray();
    }

    public void Load(string[] lines)
    {
        var c = CultureInfo.InvariantCulture;
        foreach (var line in lines)
        {
            var a = line.Split(',');
            if (a.Length != 8) continue;
            var v = new float[7];
            for (int i = 0; i < 7; i++) v[i] = float.Parse(a[i + 1], c);
            Faces[int.Parse(a[0], c)] = new Face { Pos = new Vector3(v[0], v[1], v[2]), Rot = new Quaternion(v[3], v[4], v[5], v[6]) };
        }
        if (!Faces.ContainsKey(AnchorId)) Faces.Clear();
    }
}
