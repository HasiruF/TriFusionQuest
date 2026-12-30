using System.Collections.Generic;
using UnityEngine;

// Sparks and a clang when the sword or the torch touches the shield.
[RequireComponent(typeof(ShieldTracker))]
public class ShieldClash : MonoBehaviour
{
    public bool sparks = true;
    [Range(0f, 1f)] public float volume = 0.8f;
    [Header("Filled in by the menu, leave this alone")]
    public Material sparkMaterial;

    const float Radius = 0.29f, Front = 0.062f, Back = 0.0f;

    ShieldTracker shield;
    Transform weapon;
    float reach, nextSearch, quietUntil;
    bool touching, hadTip;
    Vector3 lastTip;
    float tipSpeed;
    AudioSource[] voices;
    int voice;

    struct Spark { public Vector3 P, V; public float Life, Full; }
    readonly List<Spark> live = new List<Spark>();
    Mesh mesh;
    MeshRenderer sparkView;
    readonly List<Vector3> verts = new List<Vector3>();
    readonly List<Color> tints = new List<Color>();
    readonly List<int> tris = new List<int>();

    void Start()
    {
        shield = GetComponent<ShieldTracker>();
        voices = new AudioSource[3];
        for (int i = 0; i < voices.Length; i++)
        {
            var g = new GameObject("Clang");
            g.transform.SetParent(transform, false);
            voices[i] = g.AddComponent<AudioSource>();
            voices[i].playOnAwake = false;
            voices[i].spatialBlend = 1f;
            voices[i].minDistance = 0.6f;
            voices[i].clip = MakeClang();
        }
        var s = new GameObject("Sparks");
        mesh = new Mesh();
        mesh.MarkDynamic();
        s.AddComponent<MeshFilter>().sharedMesh = mesh;
        sparkView = s.AddComponent<MeshRenderer>();
        sparkView.sharedMaterial = sparkMaterial;
        sparkView.enabled = false;
    }

    void Update()
    {
        FindWeapon();
        Check();
        MoveSparks();
    }

    // Demo Props calls the thing in your hand "New Sword", "New Torch" or "New Clipboard".
    void FindWeapon()
    {
        if (weapon != null && weapon.gameObject.activeInHierarchy) return;
        weapon = null;
        hadTip = false;
        if (Time.time < nextSearch) return;
        nextSearch = Time.time + 0.25f;
        var g = GameObject.Find("New Sword");
        reach = 1.03f;
        if (g == null) { g = GameObject.Find("New Torch"); reach = 0.38f; }
        if (g != null) weapon = g.transform;
    }

    void Check()
    {
        if (weapon == null || !shield.Visible) { touching = false; hadTip = false; return; }
        Vector3 tip = weapon.TransformPoint(new Vector3(0f, reach, 0f));
        if (hadTip && Time.deltaTime > 0f) tipSpeed = Mathf.Lerp(tipSpeed, Vector3.Distance(tip, lastTip) / Time.deltaTime, 0.4f);
        lastTip = tip;
        hadTip = true;

        // Walk along the blade in the shield's own space and look for a point inside the shield.
        var space = shield.model.transform;
        Vector3 a = space.InverseTransformPoint(weapon.TransformPoint(new Vector3(0f, 0.08f, 0f)));
        Vector3 b = space.InverseTransformPoint(tip);
        Vector3 sum = Vector3.zero;
        int hits = 0;
        const int Steps = 60;
        for (int i = 0; i <= Steps; i++)
        {
            Vector3 p = Vector3.Lerp(a, b, (float)i / Steps);
            if (p.z < Back || p.z > Front || p.x * p.x + p.y * p.y > Radius * Radius) continue;
            sum += p;
            hits++;
        }
        bool now = hits > 0;
        if (now && !touching && Time.time > quietUntil)
        {
            quietUntil = Time.time + 0.18f;
            Hit(space.TransformPoint(sum * (1f / hits)), space.forward);
        }
        touching = now;
    }

    void Hit(Vector3 where, Vector3 outward)
    {
        float force = Mathf.Clamp01((tipSpeed - 0.1f) / 2.5f);
        var v = voices[voice++ % voices.Length];
        v.transform.position = where;
        v.pitch = Random.Range(0.92f, 1.1f);
        v.volume = volume * (0.35f + 0.65f * force);
        v.Play();
        if (!sparks) return;
        int n = 14 + (int)(40 * force);
        for (int i = 0; i < n && live.Count < 160; i++)
        {
            var s = new Spark { P = where, V = (outward * 0.6f + Random.insideUnitSphere) * Random.Range(0.5f, 1.4f + 1.8f * force), Full = Random.Range(0.18f, 0.55f) };
            s.Life = s.Full;
            live.Add(s);
        }
    }

    void MoveSparks()
    {
        if (live.Count == 0) { if (sparkView.enabled) sparkView.enabled = false; return; }
        var cam = Camera.main;
        if (cam == null) return;
        float dt = Time.deltaTime;
        verts.Clear(); tints.Clear(); tris.Clear();
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var s = live[i];
            s.Life -= dt;
            if (s.Life <= 0f) { live.RemoveAt(i); continue; }
            s.V += Vector3.down * (6f * dt);
            s.P += s.V * dt;
            live[i] = s;
            float f = s.Life / s.Full;
            Vector3 tail = s.P - s.V * 0.022f;
            Vector3 side = Vector3.Cross(s.V, s.P - cam.transform.position).normalized * 0.0016f;
            int o = verts.Count;
            verts.Add(s.P - side); verts.Add(s.P + side); verts.Add(tail + side); verts.Add(tail - side);
            var hot = new Color(1f, 0.35f + 0.55f * f, 0.08f + 0.55f * f * f) * (0.3f + 1.2f * f);
            tints.Add(hot); tints.Add(hot); tints.Add(Color.black); tints.Add(Color.black);
            tris.Add(o); tris.Add(o + 1); tris.Add(o + 2); tris.Add(o); tris.Add(o + 2); tris.Add(o + 3);
        }
        mesh.Clear();
        mesh.SetVertices(verts);
        mesh.SetColors(tints);
        mesh.SetTriangles(tris, 0);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100f);
        sparkView.enabled = true;
    }

    // A struck-metal sound made from fading tones, so no sound file is needed.
    static AudioClip MakeClang()
    {
        const int Rate = 44100;
        var d = new float[(int)(Rate * 0.9f)];
        float[] tone = { 523f, 1187f, 1741f, 2630f, 3517f, 4890f };
        float[] loud = { 0.30f, 0.26f, 0.22f, 0.16f, 0.11f, 0.07f };
        float[] fade = { 6f, 8f, 11f, 15f, 20f, 28f };
        for (int i = 0; i < d.Length; i++)
        {
            float t = (float)i / Rate, v = 0f;
            for (int k = 0; k < tone.Length; k++) v += loud[k] * Mathf.Exp(-fade[k] * t) * Mathf.Sin(6.28318f * tone[k] * t);
            v += (Random.value * 2f - 1f) * 0.5f * Mathf.Exp(-90f * t);                    // the first smack
            v += 0.5f * Mathf.Exp(-22f * t) * Mathf.Sin(6.28318f * 150f * t);              // the wood behind it
            d[i] = Mathf.Clamp(v * 0.6f, -1f, 1f);
        }
        var c = AudioClip.Create("Clang", d.Length, 1, Rate, false);
        c.SetData(d, 0);
        return c;
    }
}
