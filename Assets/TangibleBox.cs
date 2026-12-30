using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

// Tangible controller: tracks a real box from several markers and locks a virtual object to it.
// Needs MarkerBridge.java in Assets/Plugins/Android. Replaces LiveMarkerBox.
public class TangibleBox : MonoBehaviour
{
    public enum Prop { Sword, Torch, Clipboard, PlainBox }

    [Header("Drag PassthroughMat here")]
    public Material source;
    public string textureProperty = "_BaseMap";

    [Header("The real box")]
    public float markerSize = 0.05f;     // black square, metres
    [Tooltip("Looking at the ID 10 face: X = side to side, Y = along the sword, Z = front to back")]
    public Vector3 boxShape = new Vector3(0.100f, 0.072f, 0.092f);
    [Tooltip("How far the middle of the face is from the middle of the ID 10 marker (right, up)")]
    public Vector2 faceCentre = new Vector2(-0.003f, -0.002f);
    public int anchorId = 10;            // this face is the front; its top edge points along the sword
    public int firstId = 10;
    public int lastId = 15;

    [Header("The virtual object")]
    public Prop prop = Prop.Sword;
    public float turnObject = 0f;        // try 90, 180 or 270 if it points the wrong way

    [Header("Feel")]
    [Range(0f, 1.2f)] public float prediction = 1f;    // 0 = off. Higher = less lag, too high overshoots
    [Range(0.5f, 10f)] public float steadiness = 1.5f; // lower = steadier when still
    [Range(0f, 1f)] public float handMotion = 0.7f;    // how much the hand carries the box between camera images
    public float handSeconds = 4f;                     // follow the hand this long with no marker visible
    public bool useHands = true;
    public bool relearnFaces = false;                  // tick after gluing markers differently

    // Quest 3 passthrough camera, measured from this headset at 1280 x 960
    const float RefWidth = 1280f, RefFx = 866.96f, RefFy = 866.96f, RefCx = 641.25f, RefCy = 481.85f;

    readonly BoxTracker box = new BoxTracker();
    readonly List<BoxTracker.Seen> seen = new List<BoxTracker.Seen>();
    readonly Dictionary<int, GameObject> plates = new Dictionary<int, GameObject>();
    readonly Dictionary<int, float> plateUntil = new Dictionary<int, float>();
    GameObject held;
    static TangibleBox active;
    SwordModel sword;

    Component camAccess;
    MethodInfo getPose;
    PropertyInfo isUpdated, stamp;
    AndroidJavaClass bridge;

    // shared with the detection thread
    Thread worker;
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    volatile bool running;
    volatile string problem = "";
    int flipHits;
    bool flip = true, flipLocked;

    // One camera image on its way through. Reading back and detecting overlap, so no time is wasted waiting.
    class Shot { public byte[] Rgba; public int W, H; public Pose Cam; public float Time, Ms; public float[] Result; }
    readonly object gate = new object();
    readonly Stack<Shot> free = new Stack<Shot>();
    readonly Queue<Shot> done = new Queue<Shot>();
    Shot waiting;
    bool reading;

    // hand fallback
    OVRSkeleton[] skeletons;
    float nextSkeletonSearch;
    OVRSkeleton gripHand;
    Vector3 gripPos;
    Quaternion gripRot;
    bool gripValid;

    int frames, framesWithMarker, viewMarker, viewHand, viewHold;
    float msSum, ageSum, nextStats;
    string statsPath, layoutPath;
    int savedFaces;

    void Start()
    {
        var others = FindObjectsByType<TangibleBox>(FindObjectsSortMode.None);
        if (others.Length > 1 && active != null && active != this)
        {
            enabled = false; // a second copy would draw a second sword
            return;
        }
        active = this;
        try { OVRPlugin.systemDisplayFrequency = 90f; } catch { }
        statsPath = Path.Combine(Application.persistentDataPath, "box_stats.txt");
        layoutPath = Path.Combine(Application.persistentDataPath, "box_layout.txt");
        box.AnchorId = anchorId;
        box.Centre = new Vector3(faceCentre.x, faceCentre.y, -boxShape.z * 0.5f);
        box.MinCutoff = steadiness;
        try
        {
            if (relearnFaces) File.Delete(layoutPath);
            else if (File.Exists(layoutPath)) box.Load(File.ReadAllLines(layoutPath));
            savedFaces = box.Faces.Count;

            foreach (var c in GetComponents<Component>())
            {
                if (!c.GetType().Name.Contains("PassthroughCameraAccess")) continue;
                camAccess = c;
                getPose = c.GetType().GetMethod("GetCameraPose", Type.EmptyTypes);
                isUpdated = c.GetType().GetProperty("IsUpdatedThisFrame");
                stamp = c.GetType().GetProperty("Timestamp");
            }
            if (camAccess == null || getPose == null) throw new Exception("PassthroughCameraAccess not found on this object");
            if (source == null) throw new Exception("Source is empty: drag PassthroughMat into it");
            held = BuildProp();
            held.SetActive(false);
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var loader = new AndroidJavaClass("org.opencv.android.OpenCVLoader"))
                if (!loader.CallStatic<bool>("initLocal")) throw new Exception("OpenCV did not load");
            bridge = new AndroidJavaClass("com.trifusion.tangible.MarkerBridge");
            bridge.CallStatic("init");
            for (int i = 0; i < 4; i++) free.Push(new Shot());
            running = true;
            worker = new Thread(Work) { IsBackground = true };
            worker.Start();
#else
            problem = "Run this on the headset, not in the editor.";
#endif
        }
        catch (Exception e) { problem = e.ToString(); }
        WriteStats();
    }

    void Update()
    {
        while (true)
        {
            Shot s = null;
            lock (gate) if (done.Count > 0) s = done.Dequeue();
            if (s == null) break;
            Apply(s);
            lock (gate) free.Push(s);
        }
        if (running && !reading) Capture();
        if (held != null) Place();
        if (sword != null && held.activeSelf && Camera.main != null) sword.Shade(Camera.main.transform.position);
        foreach (var kv in plates) kv.Value.SetActive(Time.time < plateUntil[kv.Key]);
        if (Time.time > nextStats) { nextStats = Time.time + 1f; WriteStats(); }
    }

    // ---- camera image to detection thread ----

    void Capture()
    {
        if (isUpdated != null && !(bool)isUpdated.GetValue(camAccess)) return;
        Texture t = source.GetTexture(textureProperty);
        if (t == null) return;

        Shot shot;
        lock (gate)
        {
            if (free.Count == 0) return;
            shot = free.Pop();
        }
        shot.Cam = (Pose)getPose.Invoke(camAccess, null);
        double age = 0.04;
        if (stamp != null)
        {
            object st = stamp.GetValue(camAccess);
            if (st is DateTime)
            {
                double measured = (DateTime.UtcNow - ((DateTime)st).ToUniversalTime()).TotalSeconds;
                if (measured > 0 && measured < 0.15) age = measured;
            }
        }
        shot.Time = Time.time - (float)age;
        shot.W = t.width;
        shot.H = t.height;

        reading = true;
        var rt = RenderTexture.GetTemporary(shot.W, shot.H, 0, RenderTextureFormat.ARGB32);
        Graphics.Blit(t, rt);
        AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, req =>
        {
            RenderTexture.ReleaseTemporary(rt);
            reading = false;
            if (!running) return;
            if (req.hasError) { lock (gate) free.Push(shot); return; }
            var data = req.GetData<byte>();
            if (shot.Rgba == null || shot.Rgba.Length != data.Length) shot.Rgba = new byte[data.Length];
            data.CopyTo(shot.Rgba);
            lock (gate)
            {
                if (waiting != null) free.Push(waiting); // detection is behind, so skip the older image
                waiting = shot;
            }
            wake.Set();
        });
    }

    // Detection runs here, off the main thread, so the headset view stays smooth.
    void Work()
    {
        AndroidJNI.AttachCurrentThread();
        var clock = new System.Diagnostics.Stopwatch();
        sbyte[] full = null, part = null;
        bool near = false;
        float midX = 0, midY = 0;
        while (true)
        {
            wake.WaitOne();
            if (!running) break;
            Shot s;
            lock (gate) { s = waiting; waiting = null; }
            if (s == null) continue;
            try
            {
                clock.Restart();
                double k = s.W / RefWidth;
                double fx = RefFx * k, fy = RefFy * k, cx = RefCx * k, cy = RefCy * k;

                // Once the box is found, only search around it. About three times faster.
                int x0 = 0, y0 = 0, w = s.W, h = s.H;
                if (near && flipLocked)
                {
                    w = Mathf.Min(RoiSize, s.W);
                    h = Mathf.Min(RoiSize, s.H);
                    x0 = Mathf.Clamp((int)midX - w / 2, 0, s.W - w);
                    y0 = Mathf.Clamp((int)midY - h / 2, 0, s.H - h);
                }
                bool whole = w == s.W && h == s.H;
                sbyte[] grey = whole ? full : part;
                if (grey == null || grey.Length != w * h)
                {
                    grey = new sbyte[w * h];
                    if (whole) full = grey; else part = grey;
                }
                CopyGreen(s.Rgba, s.W, s.H, x0, y0, w, h, flip, grey);
                s.Result = bridge.CallStatic<float[]>("detect", grey, w, h, flip,
                    fx, fy, cx - x0, cy - y0, (double)markerSize, firstId, lastId);

                int found = (int)s.Result[0];
                near = found > 0;
                if (near)
                {
                    midX = midY = 0;
                    for (int i = 0; i < found; i++)
                    {
                        int o = 1 + 11 * i;
                        midX += (float)(fx * s.Result[o + 1] / s.Result[o + 3] + cx) / found;
                        midY += (float)(fy * s.Result[o + 2] / s.Result[o + 3] + cy) / found;
                    }
                }
                if (!flipLocked)
                {
                    if (s.Result[0] > 0) { if (++flipHits >= 5) flipLocked = true; }
                    else { flipHits = 0; flip = !flip; }
                }
            }
            catch (Exception e)
            {
                problem = e.ToString();
                s.Result = new float[] { 0 };
            }
            s.Ms = (float)clock.Elapsed.TotalMilliseconds;
            lock (gate) done.Enqueue(s);
        }
        AndroidJNI.DetachCurrentThread();
    }

    const int RoiSize = 640;

    // Copies one window of the green channel. x0, y0 count from the top left of the upright picture.
    public static void CopyGreen(byte[] rgba, int fullW, int fullH, int x0, int y0, int w, int h, bool flip, sbyte[] grey)
    {
        int firstRow = flip ? fullH - y0 - h : y0;
        int i = 0;
        for (int row = 0; row < h; row++)
        {
            int j = ((firstRow + row) * fullW + x0) * 4 + 1;
            for (int col = 0; col < w; col++, j += 4) grey[i++] = unchecked((sbyte)rgba[j]);
        }
    }

    // ---- detections to one box pose ----

    void Apply(Shot shot)
    {
        var result = shot.Result;
        int n = (int)result[0];
        frames++;
        msSum += shot.Ms;
        ageSum += Time.time - shot.Time;
        if (n > 0) framesWithMarker++;
        seen.Clear();
        for (int i = 0; i < n; i++)
        {
            int o = 1 + 11 * i;
            // OpenCV camera frame (y down) to Unity camera frame (y up)
            var p = new Vector3(result[o + 1], -result[o + 2], result[o + 3]);
            var up = new Vector3(result[o + 4], -result[o + 5], result[o + 6]);
            var outward = new Vector3(result[o + 7], -result[o + 8], result[o + 9]);
            var s = new BoxTracker.Seen();
            s.Id = (int)result[o];
            s.Pos = shot.Cam.position + shot.Cam.rotation * p;
            s.Rot = shot.Cam.rotation * Quaternion.LookRotation(outward, up);
            s.Facing = -Vector3.Dot(outward, p.normalized);
            s.Error = result[o + 10];
            seen.Add(s);
        }
        box.Measure(seen, shot.Time);

        foreach (var s in seen) ShowPlate(s);
        if (box.Faces.Count > savedFaces)
        {
            savedFaces = box.Faces.Count;
            try { File.WriteAllLines(layoutPath, box.Save()); } catch { }
        }
    }

    // Red plate = face not learned yet, green = just learned. They disappear by themselves.
    void ShowPlate(BoxTracker.Seen s)
    {
        bool known = box.Faces.ContainsKey(s.Id);
        GameObject g;
        if (!plates.TryGetValue(s.Id, out g))
        {
            if (known) return;
            g = Part(PrimitiveType.Cube, null, Vector3.zero, new Vector3(markerSize, markerSize, 0.002f), Color.red);
            plates[s.Id] = g;
            plateUntil[s.Id] = 0f;
        }
        if (known)
        {
            if (g.name == "learned") return;
            g.name = "learned";
            g.GetComponent<MeshRenderer>().sharedMaterial.SetColor("_BaseColor", Color.green);
            plateUntil[s.Id] = Time.time + 1.5f;
        }
        else plateUntil[s.Id] = Time.time + 0.3f;
        g.transform.SetPositionAndRotation(s.Pos, s.Rot);
    }

    // ---- draw it every headset frame ----

    void Place()
    {
        TrackHands();
        if (!box.HasPose) return;
        float now = Time.time;
        Vector3 pos;
        Quaternion rot;
        bool markersOk = now - box.LastTime < 0.25f;

        if (markersOk)
        {
            box.Predict(now, prediction, out pos, out rot);
            CarryWithHand(ref pos, ref rot);
            RememberGrip(pos, rot);
            viewMarker++;
        }
        else if (gripValid && now - box.LastTime < handSeconds && HandOk(gripHand))
        {
            // Markers covered: carry the box along with the hand that was holding it.
            var w = Wrist(gripHand);
            pos = w.position + w.rotation * gripPos;
            rot = w.rotation * gripRot;
            viewHand++;
        }
        else
        {
            // Nothing to go on, so leave it where it last was (box put down, or out of view).
            gripValid = false;
            pos = held.transform.position;
            rot = held.transform.rotation;
            viewHold++;
        }

        if (!held.activeSelf)
        {
            held.SetActive(true);
            held.transform.SetPositionAndRotation(pos, rot);
            return;
        }
        // Tiny blend that hides the step when a new camera frame or the hand takes over.
        float k = 1f - Mathf.Exp(-Time.deltaTime / 0.012f);
        held.transform.SetPositionAndRotation(
            Vector3.Lerp(held.transform.position, pos, k),
            Quaternion.Slerp(held.transform.rotation, rot, k));
    }

    static bool HandOk(OVRSkeleton s)
    {
        return s != null && s.IsInitialized && s.IsDataValid && s.Bones != null && s.Bones.Count > 1;
    }

    static Transform Wrist(OVRSkeleton s) { return s.Bones[1].Transform; }

    struct HandSample { public float T; public Vector3 P; public Quaternion R; }
    readonly Dictionary<OVRSkeleton, List<HandSample>> handPast = new Dictionary<OVRSkeleton, List<HandSample>>();

    // Keep the last third of a second of wrist positions.
    void TrackHands()
    {
        if (!useHands) return;
        if ((skeletons == null || skeletons.Length == 0) && Time.time > nextSkeletonSearch)
        {
            nextSkeletonSearch = Time.time + 2f;
            skeletons = FindObjectsByType<OVRSkeleton>(FindObjectsSortMode.None);
        }
        if (skeletons == null) return;
        foreach (var s in skeletons)
        {
            if (s == null) continue;
            List<HandSample> past;
            if (!handPast.TryGetValue(s, out past)) handPast[s] = past = new List<HandSample>();
            if (!HandOk(s)) { past.Clear(); continue; }
            var w = Wrist(s);
            past.Add(new HandSample { T = Time.time, P = w.position, R = w.rotation });
            while (past.Count > 0 && past[0].T < Time.time - 0.35f) past.RemoveAt(0);
        }
    }

    // The camera image is a little old. The hand holding the box has moved since then, so move the box the same way.
    void CarryWithHand(ref Vector3 pos, ref Quaternion rot)
    {
        List<HandSample> past;
        if (!useHands || handMotion <= 0f || !gripValid || !HandOk(gripHand)) return;
        if (!handPast.TryGetValue(gripHand, out past) || past.Count < 2 || past[0].T > box.LastTime) return;

        int i = past.Count - 1;
        while (i > 0 && past[i].T > box.LastTime) i--;
        var a = past[i];
        var b = past[Mathf.Min(i + 1, past.Count - 1)];
        float f = b.T > a.T ? Mathf.Clamp01((box.LastTime - a.T) / (b.T - a.T)) : 0f;
        Vector3 thenPos = Vector3.Lerp(a.P, b.P, f);
        Quaternion thenRot = Quaternion.Slerp(a.R, b.R, f);
        var now = past[past.Count - 1];

        Vector3 boxPos;
        Quaternion boxRot;
        box.Predict(box.LastTime, 0f, out boxPos, out boxRot);
        Quaternion turn = now.R * Quaternion.Inverse(thenRot);
        Vector3 handPos = now.P + turn * (boxPos - thenPos);
        Quaternion handRot = turn * boxRot;

        // Hand tracking is shakier than the markers, so only use it while moving, and ignore wild answers.
        if (Vector3.Distance(handPos, pos) > 0.08f || Quaternion.Angle(handRot, rot) > 35f) return;
        float weight = handMotion * box.Moving;
        pos = Vector3.Lerp(pos, handPos, weight);
        rot = Quaternion.Slerp(rot, handRot, weight);
    }

    void RememberGrip(Vector3 pos, Quaternion rot)
    {
        if (!useHands) return;
        if (skeletons == null) return;
        OVRSkeleton best = null;
        float bestDist = 0.22f; // wrist must be this close to count as holding the box
        foreach (var s in skeletons)
        {
            if (!HandOk(s)) continue;
            float d = Vector3.Distance(Wrist(s).position, pos);
            if (d < bestDist) { bestDist = d; best = s; }
        }
        if (best == null) { gripValid = false; return; }
        var w = Wrist(best);
        var inv = Quaternion.Inverse(w.rotation);
        var gp = inv * (pos - w.position);
        var gr = inv * rot;
        bool fresh = !gripValid || gripHand != best;
        gripPos = fresh ? gp : Vector3.Lerp(gripPos, gp, 0.2f);
        gripRot = fresh ? gr : Quaternion.Slerp(gripRot, gr, 0.2f);
        gripHand = best;
        gripValid = true;
    }

    // ---- simple models, origin at the centre of the box, y = up the front marker ----

    // Unity can strip these from the build unless the code mentions them.
    static readonly Type[] keep = { typeof(MeshFilter), typeof(MeshRenderer), typeof(BoxCollider), typeof(SphereCollider), typeof(CapsuleCollider) };

    GameObject BuildProp()
    {
        var root = new GameObject("Held " + prop);
        var t = new GameObject("model").transform;
        t.SetParent(root.transform, false);
        t.localRotation = Quaternion.AngleAxis(turnObject, Vector3.forward);
        var body = boxShape * 1.03f;
        float top = boxShape.y * 0.5f;
        float front = boxShape.z * 0.5f;
        var steel = new Color(0.78f, 0.84f, 0.9f);
        var wood = new Color(0.4f, 0.24f, 0.12f);
        switch (prop)
        {
            case Prop.Sword:
                sword = new SwordModel(body);
                var g = new GameObject("sword");
                g.transform.SetParent(t, false);
                g.AddComponent<MeshFilter>().sharedMesh = sword.Mesh;
                var m = new Material(source);
                m.SetTexture(textureProperty, sword.Palette);
                m.SetColor("_BaseColor", Color.white);
                g.AddComponent<MeshRenderer>().sharedMaterial = m;
                sword.Body = g.transform;
                break;
            case Prop.Torch:
                Part(PrimitiveType.Cube, t, Vector3.zero, body, wood);
                Part(PrimitiveType.Cylinder, t, new Vector3(0, top + 0.1f, 0), new Vector3(0.04f, 0.1f, 0.04f), wood);
                Part(PrimitiveType.Sphere, t, new Vector3(0, top + 0.25f, 0), new Vector3(0.1f, 0.15f, 0.1f), new Color(1f, 0.4f, 0.05f));
                Part(PrimitiveType.Sphere, t, new Vector3(0, top + 0.27f, 0), new Vector3(0.06f, 0.2f, 0.06f), new Color(1f, 0.85f, 0.2f));
                break;
            case Prop.Clipboard:
                Part(PrimitiveType.Cube, t, new Vector3(0, 0, front + 0.005f), new Vector3(0.23f, 0.32f, 0.006f), wood);
                Part(PrimitiveType.Cube, t, new Vector3(0, -0.01f, front + 0.009f), new Vector3(0.21f, 0.28f, 0.002f), Color.white);
                Part(PrimitiveType.Cube, t, new Vector3(0, 0.145f, front + 0.011f), new Vector3(0.09f, 0.025f, 0.012f), steel);
                break;
            default:
                Part(PrimitiveType.Cube, t, Vector3.zero, body, new Color(0.2f, 0.6f, 1f));
                Part(PrimitiveType.Cube, t, new Vector3(0, top + 0.002f, 0), new Vector3(boxShape.x * 0.9f, 0.004f, boxShape.z * 0.9f), Color.yellow);
                break;
        }
        return root;
    }

    GameObject Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Color colour)
    {
        var g = GameObject.CreatePrimitive(type);
        var col = g.GetComponent<Collider>();
        if (col != null) Destroy(col);
        if (parent != null) g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        var m = new Material(source);
        m.SetTexture(textureProperty, null);
        m.SetColor("_BaseColor", colour);
        g.GetComponent<MeshRenderer>().sharedMaterial = m;
        return g;
    }

    void WriteStats()
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("time: " + Time.time.ToString("F1", c) + " s");
        sb.AppendLine("camera frames checked: " + frames + ", with a marker: " + framesWithMarker);
        if (frames > 0)
        {
            sb.AppendLine("camera frames per second used: " + (frames / Mathf.Max(1f, Time.time)).ToString("F0", c));
            sb.AppendLine("detection time: " + (msSum / frames).ToString("F1", c) + " ms");
            sb.AppendLine("total delay before correction: " + (1000f * ageSum / frames).ToString("F0", c) + " ms");
        }
        int v = viewMarker + viewHand + viewHold;
        if (v > 0)
            sb.AppendLine("shown from markers " + (100f * viewMarker / v).ToString("F1", c) + "%, from hand "
                + (100f * viewHand / v).ToString("F1", c) + "%, held still " + (100f * viewHold / v).ToString("F1", c) + "%");
        sb.AppendLine("jitter when still: raw " + box.RawJitterMm.ToString("F2", c) + " mm, filtered " + box.FilteredJitterMm.ToString("F2", c) + " mm");
        var ids = new List<string>();
        foreach (var id in box.Faces.Keys) ids.Add(id.ToString());
        sb.AppendLine("faces learned: " + string.Join(" ", ids.ToArray()));
        sb.AppendLine("rejected jumps: " + box.Rejected);
        sb.AppendLine("problem: " + (problem == "" ? "none" : problem));
        try { File.WriteAllText(statsPath, sb.ToString()); } catch { }
    }

    void OnDestroy()
    {
        running = false;
        wake.Set();
    }
}

// Joins several marker poses into one box pose, smooths it and predicts ahead.
// It learns where each face sits by watching pairs of faces, so the box needs no measuring.
public class BoxTracker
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

    public int AnchorId = 10;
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

// A sword made in code: one mesh, lit by picking colours from a small palette, so it needs no extra shader.
public class SwordModel
{
    const int Steel = 0, Gold = 1, Leather = 2, Ruby = 3, Rows = 4;

    public readonly List<Vector3> V = new List<Vector3>(), N = new List<Vector3>();
    public readonly List<int> T = new List<int>();
    readonly List<int> kind = new List<int>();
    readonly List<Vector2> uv = new List<Vector2>();
    public Mesh Mesh;
    public Texture2D Palette;
    public Transform Body;

    public SwordModel(Vector3 body)
    {
        Build(body);
        for (int i = 0; i < V.Count; i++) uv.Add(new Vector2(0.5f, Row(kind[i])));
        Mesh = new Mesh();
        Mesh.SetVertices(V);
        Mesh.SetNormals(N);
        Mesh.SetUVs(0, uv);
        Mesh.SetTriangles(T, 0);
        Mesh.RecalculateBounds();
        Mesh.MarkDynamic();

        Palette = new Texture2D(128, Rows * 4, TextureFormat.RGBA32, false);
        Palette.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < Rows * 4; y++)
            for (int x = 0; x < 128; x++) Palette.SetPixel(x, y, Ramp(y / 4, x / 127f));
        Palette.Apply();
    }

    static float Row(int k) { return (k + 0.5f) / Rows; }

    // Dark, middle and highlight colour of each material.
    public static Color Ramp(int k, float x)
    {
        Color dark, mid, hot;
        if (k == Steel) { dark = new Color(0.16f, 0.19f, 0.25f); mid = new Color(0.62f, 0.68f, 0.76f); hot = new Color(1f, 1f, 1f); }
        else if (k == Gold) { dark = new Color(0.27f, 0.14f, 0.03f); mid = new Color(0.80f, 0.55f, 0.15f); hot = new Color(1f, 0.95f, 0.65f); }
        else if (k == Leather) { dark = new Color(0.08f, 0.04f, 0.03f); mid = new Color(0.33f, 0.16f, 0.09f); hot = new Color(0.62f, 0.38f, 0.25f); }
        else { dark = new Color(0.22f, 0f, 0.03f); mid = new Color(0.75f, 0.03f, 0.10f); hot = new Color(1f, 0.75f, 0.75f); }
        return x < 0.55f ? Color.Lerp(dark, mid, x / 0.55f) : Color.Lerp(mid, hot, (x - 0.55f) / 0.45f);
    }

    // Light it as if there were a lamp above and to the left. Runs every frame so the blade glints as it turns.
    public void Shade(Vector3 eyeWorld)
    {
        Vector3 eye = Body.InverseTransformPoint(eyeWorld);
        Vector3 lamp = Body.InverseTransformDirection(new Vector3(-0.45f, 0.8f, -0.4f)).normalized;
        for (int i = 0; i < V.Count; i++) uv[i] = new Vector2(Light(i, eye, lamp), Row(kind[i]));
        Mesh.SetUVs(0, uv);
    }

    public float Light(int i, Vector3 eye, Vector3 lamp)
    {
        float diffuse = Mathf.Max(0f, Vector3.Dot(N[i], lamp));
        Vector3 half = ((eye - V[i]).normalized + lamp).normalized;
        float shine = Mathf.Max(0f, Vector3.Dot(N[i], half));
        int k = kind[i];
        float gloss = k == Leather ? 0.12f * Mathf.Pow(shine, 8f)
            : k == Ruby ? 0.7f * Mathf.Pow(shine, 40f)
            : 0.55f * Mathf.Pow(shine, k == Steel ? 18f : 24f);
        return Mathf.Clamp(0.22f + 0.42f * diffuse + gloss, 0.01f, 0.99f);
    }

    public int KindOf(int i) { return kind[i]; }

    void Build(Vector3 b)
    {
        float hx = b.x * 0.5f, hy = b.y * 0.5f, hz = b.z * 0.5f;

        // Hilt block around the real box: ridged leather between two gold bands.
        Loft(new[] { Block(-hy, hx, hz), Block(-hy + 0.011f, hx, hz) }, Gold, false, true, true);
        Loft(new[] { Block(hy - 0.011f, hx, hz), Block(hy, hx, hz) }, Gold, false, true, true);
        var wrap = new List<Vector3[]>();
        float lo = -hy + 0.011f, hi = hy - 0.011f;
        int ridges = Mathf.Max(3, (int)((hi - lo) / 0.008f));
        for (int i = 0; i <= ridges * 2; i++)
        {
            float inset = i % 2 == 0 ? 0.0035f : 0.0012f;
            wrap.Add(Block(lo + (hi - lo) * i / (ridges * 2), hx - inset, hz - inset));
        }
        Loft(wrap.ToArray(), Leather, false, false, false);

        // Cross-guard that curves up towards the blade.
        float span = hx * 2.1f;
        var guard = new List<Vector3[]>();
        for (int i = 0; i <= 28; i++)
        {
            float u = i / 14f - 1f, e = Mathf.Abs(u);
            float thick = 0.0085f - 0.0025f * e;
            if (e > 0.86f) thick = 0.0060f + 0.0065f * Mathf.Sin((e - 0.86f) / 0.14f * 3.14159f);
            if (i == 0 || i == 28) thick = 0.002f;
            guard.Add(Ring(new Vector3(u * span, hy + 0.012f + 0.035f * e * e * e, 0), Vector3.up, Vector3.forward, thick, thick * 1.35f, 12));
        }
        Loft(guard.ToArray(), Gold, true, true, true);
        Loft(new[] { Block(hy, 0.040f, 0.020f), Block(hy + 0.018f, 0.040f, 0.020f), Block(hy + 0.034f, 0.024f, 0.012f) }, Gold, false, false, true);
        Ball(new Vector3(0, hy + 0.011f, 0.020f), new Vector3(0.010f, 0.008f, 0.006f), Ruby);
        Ball(new Vector3(0, hy + 0.011f, -0.020f), new Vector3(0.010f, 0.008f, 0.006f), Ruby);

        // Blade: sharp edges, a groove down the middle, and a point.
        float y0 = hy + 0.030f;
        Loft(new[] {
            Edge(y0, 0.0265f, 0.0050f, 0.45f), Edge(y0 + 0.05f, 0.0255f, 0.0050f, 0.45f),
            Edge(y0 + 0.42f, 0.0225f, 0.0042f, 0.45f), Edge(y0 + 0.47f, 0.0215f, 0.0040f, 1.15f),
            Edge(y0 + 0.60f, 0.0175f, 0.0034f, 1.35f), Edge(y0 + 0.66f, 0.0095f, 0.0022f, 1.35f), Edge(y0 + 0.69f, 0.0004f, 0.0003f, 1.35f)
        }, Steel, false, false, true);

        // Pommel.
        Loft(new[] {
            Disc(-hy, 0.016f), Disc(-hy - 0.006f, 0.011f), Disc(-hy - 0.012f, 0.012f), Disc(-hy - 0.018f, 0.019f),
            Disc(-hy - 0.026f, 0.023f), Disc(-hy - 0.034f, 0.021f), Disc(-hy - 0.041f, 0.013f)
        }, Gold, true, false, true);
        Ball(new Vector3(0, -hy - 0.041f, 0), new Vector3(0.010f, 0.007f, 0.010f), Ruby);
    }

    static Vector3[] Block(float y, float x, float z)
    {
        float c = Mathf.Min(x, z) * 0.22f;
        return new[] { new Vector3(x, y, z - c), new Vector3(x - c, y, z), new Vector3(-x + c, y, z), new Vector3(-x, y, z - c),
            new Vector3(-x, y, -z + c), new Vector3(-x + c, y, -z), new Vector3(x - c, y, -z), new Vector3(x, y, -z + c) };
    }

    static Vector3[] Edge(float y, float w, float t, float groove)
    {
        return new[] { new Vector3(w, y, 0), new Vector3(w * 0.42f, y, t), new Vector3(w * 0.16f, y, t * groove), new Vector3(-w * 0.16f, y, t * groove),
            new Vector3(-w * 0.42f, y, t), new Vector3(-w, y, 0), new Vector3(-w * 0.42f, y, -t), new Vector3(-w * 0.16f, y, -t * groove),
            new Vector3(w * 0.16f, y, -t * groove), new Vector3(w * 0.42f, y, -t) };
    }

    static Vector3[] Disc(float y, float r) { return Ring(new Vector3(0, y, 0), Vector3.right, Vector3.forward, r, r, 20); }

    static Vector3[] Ring(Vector3 c, Vector3 u, Vector3 v, float ru, float rv, int n)
    {
        var p = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            float a = 6.2831853f * i / n;
            p[i] = c + u * (ru * Mathf.Cos(a)) + v * (rv * Mathf.Sin(a));
        }
        return p;
    }

    void Ball(Vector3 c, Vector3 r, int k)
    {
        var rings = new List<Vector3[]>();
        for (int i = 0; i <= 8; i++)
        {
            float a = 3.14159f * i / 8f;
            float s = Mathf.Max(0.02f, Mathf.Sin(a));
            rings.Add(Ring(c + Vector3.up * (-r.y * Mathf.Cos(a)), Vector3.right, Vector3.forward, r.x * s, r.z * s, 12));
        }
        Loft(rings.ToArray(), k, true, true, true);
    }

    static Vector3 Mean(Vector3[] p)
    {
        Vector3 m = Vector3.zero;
        foreach (var q in p) m += q * (1f / p.Length);
        return m;
    }

    // Joins a row of outlines into a skin.
    void Loft(Vector3[][] rings, int k, bool smooth, bool capStart, bool capEnd)
    {
        int n = rings[0].Length, m = rings.Length;
        var face = new Vector3[m - 1, n];
        for (int r = 0; r < m - 1; r++)
        {
            Vector3 mid = (Mean(rings[r]) + Mean(rings[r + 1])) * 0.5f;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Vector3 a = rings[r][i], b = rings[r][j], c = rings[r + 1][j], d = rings[r + 1][i];
                Vector3 nrm = Vector3.Cross(c - a, d - b).normalized;
                if (Vector3.Dot(nrm, (a + b + c + d) * 0.25f - mid) < 0f) nrm = nrm * -1f;
                face[r, i] = nrm;
            }
        }
        for (int r = 0; r < m - 1; r++)
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Vector3 f = face[r, i];
                int at = V.Count;
                Add(rings[r][i], smooth ? Soft(face, r, i) : f, k);
                Add(rings[r][j], smooth ? Soft(face, r, j) : f, k);
                Add(rings[r + 1][j], smooth ? Soft(face, r + 1, j) : f, k);
                Add(rings[r + 1][i], smooth ? Soft(face, r + 1, i) : f, k);
                Tri(at, at + 1, at + 2, f);
                Tri(at, at + 2, at + 3, f);
            }
        if (capStart) Cap(rings[0], Mean(rings[0]) - Mean(rings[1]), k);
        if (capEnd) Cap(rings[m - 1], Mean(rings[m - 1]) - Mean(rings[m - 2]), k);
    }

    static Vector3 Soft(Vector3[,] face, int r, int i)
    {
        int m = face.GetLength(0), n = face.GetLength(1), h = (i + n - 1) % n;
        Vector3 s = Vector3.zero;
        if (r < m) s += face[r, i] + face[r, h];
        if (r > 0) s += face[r - 1, i] + face[r - 1, h];
        return s.magnitude < 1e-5f ? Vector3.up : s.normalized;
    }

    void Cap(Vector3[] ring, Vector3 outward, int k)
    {
        Vector3 nrm = outward.normalized;
        int at = V.Count;
        Add(Mean(ring), nrm, k);
        foreach (var p in ring) Add(p, nrm, k);
        for (int i = 0; i < ring.Length; i++) Tri(at, at + 1 + i, at + 1 + (i + 1) % ring.Length, nrm);
    }

    void Add(Vector3 p, Vector3 n, int k) { V.Add(p); N.Add(n); kind.Add(k); }

    void Tri(int a, int b, int c, Vector3 n)
    {
        T.Add(a);
        if (Vector3.Dot(Vector3.Cross(V[b] - V[a], V[c] - V[a]), n) >= 0f) { T.Add(b); T.Add(c); }
        else { T.Add(c); T.Add(b); }
    }
}
