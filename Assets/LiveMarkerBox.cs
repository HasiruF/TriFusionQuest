using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

// Live marker detection on the headset. Puts a coloured cube on every box marker (IDs 10-15).
// Needs MarkerBridge.java in Assets/Plugins/Android.
public class LiveMarkerBox : MonoBehaviour
{
    [Header("Drag PassthroughMat here")]
    public Material source;
    public string textureProperty = "_BaseMap";

    [Header("Black square of the printed marker, in metres")]
    public float markerSize = 0.05f;
    public int firstId = 10;
    public int lastId = 15;

    [Header("Behaviour")]
    [Range(0.05f, 1f)] public float follow = 0.5f;   // 1 = no smoothing
    public float holdSeconds = 0.3f;                 // keep the cube this long after losing the marker

    // Quest 3 passthrough camera, measured from this headset at 1280 x 960
    const float RefWidth = 1280f, RefFx = 866.96f, RefFy = 866.96f, RefCx = 641.25f, RefCy = 481.85f;

    class Item
    {
        public GameObject cube;
        public Vector3 pos;
        public Quaternion rot;
        public float lastSeen = -99f;
        public int count;
    }

    readonly Dictionary<int, Item> items = new Dictionary<int, Item>();
    readonly Color[] colours = { Color.red, Color.green, Color.blue, Color.yellow, Color.cyan, Color.magenta };

    Component camAccess;
    MethodInfo getPose;
    PropertyInfo isUpdated;
    AndroidJavaClass bridge;

    // shared with the detection thread
    Thread worker;
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    volatile bool running, busy, resultReady;
    volatile string problem = "";
    byte[] rgba;
    sbyte[] grey;
    int imgW, imgH;
    bool flip = true, flipLocked;
    int flipHits;
    float[] result;
    float lastMs;
    Pose shotPose;

    int frames, framesWithMarker;
    float msSum, nextStats;
    string statsPath;

    void Start()
    {
        statsPath = Path.Combine(Application.persistentDataPath, "live_stats.txt");
        File.WriteAllText(statsPath, "starting\n");
        try
        {
            foreach (var c in GetComponents<Component>())
            {
                if (!c.GetType().Name.Contains("PassthroughCameraAccess")) continue;
                camAccess = c;
                getPose = c.GetType().GetMethod("GetCameraPose", Type.EmptyTypes);
                isUpdated = c.GetType().GetProperty("IsUpdatedThisFrame");
            }
            if (camAccess == null || getPose == null) throw new Exception("PassthroughCameraAccess not found on this object");
            if (source == null) throw new Exception("Source is empty: drag PassthroughMat into it");
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var loader = new AndroidJavaClass("org.opencv.android.OpenCVLoader"))
                if (!loader.CallStatic<bool>("initLocal")) throw new Exception("OpenCV did not load");
            bridge = new AndroidJavaClass("com.trifusion.tangible.MarkerBridge");
            bridge.CallStatic("init");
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
        if (resultReady)
        {
            resultReady = false;
            Apply();
            busy = false;
        }
        if (running && !busy) Capture();

        float smooth = 1f - Mathf.Pow(1f - follow, Time.deltaTime * 72f);
        if (follow >= 1f) smooth = 1f;
        foreach (var it in items.Values)
        {
            bool show = Time.time - it.lastSeen < holdSeconds;
            if (show && !it.cube.activeSelf)
                it.cube.transform.SetPositionAndRotation(it.pos, it.rot);
            it.cube.SetActive(show);
            if (!show) continue;
            it.cube.transform.SetPositionAndRotation(
                Vector3.Lerp(it.cube.transform.position, it.pos, smooth),
                Quaternion.Slerp(it.cube.transform.rotation, it.rot, smooth));
        }

        if (Time.time > nextStats) { nextStats = Time.time + 1f; WriteStats(); }
    }

    void Capture()
    {
        if (isUpdated != null && !(bool)isUpdated.GetValue(camAccess)) return;
        Texture t = source.GetTexture(textureProperty);
        if (t == null) return;

        shotPose = (Pose)getPose.Invoke(camAccess, null);
        busy = true;
        int w = t.width, h = t.height;
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
        Graphics.Blit(t, rt);
        AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, req =>
        {
            RenderTexture.ReleaseTemporary(rt);
            if (!running) return;
            if (req.hasError) { busy = false; return; }
            var data = req.GetData<byte>();
            if (rgba == null || rgba.Length != data.Length)
            {
                rgba = new byte[data.Length];
                grey = new sbyte[w * h];
            }
            data.CopyTo(rgba);
            imgW = w;
            imgH = h;
            wake.Set();
        });
    }

    // Detection runs here, off the main thread, so the headset view stays smooth.
    void Work()
    {
        AndroidJNI.AttachCurrentThread();
        var clock = new System.Diagnostics.Stopwatch();
        while (true)
        {
            wake.WaitOne();
            if (!running) break;
            try
            {
                clock.Restart();
                for (int i = 0, j = 1; i < grey.Length; i++, j += 4) grey[i] = unchecked((sbyte)rgba[j]);
                double k = imgW / RefWidth;
                result = bridge.CallStatic<float[]>("detect", grey, imgW, imgH, flip,
                    RefFx * k, RefFy * k, RefCx * k, RefCy * k,
                    (double)markerSize, firstId, lastId);

                // Work out once which way up the image arrives, then keep it.
                if (!flipLocked)
                {
                    if (result[0] > 0) { if (++flipHits >= 5) flipLocked = true; }
                    else { flipHits = 0; flip = !flip; }
                }
                lastMs = (float)clock.Elapsed.TotalMilliseconds;
            }
            catch (Exception e)
            {
                problem = e.ToString();
                result = new float[] { 0 };
            }
            resultReady = true;
        }
        AndroidJNI.DetachCurrentThread();
    }

    void Apply()
    {
        int n = (int)result[0];
        frames++;
        msSum += lastMs;
        if (n > 0) framesWithMarker++;
        for (int i = 0; i < n; i++)
        {
            int o = 1 + 11 * i;
            int id = (int)result[o];
            // OpenCV camera frame (y down) to Unity camera frame (y up)
            var p = new Vector3(result[o + 1], -result[o + 2], result[o + 3]);
            var up = new Vector3(result[o + 4], -result[o + 5], result[o + 6]);
            var outward = new Vector3(result[o + 7], -result[o + 8], result[o + 9]);
            var rot = shotPose.rotation * Quaternion.LookRotation(outward, up);
            var it = GetItem(id);
            it.rot = rot;
            it.pos = shotPose.position + shotPose.rotation * p + rot * Vector3.forward * (markerSize * 0.5f);
            it.lastSeen = Time.time;
            it.count++;
        }
    }

    Item GetItem(int id)
    {
        Item it;
        if (items.TryGetValue(id, out it)) return it;
        it = new Item();
        it.cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        it.cube.name = "Marker " + id;
        Destroy(it.cube.GetComponent<BoxCollider>());
        it.cube.transform.localScale = Vector3.one * markerSize;
        var m = new Material(source);
        m.SetTexture(textureProperty, null);
        m.SetColor("_BaseColor", colours[Mathf.Abs(id - firstId) % colours.Length]);
        it.cube.GetComponent<MeshRenderer>().sharedMaterial = m;
        it.cube.SetActive(false);
        items[id] = it;
        return it;
    }

    void WriteStats()
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("time: " + Time.time.ToString("F1", c) + " s");
        sb.AppendLine("frames checked: " + frames);
        sb.AppendLine("frames with a marker: " + framesWithMarker);
        if (frames > 0) sb.AppendLine("average time per frame: " + (msSum / frames).ToString("F1", c) + " ms");
        sb.AppendLine("image: " + imgW + " x " + imgH + ", flip " + flip + ", locked " + flipLocked);
        foreach (var kv in items)
            sb.AppendLine("ID " + kv.Key + ": seen " + kv.Value.count + " times, position " + kv.Value.pos.ToString("F3", c));
        sb.AppendLine("problem: " + (problem == "" ? "none" : problem));
        try { File.WriteAllText(statsPath, sb.ToString()); } catch { }
    }

    void OnDestroy()
    {
        running = false;
        wake.Set();
    }
}
