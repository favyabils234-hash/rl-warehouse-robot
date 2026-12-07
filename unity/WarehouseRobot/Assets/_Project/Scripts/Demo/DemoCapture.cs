#if UNITY_EDITOR   // uses UnityEditor.Media; only needed in the Editor to record the demo video
using System.IO;
using UnityEditor.Media;
using UnityEngine;

// Records the demo video for the submission ("video proof where the trained agent performs the task").
// EvaluateModel adds it when -evalVideo is given: a camera looks at the first warehouse room, a label
// shows what the robot is doing, and every frame goes into an MP4 file (Unity's MediaEncoder).
// Time.captureFramerate makes the video play in real time (30 frames per second).
public class DemoCapture : MonoBehaviour
{
    const int Width = 1280, Height = 720, Fps = 30;
    static DemoCapture instance;

    WarehouseAgent agent;
    Camera cam;
    TextMesh label;
    RenderTexture rt;
    Texture2D frame;
    MediaEncoder encoder;
    string stillsDir;
    int frames;

    public static void Begin(WarehouseAgent agent, string videoPath)
    {
        instance = new GameObject("DemoCamera").AddComponent<DemoCapture>();
        instance.Init(agent, videoPath);
    }

    public static void End()
    {
        if (instance == null || instance.encoder == null) return;   // already closed
        instance.encoder.Dispose();
        instance.encoder = null;
        Debug.Log($"[DemoCapture] wrote {instance.frames} frames ({instance.frames / (float)Fps:F1} s)");
    }

    void Init(WarehouseAgent a, string videoPath)
    {
        agent = a;
        Transform room = agent.area.transform;
        cam = gameObject.AddComponent<Camera>();
        cam.transform.position = room.position + new Vector3(0f, 25f, -9f);   // steep view, so the aisles behind the racks are visible
        cam.transform.LookAt(room.position + new Vector3(0f, 0f, 0.3f));
        cam.fieldOfView = 50f;
        rt = new RenderTexture(Width, Height, 24) { antiAliasing = 4 };
        cam.targetTexture = rt;
        frame = new Texture2D(Width, Height, TextureFormat.RGBA32, false);

        // Text label in front of the camera, so it is part of the recorded picture
        var text = new GameObject("DemoLabel");
        text.transform.SetParent(cam.transform, false);
        text.transform.localPosition = new Vector3(-1.18f, 0.66f, 1.5f);
        label = text.AddComponent<TextMesh>();
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.GetComponent<MeshRenderer>().sharedMaterial = label.font.material;
        label.fontSize = 48;
        label.characterSize = 0.012f;
        label.color = Color.white;

        Directory.CreateDirectory(Path.GetDirectoryName(videoPath));
        stillsDir = Path.Combine(Path.GetDirectoryName(videoPath), Path.GetFileNameWithoutExtension(videoPath) + "-stills");
        Directory.CreateDirectory(stillsDir);
        var attr = new VideoTrackAttributes { frameRate = new MediaRational(Fps), width = Width, height = Height, includeAlpha = false };
        encoder = new MediaEncoder(videoPath, attr);
        Time.captureFramerate = Fps;
    }

    void LateUpdate()
    {
        if (encoder == null) return;
        int pallets = 0;
        foreach (var p in agent.area.pallets) if (p.gameObject.activeSelf) pallets++;
        string phase = agent.IsCarrying ? $"carrying the package to station {"ABC"[agent.area.targetStation]}" : "driving to the package";
        label.text = $"Trained PPO policy   pallets: {pallets}   deliveries: {agent.successes}/{agent.episodes}\n{phase}";

        cam.Render();
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        frame.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
        frame.Apply();
        RenderTexture.active = prev;
        encoder.AddFrame(frame);
        if (frames % (Fps * 2) == 0)   // a still every 2 s, to check the video
            File.WriteAllBytes(Path.Combine(stillsDir, $"frame{frames / Fps:000}s.png"), frame.EncodeToPNG());
        frames++;
    }

    void OnDestroy() => End();
}
#endif
