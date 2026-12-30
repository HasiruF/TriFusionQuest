using UnityEngine;

// Plays the fire pictures and keeps the flame upright and turned towards you.
public class Flame : MonoBehaviour
{
    public float framesPerSecond = 28f;
    public Light glow;
    float start, strength;
    MaterialPropertyBlock block;
    Renderer rend;
    static readonly int St = Shader.PropertyToID("_Frame");

    void OnEnable()
    {
        start = Random.value * 64f;
        rend = GetComponent<Renderer>();
        block = new MaterialPropertyBlock();
        if (glow != null && strength == 0f) strength = glow.intensity;
    }

    void LateUpdate()
    {
        int f = (int)(start + Time.time * framesPerSecond) % 64;
        block.SetVector(St, new Vector4(f % 8, 7 - f / 8, 0, 0));
        rend.SetPropertyBlock(block);
        var cam = Camera.main;
        if (cam != null)
        {
            var d = transform.position - cam.transform.position; d.y = 0f;
            if (d.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(d, Vector3.up);
        }
        if (glow != null) glow.intensity = strength * (0.82f + 0.36f * Mathf.PerlinNoise(start, Time.time * 7f));
    }
}
