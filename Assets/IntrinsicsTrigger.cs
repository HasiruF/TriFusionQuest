using UnityEngine;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;

public class IntrinsicsLogger : MonoBehaviour
{
    IEnumerator Start()
    {
        yield return new WaitForSeconds(8f);
        var sb = new StringBuilder();
        foreach (var c in GetComponents<Component>())
        {
            if (!c.GetType().Name.Contains("PassthroughCameraAccess")) continue;
            var f = BindingFlags.Public | BindingFlags.Instance;
            foreach (var p in c.GetType().GetProperties(f))
            {
                try { sb.AppendLine(p.Name + " = " + Dump(p.GetValue(c))); } catch { }
            }
            foreach (var fl in c.GetType().GetFields(f))
            {
                sb.AppendLine(fl.Name + " = " + Dump(fl.GetValue(c)));
            }
        }
        string path = Path.Combine(Application.persistentDataPath, "intrinsics.txt");
        File.WriteAllText(path, sb.ToString());
        Debug.Log("Intrinsics saved: " + path);
    }

    string Dump(object o)
    {
        if (o == null) return "null";
        var t = o.GetType();
        if (t.IsPrimitive || o is string || o is Vector2 || o is Vector3 || o is Quaternion || o is Vector2Int)
            return o.ToString();
        if (!t.IsValueType) return t.Name;
        var sb = new StringBuilder("{ ");
        foreach (var fl in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            sb.Append(fl.Name + "=" + fl.GetValue(o) + "; ");
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            try { sb.Append(p.Name + "=" + p.GetValue(o) + "; "); } catch { }
        }
        return sb.Append("}").ToString();
    }
}