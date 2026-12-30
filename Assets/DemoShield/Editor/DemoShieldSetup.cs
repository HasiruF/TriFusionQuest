using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Tools > Demo Props > Add the shield
public static class DemoShieldSetup
{
    static string Root = "Assets/DemoShield/";

    static bool FindFolder()
    {
        foreach (var id in AssetDatabase.FindAssets("ShieldModel"))
        {
            var path = AssetDatabase.GUIDToAssetPath(id);
            if (path.EndsWith("/ShieldModel.bytes")) { Root = path.Substring(0, path.Length - "ShieldModel.bytes".Length); return true; }
        }
        return false;
    }

    [MenuItem("Tools/Demo Props/Add the shield")]
    public static void Add()
    {
        if (!FindFolder()) { EditorUtility.DisplayDialog("Shield", "I cannot find the DemoShield folder. Drag it into Assets in the Project window, then try again.", "OK"); return; }
        if (Object.FindFirstObjectByType<TangibleBox>(FindObjectsInactive.Include) == null)
        {
            EditorUtility.DisplayDialog("Shield", "This scene has no TangibleBox. Open the scene with your sword box first.", "OK");
            return;
        }

        // The marker reader for Android goes next to the one you already have.
        Directory.CreateDirectory("Assets/Plugins/Android");
        File.Copy(Root + "ShieldBridge.java.txt", "Assets/Plugins/Android/ShieldBridge.java", true);
        AssetDatabase.ImportAsset("Assets/Plugins/Android/ShieldBridge.java");

        if (!AssetDatabase.IsValidFolder(Root + "Made")) AssetDatabase.CreateFolder(Root.TrimEnd('/'), "Made");
        var colour = Import("Shield_Color", true, false);
        var bumps = Import("Shield_Normal", false, true);
        var metal = Import("Shield_Metal", false, false);

        var m = Make("Shield", "Universal Render Pipeline/Lit");
        m.SetTexture("_BaseMap", colour); m.SetColor("_BaseColor", Color.white);
        m.SetTexture("_BumpMap", bumps); m.EnableKeyword("_NORMALMAP");
        m.SetTexture("_MetallicGlossMap", metal); m.EnableKeyword("_METALLICSPECGLOSSMAP");
        m.SetFloat("_Smoothness", 0.8f); m.SetFloat("_Cull", 0f);
        var spark = Make("Spark", "DemoProps/Spark");
        var mesh = LoadMesh();

        var old = Object.FindFirstObjectByType<ShieldTracker>(FindObjectsInactive.Include);
        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
        foreach (var left in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            if (left.name == "Demo Shield") Undo.DestroyObjectImmediate(left); // from an earlier version
        var root = new GameObject("Demo Shield");
        Undo.RegisterCreatedObjectUndo(root, "Add the shield");
        var g = new GameObject("Shield model");
        g.transform.SetParent(root.transform, false);
        g.transform.localPosition = new Vector3(-1.2f, 1.2f, 1.2f);
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = g.AddComponent<MeshRenderer>();
        r.sharedMaterials = new[] { m }; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
        root.AddComponent<ShieldTracker>().model = g;
        root.AddComponent<ShieldClash>().sparkMaterial = spark;

        AssetDatabase.SaveAssets();
        Selection.activeGameObject = root;
        EditorSceneManager.MarkSceneDirty(root.scene);
        EditorUtility.DisplayDialog("Shield", "Done. Save the scene, then Build And Run. The shield appears when the headset sees marker 30 on the second box.", "OK");
    }

    static Texture2D Import(string name, bool colour, bool normal)
    {
        var path = Root + "Textures/" + name + ".png";
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) throw new FileNotFoundException(path);
        ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        ti.sRGBTexture = colour; ti.maxTextureSize = 2048; ti.mipmapEnabled = true; ti.anisoLevel = 4;
        ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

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

    static Mesh LoadMesh()
    {
        using (var r = new BinaryReader(File.OpenRead(Root + "ShieldModel.bytes")))
        {
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "DPM1" || r.ReadInt32() != 1) throw new InvalidDataException("ShieldModel.bytes is damaged");
            r.ReadBytes(r.ReadInt32());
            int n = r.ReadInt32();
            var v = new Vector3[n]; var nm = new Vector3[n]; var a = new Vector2[n];
            for (int i = 0; i < n; i++) v[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            for (int i = 0; i < n; i++) nm[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            for (int i = 0; i < n; i++) a[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
            r.ReadBytes(n * 8);
            var path = Root + "Made/Shield.asset";
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool fresh = m == null;
            if (fresh) m = new Mesh();
            m.Clear();
            m.vertices = v; m.normals = nm; m.uv = a;
            int subs = r.ReadInt32(); m.subMeshCount = subs;
            for (int s = 0; s < subs; s++)
            {
                var t = new int[r.ReadInt32()];
                for (int i = 0; i < t.Length; i++) t[i] = r.ReadInt32();
                m.SetTriangles(t, s);
            }
            m.RecalculateBounds(); m.RecalculateTangents();
            if (fresh) AssetDatabase.CreateAsset(m, path); else EditorUtility.SetDirty(m);
            return m;
        }
    }
}
