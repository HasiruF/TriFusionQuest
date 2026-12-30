using UnityEngine;
using System;
using System.Collections;
using System.IO;
using System.Globalization;
using System.Reflection;

public class FrameSaver : MonoBehaviour
{
    public Material source;
    public string textureProperty = "_BaseMap";
    public float startDelay = 10f;
    public float duration = 30f;
    public int fps = 30;

    Component pca;
    MethodInfo getPose;

    static string F(float v) { return v.ToString("F5", CultureInfo.InvariantCulture); }
    static string Fmt(Vector3 p, Quaternion q)
    {
        return F(p.x) + "," + F(p.y) + "," + F(p.z) + "," + F(q.x) + "," + F(q.y) + "," + F(q.z) + "," + F(q.w);
    }

    IEnumerator Start()
    {
        foreach (var c in GetComponents<Component>())
        {
            if (c.GetType().Name.Contains("PassthroughCameraAccess"))
            {
                pca = c;
                getPose = c.GetType().GetMethod("GetCameraPose", Type.EmptyTypes);
            }
        }
        yield return new WaitForSeconds(startDelay);
        string dir = Path.Combine(Application.persistentDataPath, "frames");
        Directory.CreateDirectory(dir);
        string csv = Path.Combine(dir, "frames.csv");
        File.WriteAllText(csv, "n,t,cx,cy,cz,cqx,cqy,cqz,cqw,hx,hy,hz,hqx,hqy,hqz,hqw\n");
        float interval = 1f / fps;
        float end = Time.time + duration;
        float next = Time.time;
        int n = 0;
        Texture2D tex = null;
        while (Time.time < end)
        {
            if (Time.time >= next)
            {
                next += interval;
                Texture t = source.GetTexture(textureProperty);
                if (t != null)
                {
                    string cam = "nan,nan,nan,nan,nan,nan,nan";
                    if (getPose != null)
                    {
                        try { var po = (Pose)getPose.Invoke(pca, null); cam = Fmt(po.position, po.rotation); } catch { }
                    }
                    string head = "nan,nan,nan,nan,nan,nan,nan";
                    var hc = Camera.main;
                    if (hc != null) head = Fmt(hc.transform.position, hc.transform.rotation);

                    var rt = RenderTexture.GetTemporary(t.width, t.height, 0);
                    Graphics.Blit(t, rt);
                    var prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    if (tex == null || tex.width != t.width || tex.height != t.height)
                        tex = new Texture2D(t.width, t.height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prev;
                    RenderTexture.ReleaseTemporary(rt);
                    File.WriteAllBytes(Path.Combine(dir, $"f{n:D5}.jpg"), tex.EncodeToJPG(90));
                    File.AppendAllText(csv, n + "," + Time.time.ToString("F4", CultureInfo.InvariantCulture) + "," + cam + "," + head + "\n");
                    n++;
                }
            }
            yield return null;
        }
        Debug.Log("FrameSaver done, frames saved: " + n);
    }
}