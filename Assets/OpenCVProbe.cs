using UnityEngine;
using System.IO;
using System.Text;

public class OpenCVProbe : MonoBehaviour
{
    void Start()
    {
        var sb = new StringBuilder();
        try
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var loader = new AndroidJavaClass("org.opencv.android.OpenCVLoader"))
            {
                bool ok = loader.CallStatic<bool>("initLocal");
                sb.AppendLine("initLocal: " + ok);
            }
            using (var core = new AndroidJavaClass("org.opencv.core.Core"))
                sb.AppendLine("OpenCV version: " + core.CallStatic<string>("getVersionString"));
            using (var od = new AndroidJavaClass("org.opencv.objdetect.Objdetect"))
            {
                int dictId = od.GetStatic<int>("DICT_4X4_50");
                using (var dict = od.CallStatic<AndroidJavaObject>("getPredefinedDictionary", dictId))
                using (var det = new AndroidJavaObject("org.opencv.objdetect.ArucoDetector", dict))
                    sb.AppendLine("ArucoDetector created OK");
            }
#else
            sb.AppendLine("Run this on the headset, not in the editor.");
#endif
        }
        catch (System.Exception e) { sb.AppendLine("ERROR: " + e); }
        File.WriteAllText(Path.Combine(Application.persistentDataPath, "opencv_probe.txt"), sb.ToString());
        Debug.Log(sb.ToString());
    }
}