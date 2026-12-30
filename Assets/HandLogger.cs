using UnityEngine;
using System.Collections;
using System.IO;
using System.Text;
using System.Globalization;

public class HandLogger : MonoBehaviour
{
    public float startDelay = 10f;
    public float duration = 30f;

    IEnumerator Start()
    {
        yield return new WaitForSeconds(startDelay);
        string path = Path.Combine(Application.persistentDataPath, "hands.csv");
        File.WriteAllText(path, "t,hand,bone,x,y,z\n");
        var skels = FindObjectsByType<OVRSkeleton>(FindObjectsSortMode.None);
        var sb = new StringBuilder();
        float end = Time.time + duration;
        float lastFlush = Time.time;
        while (Time.time < end)
        {
            foreach (var s in skels)
            {
                if (s == null || !s.IsInitialized || !s.IsDataValid) continue;
                string h = s.GetSkeletonType().ToString();
                foreach (var b in s.Bones)
                {
                    var p = b.Transform.position;
                    sb.AppendFormat(CultureInfo.InvariantCulture,
                        "{0:F4},{1},{2},{3:F4},{4:F4},{5:F4}\n",
                        Time.time, h, (int)b.Id, p.x, p.y, p.z);
                }
            }
            if (Time.time - lastFlush > 1f)
            {
                File.AppendAllText(path, sb.ToString());
                sb.Length = 0;
                lastFlush = Time.time;
            }
            yield return null;
        }
        File.AppendAllText(path, sb.ToString());
        Debug.Log("HandLogger done");
    }
}