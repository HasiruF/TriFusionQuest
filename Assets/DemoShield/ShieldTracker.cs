using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

// Tracks the second box (markers 30 to 35) and puts a shield on it. Marker 30 is the side facing you.
// Works beside TangibleBox and changes nothing in it: it only borrows its camera picture.
public class ShieldTracker : MonoBehaviour
{
    [Header("The second box")]
    public float markerSize = 0.05f;      // black square, metres
    [Tooltip("From the side with marker 30 to the opposite side, in metres")]
    public float boxDepth = 0.095f;
    [Tooltip("Tick once after moving the markers, or after using a different box")]
    public bool relearnFaces = false;

    [Header("Feel")]
    [Range(0f, 1.2f)] public float prediction = 1f;
    [Range(0.5f, 10f)] public float steadiness = 1.5f;
    [Tooltip("Follow your hand this long when the markers are hidden, in seconds")]
    public float handSeconds = 3f;
    [Tooltip("Move the shield away from you (+) or towards you (-), in metres")]
    public float pushOut = 0f;
    [Tooltip("Turn the shield on the box: 90, 180 or 270 if another side faces you")]
    public float turnShield = 0f;

    [Header("Filled in by the menu, leave this alone")]
    public GameObject model;

    // Quest 3 camera at 1280 wide, the same numbers TangibleBox uses.
    const float RefWidth = 1280f, Fx = 866.96f, Cx = 641.25f, Cy = 481.85f;
    // Always reads back a small 640 x 480 picture: the whole view at half size while searching,
    // then a full-size window around the box once it is found.
    const int PicW = 640, PicH = 480, FirstId = 30, LastId = 35;
    const float GripDepth = 0.0155f; // where the iron grip sits in the shield model

    TangibleBox other;
    readonly ShieldBox box = new ShieldBox();
    readonly List<ShieldBox.Seen> seen = new List<ShieldBox.Seen>();
    string layoutPath;
    int savedFaces;
    Component camAccess;
    MethodInfo getPose;
    PropertyInfo isUpdated, stamp;
    AndroidJavaClass bridge;
    Thread worker;
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    volatile bool running;
    volatile bool flip = true, flipLocked;
    bool ready, failed, reading, near;
    float midX, midY;
    int flipHits;

    class Shot { public byte[] Rgba; public sbyte[] Grey; public Pose Cam; public float Time, K, X0, Y0; public float[] Result; }
    readonly object gate = new object();
    readonly Shot one = new Shot(); // only one picture is ever on its way, so its memory is reused
    Shot waiting, done;
    bool busy;

    // the hand holding it
    OVRSkeleton[] hands;
    float nextHandSearch;
    OVRSkeleton grip;
    Vector3 gripPos;
    Quaternion gripRot;

    public bool Visible { get { return model != null && model.activeInHierarchy; } }

    void Start() { if (model != null) model.SetActive(false); }

    void Update()
    {
        if (failed) return;
        if (!ready) { if (Time.timeSinceLevelLoad > 1.5f) Begin(); return; }

        Shot s;
        lock (gate) { s = done; done = null; }
        if (s != null) { Apply(s); busy = false; }
        if (!busy && !reading) Capture();
        Place();
    }

    void Begin()
    {
        other = FindFirstObjectByType<TangibleBox>();
        if (other == null || other.source == null) return;
        try
        {
            box.AnchorId = FirstId;
            box.Centre = new Vector3(0f, 0f, -boxDepth * 0.5f);
            box.MinCutoff = steadiness;
            layoutPath = Path.Combine(Application.persistentDataPath, "shield_layout.txt");
            if (relearnFaces) File.Delete(layoutPath);
            else if (File.Exists(layoutPath)) box.Load(File.ReadAllLines(layoutPath));
            savedFaces = box.Faces.Count;

            foreach (var c in other.GetComponents<Component>())
            {
                if (c == null || !c.GetType().Name.Contains("PassthroughCameraAccess")) continue;
                camAccess = c;
                getPose = c.GetType().GetMethod("GetCameraPose", Type.EmptyTypes);
                isUpdated = c.GetType().GetProperty("IsUpdatedThisFrame");
                stamp = c.GetType().GetProperty("Timestamp");
            }
            if (camAccess == null || getPose == null) throw new Exception("PassthroughCameraAccess not found next to TangibleBox");
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var loader = new AndroidJavaClass("org.opencv.android.OpenCVLoader"))
                if (!loader.CallStatic<bool>("initLocal")) throw new Exception("OpenCV did not load");
            bridge = new AndroidJavaClass("com.trifusion.tangible.ShieldBridge");
            bridge.CallStatic("init");
            running = true;
            worker = new Thread(Work) { IsBackground = true };
            worker.Start();
            ready = true;
#else
            failed = true; // only runs on the headset
#endif
        }
        catch (Exception e) { failed = true; Debug.LogError("Shield: " + e); }
    }

    void OnDestroy() { running = false; wake.Set(); }

    void Capture()
    {
        if (isUpdated != null && !(bool)isUpdated.GetValue(camAccess)) return;
        Texture t = other.source.GetTexture(other.textureProperty);
        if (t == null) return;
        var shot = one;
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

        float w = t.width, h = t.height, full = w / RefWidth;
        reading = true;
        var rt = RenderTexture.GetTemporary(PicW, PicH, 0, RenderTextureFormat.ARGB32);
        if (near && flipLocked && w > PicW && h > PicH)
        {
            shot.X0 = Mathf.Clamp(Mathf.Round(midX) - PicW / 2, 0f, w - PicW);
            shot.Y0 = Mathf.Clamp(Mathf.Round(midY) - PicH / 2, 0f, h - PicH);
            shot.K = full;
            // X0 and Y0 count from the top left of the upright picture; the texture may be stored bottom row first.
            float row = flip ? h - shot.Y0 - PicH : shot.Y0;
            Graphics.Blit(t, rt, new Vector2(PicW / w, PicH / h), new Vector2(shot.X0 / w, row / h));
        }
        else
        {
            shot.X0 = shot.Y0 = 0f;
            shot.K = PicW / RefWidth;
            Graphics.Blit(t, rt);
        }
        AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, req =>
        {
            RenderTexture.ReleaseTemporary(rt);
            reading = false;
            if (!running || req.hasError) return;
            var data = req.GetData<byte>();
            if (shot.Rgba == null || shot.Rgba.Length != data.Length) shot.Rgba = new byte[data.Length];
            data.CopyTo(shot.Rgba);
            busy = true;
            lock (gate) waiting = shot;
            wake.Set();
        });
    }

    // Off the main thread, so the picture in the headset stays smooth.
    void Work()
    {
        AndroidJNI.AttachCurrentThread();
        while (true)
        {
            wake.WaitOne();
            if (!running) break;
            Shot s;
            lock (gate) { s = waiting; waiting = null; }
            if (s == null) continue;
            try
            {
                if (s.Grey == null) s.Grey = new sbyte[PicW * PicH];
                for (int i = 0, j = 1; i < s.Grey.Length; i++, j += 4) s.Grey[i] = unchecked((sbyte)s.Rgba[j]);
                double f = Fx * s.K;
                s.Result = bridge.CallStatic<float[]>("detect", s.Grey, PicW, PicH, flip,
                    f, f, (double)(Cx * s.K - s.X0), (double)(Cy * s.K - s.Y0), (double)markerSize, FirstId, LastId);
                if (!flipLocked)
                {
                    if (s.Result[0] > 0) { if (++flipHits >= 5) flipLocked = true; }
                    else { flipHits = 0; flip = !flip; }
                }
            }
            catch (Exception e)
            {
                Debug.LogError("Shield: " + e);
                s.Result = new float[] { 0 };
            }
            lock (gate) done = s;
        }
        AndroidJNI.DetachCurrentThread();
    }

    void Apply(Shot shot)
    {
        var r = shot.Result;
        int n = r == null ? 0 : (int)r[0];
        near = n > 0;
        if (!near) return;
        midX = midY = 0f;
        seen.Clear();
        float full = other.source.GetTexture(other.textureProperty).width / RefWidth;
        for (int i = 0; i < n; i++)
        {
            int o = 1 + 11 * i;
            midX += (Fx * r[o + 1] / r[o + 3] + Cx) * full / n;
            midY += (Fx * r[o + 2] / r[o + 3] + Cy) * full / n;
            // OpenCV camera frame (y down) to Unity camera frame (y up)
            var p = new Vector3(r[o + 1], -r[o + 2], r[o + 3]);
            var up = new Vector3(r[o + 4], -r[o + 5], r[o + 6]);
            var outward = new Vector3(r[o + 7], -r[o + 8], r[o + 9]);
            var s = new ShieldBox.Seen();
            s.Id = (int)r[o];
            s.Pos = shot.Cam.position + shot.Cam.rotation * p;
            s.Rot = shot.Cam.rotation * Quaternion.LookRotation(outward, up);
            s.Facing = -Vector3.Dot(outward, p.normalized);
            s.Error = r[o + 10];
            seen.Add(s);
        }
        box.Measure(seen, shot.Time);
        if (box.Faces.Count > savedFaces)
        {
            savedFaces = box.Faces.Count;
            try { File.WriteAllLines(layoutPath, box.Save()); } catch { }
        }
    }

    static bool HandOk(OVRSkeleton s) { return s != null && s.IsInitialized && s.IsDataValid && s.Bones != null && s.Bones.Count > 1; }

    void Place()
    {
        if (!box.HasPose || model == null) return;
        float age = Time.time - box.LastTime;
        Vector3 p; Quaternion q;
        if (age < 0.25f)
        {
            box.Predict(Time.time, prediction, out p, out q);
            RememberHand(p, q);
        }
        else if (age < handSeconds && HandOk(grip))
        {
            var w = grip.Bones[1].Transform;
            p = w.position + w.rotation * gripPos;
            q = w.rotation * gripRot;
        }
        else
        {
            grip = null;
            if (age > handSeconds + 2f) model.SetActive(false); // put away
            return;
        }
        // Marker 30 faces you, so the front of the shield points the other way, with its grip in the middle of the box.
        q = q * Quaternion.AngleAxis(180f + turnShield, Vector3.up);
        p += q * new Vector3(0f, 0f, pushOut - GripDepth);
        var t = model.transform;
        if (!model.activeSelf) { model.SetActive(true); t.SetPositionAndRotation(p, q); return; }
        float k = 1f - Mathf.Exp(-Time.deltaTime / 0.015f);
        t.SetPositionAndRotation(Vector3.Lerp(t.position, p, k), Quaternion.Slerp(t.rotation, q, k));
    }

    // How steadily each hand moves together with the box. The hand holding it stays put on the box;
    // a hand that only passes over the markers does not.
    class HandFit { public Vector3 Last; public float Wobble, Time; }
    readonly Dictionary<OVRSkeleton, HandFit> fits = new Dictionary<OVRSkeleton, HandFit>();

    void RememberHand(Vector3 p, Quaternion q)
    {
        if ((hands == null || hands.Length == 0) && Time.time > nextHandSearch)
        {
            nextHandSearch = Time.time + 2f;
            hands = FindObjectsByType<OVRSkeleton>(FindObjectsSortMode.None);
        }
        if (hands == null) return;
        OVRSkeleton best = null;
        float bestWobble = 0f, gripWobble = -1f;
        foreach (var h in hands)
        {
            if (!HandOk(h)) continue;
            var w = h.Bones[1].Transform;
            if (Vector3.Distance(w.position, p) > 0.28f) { fits.Remove(h); continue; }
            Vector3 now = Quaternion.Inverse(w.rotation) * (p - w.position); // the box, seen from this wrist
            HandFit f;
            if (!fits.TryGetValue(h, out f) || Time.time - f.Time > 0.3f)
            {
                fits[h] = f = new HandFit { Wobble = 0.3f }; // a hand that has just arrived is not trusted yet
            }
            else
            {
                float dt = Mathf.Max(Time.deltaTime, 0.001f);
                f.Wobble = Mathf.Lerp(f.Wobble, Vector3.Distance(now, f.Last) / dt, 1f - Mathf.Exp(-dt / 0.8f));
            }
            f.Last = now;
            f.Time = Time.time;
            if (h == grip) gripWobble = f.Wobble;
            if (best == null || f.Wobble < bestWobble) { best = h; bestWobble = f.Wobble; }
        }
        // Keep the current hand unless another one clearly fits better.
        if (gripWobble < 0f || (best != grip && gripWobble > 0.04f && bestWobble < gripWobble * 0.5f)) grip = best;
        if (grip == null) return;
        var g = grip.Bones[1].Transform;
        var inv = Quaternion.Inverse(g.rotation);
        gripPos = inv * (p - g.position);
        gripRot = inv * q;
    }
}
