using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Tools > Demo Props > Add to this scene
public static class DemoPropsSetup
{
    static string Root = "Assets/DemoProps/";

    // Works wherever the folder was dropped inside Assets.
    static bool FindFolder()
    {
        foreach (var id in AssetDatabase.FindAssets("Models"))
        {
            var path = AssetDatabase.GUIDToAssetPath(id);
            if (path.EndsWith("/DemoProps/Models.bytes")) { Root = path.Substring(0, path.Length - "Models.bytes".Length); return true; }
        }
        return false;
    }

    [MenuItem("Tools/Demo Props/Add to this scene")]
    public static void Add()
    {
        if (!FindFolder()) { EditorUtility.DisplayDialog("Demo Props", "I cannot find the DemoProps folder. Drag it into Assets in the Project window, then try again.", "OK"); return; }
        if (!AssetDatabase.IsValidFolder(Root + "Made")) AssetDatabase.CreateFolder(Root.TrimEnd('/'), "Made");

        foreach (var n in new[] { "Sword", "Torch", "Clipboard" }) { Import(n + "_Color", true, false, true); Import(n + "_Normal", false, true, true); }
        Import("Sword_Metal", false, false, true); Import("Clipboard_Metal", false, false, true);
        foreach (var n in new[] { "Stone", "Wood", "Iron" }) Import(n, true, false, true);
        Import("Dungeon_Light", true, false, false);
        Import("Fire_8x8", true, false, false);
        Import("Night", true, false, false);
        var cube = AssetImporter.GetAtPath(Root + "Textures/Reflection.png") as TextureImporter;
        if (cube != null)
        {
            cube.textureShape = TextureImporterShape.TextureCube;
            cube.generateCubemap = TextureImporterGenerateCubemap.Cylindrical;
            cube.mipmapEnabled = true; cube.sRGBTexture = true; cube.SaveAndReimport();
        }

        var spots = new List<Matrix4x4>();
        var mesh = Load(spots);
        var light = Tex("Dungeon_Light");
        var stone = Room("Stone", light); var wood = Room("Wood", light); var iron = Room("Iron", light);
        var fire = Make("Fire", "DemoProps/Fire"); fire.SetTexture("_MainTex", Tex("Fire_8x8"));
        var night = Make("Night", "DemoProps/Dungeon Surface"); night.SetTexture("_MainTex", Tex("Night")); night.SetFloat("_Bright", 1f);
        var sword = Prop("Sword"); var torch = Prop("Torch"); var clipboard = Prop("Clipboard");
        Metal(sword, "Sword_Metal"); Metal(clipboard, "Clipboard_Metal");

        var old = Object.FindFirstObjectByType<DemoProps>(FindObjectsInactive.Include);
        DemoProps.Item item = DemoProps.Item.Sword; float grip = 0f, spin = 0f, floor = 0f; bool room3d = true;
        if (old != null) { item = old.item; grip = old.gripOffset; spin = old.spin; floor = old.floorOffset; room3d = old.showDungeon; }
        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
        var root = new GameObject("Demo Props");
        Undo.RegisterCreatedObjectUndo(root, "Add Demo Props");
        var d = root.AddComponent<DemoProps>();
        d.item = item; d.gripOffset = grip; d.spin = spin; d.floorOffset = floor; d.showDungeon = room3d;

        var room = new GameObject("Dungeon"); room.transform.SetParent(root.transform, false);
        Show("Room", room.transform, mesh["Dungeon"], stone, wood, iron);
        Show("Night sky", room.transform, mesh["Night"], night);
        foreach (var m in spots)
        {
            var t = Show("Wall torch", room.transform, mesh["Torch"], torch);
            t.transform.localPosition = m.GetColumn(3);
            t.transform.localRotation = Quaternion.LookRotation(m.GetColumn(2), m.GetColumn(1));
            Burn(t.transform, mesh["Flame"], fire, false);
        }
        // Soft light so the thing in your hand is lit like the room.
        var sunGo = new GameObject("Hand light"); sunGo.transform.SetParent(root.transform, false); // stays on when the dungeon is off
        sunGo.transform.localRotation = Quaternion.Euler(48f, -35f, 0f);
        var sun = sunGo.AddComponent<Light>(); sun.type = LightType.Directional; sun.color = new Color(1f, 0.78f, 0.55f); sun.intensity = 1.1f; sun.shadows = LightShadows.None;
        d.dungeon = room;

        d.swordModel = Show("Sword model", root.transform, mesh["Sword"], sword);
        d.torchModel = Show("Torch model", root.transform, mesh["Torch"], torch);
        Burn(d.torchModel.transform, mesh["Flame"], fire, true);
        d.clipboardModel = Show("Clipboard model", root.transform, mesh["Clipboard"], clipboard);
        // Line the three up in front of the Scene view so you can look at them.
        d.swordModel.transform.localPosition = new Vector3(-0.6f, 1.0f, 1.2f);
        d.torchModel.transform.localPosition = new Vector3(0f, 1.0f, 1.2f);
        d.clipboardModel.transform.localPosition = new Vector3(0.6f, 1.2f, 1.2f);
        d.clipboardModel.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.36f, 0.30f, 0.26f);

        var shine = AssetDatabase.LoadAssetAtPath<Texture>(Root + "Textures/Reflection.png");
        if (shine is Cubemap) { RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom; RenderSettings.customReflectionTexture = shine; RenderSettings.reflectionIntensity = 1f; }

        AssetDatabase.SaveAssets();
        Selection.activeGameObject = root;
        EditorSceneManager.MarkSceneDirty(root.scene);
        EditorUtility.DisplayDialog("Demo Props", "Done. Choose Sword, Torch or Clipboard on the 'Demo Props' object, save the scene, then Build And Run.", "OK");
    }

    static void Import(string name, bool colour, bool normal, bool repeat)
    {
        var path = Root + "Textures/" + name + ".png";
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) throw new FileNotFoundException(path);
        ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        ti.sRGBTexture = colour;
        ti.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
        ti.maxTextureSize = 2048;
        ti.mipmapEnabled = true;
        ti.anisoLevel = name == "Dungeon_Light" || name == "Fire_8x8" ? 1 : 4;
        ti.SaveAndReimport();
    }

    static Texture2D Tex(string n) { return AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "Textures/" + n + ".png"); }

    static Material Make(string name, string shader)
    {
        var s = Shader.Find(shader);
        if (s == null) throw new System.Exception("Shader not found: " + shader);
        var path = Root + "Made/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(s); AssetDatabase.CreateAsset(m, path); } else m.shader = s;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material Room(string n, Texture2D light)
    {
        var m = Make("Dungeon " + n, "DemoProps/Dungeon Surface");
        m.SetTexture("_MainTex", Tex(n)); m.SetTexture("_LightTex", light); m.SetFloat("_Bright", 2f);
        return m;
    }

    static Material Prop(string n)
    {
        var m = Make(n, "Universal Render Pipeline/Lit");
        m.SetTexture("_BaseMap", Tex(n + "_Color")); m.SetColor("_BaseColor", Color.white);
        m.SetTexture("_BumpMap", Tex(n + "_Normal")); m.EnableKeyword("_NORMALMAP");
        m.SetFloat("_Smoothness", 0.1f); m.SetFloat("_Metallic", 0f);
        m.SetFloat("_Cull", 0f); // thin cloth and paper are seen from both sides
        return m;
    }

    static void Metal(Material m, string map)
    {
        m.SetTexture("_MetallicGlossMap", Tex(map)); m.EnableKeyword("_METALLICSPECGLOSSMAP"); m.SetFloat("_Smoothness", 0.85f);
    }

    static GameObject Show(string name, Transform parent, Mesh mesh, params Material[] mats)
    {
        var g = new GameObject(name); g.transform.SetParent(parent, false);
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = g.AddComponent<MeshRenderer>(); r.sharedMaterials = mats; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
        return g;
    }

    static void Burn(Transform torch, Mesh quad, Material fire, bool withLight)
    {
        var f = Show("Flame", torch, quad, fire); f.transform.localPosition = new Vector3(0f, 0.36f, 0f);
        var fl = f.AddComponent<Flame>();
        if (!withLight) return;
        var g = new GameObject("Glow"); g.transform.SetParent(torch, false); g.transform.localPosition = new Vector3(0f, 0.55f, 0f);
        var l = g.AddComponent<Light>(); l.type = LightType.Point; l.color = new Color(1f, 0.6f, 0.3f); l.intensity = 1.2f; l.range = 3f; l.shadows = LightShadows.None;
        fl.glow = l;
    }

    // Models.bytes: positions, normals and texture coordinates, already in Unity's axes and metres.
    static Dictionary<string, Mesh> Load(List<Matrix4x4> spots)
    {
        var all = new Dictionary<string, Mesh>();
        using (var r = new BinaryReader(File.OpenRead(Root + "Models.bytes")))
        {
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "DPM1") throw new InvalidDataException("Models.bytes is damaged");
            int count = r.ReadInt32();
            for (int k = 0; k < count; k++)
            {
                string name = Encoding.ASCII.GetString(r.ReadBytes(r.ReadInt32()));
                int n = r.ReadInt32();
                var v = new Vector3[n]; var nm = new Vector3[n]; var a = new Vector2[n]; var b = new Vector2[n];
                for (int i = 0; i < n; i++) v[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                for (int i = 0; i < n; i++) nm[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                for (int i = 0; i < n; i++) a[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                for (int i = 0; i < n; i++) b[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                string path = Root + "Made/" + name + ".asset";
                var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                bool fresh = m == null;
                if (fresh) m = new Mesh();
                m.Clear();
                m.indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                m.vertices = v; m.normals = nm; m.uv = a; m.uv2 = b;
                int subs = r.ReadInt32(); m.subMeshCount = subs;
                for (int s = 0; s < subs; s++)
                {
                    var t = new int[r.ReadInt32()];
                    for (int i = 0; i < t.Length; i++) t[i] = r.ReadInt32();
                    m.SetTriangles(t, s);
                }
                m.RecalculateBounds(); m.RecalculateTangents();
                if (fresh) AssetDatabase.CreateAsset(m, path); else EditorUtility.SetDirty(m);
                all[name] = m;
            }
            int sc = r.ReadInt32();
            for (int k = 0; k < sc; k++)
            {
                var m = Matrix4x4.identity;
                for (int row = 0; row < 3; row++) for (int c = 0; c < 4; c++) m[row, c] = r.ReadSingle();
                spots.Add(m);
            }
        }
        return all;
    }
}
