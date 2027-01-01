using System.Collections.Generic;
using UnityEngine;

// Nagercoil Jn -> Kanyakumari (approx. 16 km). Track shape from OpenStreetMap; scenery is illustrative.
public class Game : MonoBehaviour
{
    const float G = 0.5f, Gap = 10f;
    // width tuning: track and loco slightly wider (close to Indian broad gauge), over-wide coach slimmer
    const float RailWide = 1.15f, BedWide = 1.2f, LocoWide = 1.15f, CoachWide = 0.8f;
    static Vector2[] line;
    static float Route;
    // real bridge positions (metres from start, length) taken from the map data
    static readonly float[,] Bridges = { {7870,43}, {8680,77}, {12985,13}, {13790,11}, {14025,13}, {15095,12}, {15450,12}, {15750,15} };
    const int Coaches = 8;
    const float TrackGap = 5.5f;   // second line runs this far to the right
    const float MinPos = 20f;      // how far back the train can reverse
    const float StationA = 150f;
    int dir = 1, warp = 1;         // 1 forward / -1 backward, and time speed-up
    // camera controlled by dragging the screen
    float orbitYaw = 149f, orbitTilt = 15f, orbitDist = 26.5f, lookX, lookY;
    float odometer, lastClack, welcomeAt = 2f;
    bool arrived;
    AudioSource rolling, squeal, voice;
    AudioClip clack;
    class Walker { public Transform t; public float s, x, phase, pace; }
    readonly List<Walker> walkers = new List<Walker>();
    readonly List<GameObject> crowds = new List<GameObject>();
    readonly List<float> crowdAt = new List<float>();
    float pos = 200f, speed;
    bool gas, brake;
    int view; // 0 = outside, 1 = driver, 2 = inside coach
    GameObject coachLight;
    Transform outsideShell, inside;
    Material baseMat;
    Texture2D logo;
    readonly Dictionary<Color, Material> mats = new Dictionary<Color, Material>();
    // track model: "Indian Railway Track Terrain (Modular)" by nayan pachori, CC BY 4.0 (bent to fit the route)
    const float Tile = 34.86f;
    const int Tiles = 28;
    class Part { public Vector3[] v; public Vector2[] uv; public int[] tri; public Material mat; }
    Part[] parts;
    readonly Mesh[,] tileMesh = new Mesh[Tiles, 3];
    readonly int[] tileAt = new int[Tiles];
    Transform[] cars = new Transform[Coaches];
    Transform ground;
    readonly List<Transform> scenery = new List<Transform>();
    int shownAt = -1;
    readonly List<Transform> blades = new List<Transform>();
    Material soilMat;
    Transform sky;
    AudioSource engine, horn;

    static readonly Color Red = C(175, 35, 45), Grey = C(185, 188, 192), Dark = C(35, 35, 40),
        Steel = C(110, 115, 120), Cream = C(230, 225, 205), Yellow = C(245, 195, 20),
        Orange = C(245, 130, 32), Navy = C(16, 37, 66), Trunk = C(95, 70, 45),
        Leaf = C(45, 110, 40), Leaf2 = C(80, 135, 45), Soil = C(165, 75, 40),
        Grass = C(95, 125, 55), Water = C(135, 115, 80);

    static Color C(int r, int g, int b) { return new Color32((byte)r, (byte)g, (byte)b, 255); }

    [RuntimeInitializeOnLoadMethod]
    static void Boot() { new GameObject("Game").AddComponent<Game>(); }

    static void LoadLine()
    {
        var rows = Resources.Load<TextAsset>("route").text.Split('\n');
        line = new Vector2[rows.Length];
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        for (int i = 0; i < rows.Length; i++)
        {
            var v = rows[i].Trim().Split(' ');
            line[i] = new Vector2(float.Parse(v[0], ci), float.Parse(v[1], ci));
        }
        Route = (line.Length - 1) * Gap;
    }

    // point at distance s (metres) along the real track; extends straight past both ends
    static Vector3 P(float s, float y)
    {
        int i = Mathf.Clamp((int)(s / Gap), 0, line.Length - 2);
        var v = Vector2.LerpUnclamped(line[i], line[i + 1], s / Gap - i);
        return new Vector3(v.x, y, v.y);
    }
    static Quaternion R(float s) { return Quaternion.LookRotation(P(s + 5, 0) - P(s - 5, 0)); }
    // point "off" metres to the right (negative = left) of the track
    static Vector3 Off(float s, float off, float y) { return P(s, y) + R(s) * Vector3.right * off; }

    static bool NearBridge(float s, float margin)
    {
        for (int i = 0; i < Bridges.GetLength(0); i++)
            if (Mathf.Abs(s - Bridges[i, 0]) < Bridges[i, 1] / 2 + margin) return true;
        return false;
    }

    // true if a point is clear of the whole line (stops objects landing on curves)
    static bool Clear(Vector3 p, float d)
    {
        var q = new Vector2(p.x, p.z);
        foreach (var v in line)
            if ((v - q).sqrMagnitude < d * d) return false;
        return true;
    }

    Material M(Color c)
    {
        Material m;
        if (!mats.TryGetValue(c, out m))
        {
            m = new Material(baseMat) { color = c, enableInstancing = true };
            m.SetFloat("_Glossiness", 0.15f);
            mats[c] = m;
        }
        return m;
    }

    Transform Box(Transform parent, Vector3 p, Vector3 s, Color c, PrimitiveType t = PrimitiveType.Cube)
    {
        var g = GameObject.CreatePrimitive(t);
        Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = p;
        g.transform.localScale = s;
        g.GetComponent<Renderer>().sharedMaterial = M(c);
        return g.transform;
    }

    Transform Node(string name, Vector3 p, Quaternion r)
    {
        var t = new GameObject(name).transform;
        t.SetParent(transform, false);
        t.SetPositionAndRotation(p, r);
        return t;
    }

    void Start()
    {
        Application.logMessageReceived += Catch;
        Application.targetFrameRate = 60;
        LoadLine();
        QualitySettings.shadowDistance = 90;
        QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable; // sharper track and ground far away
        baseMat = Resources.Load<Material>("Base");
        logo = Resources.Load<Texture2D>("logo");
        var cam = Camera.main;
        cam.clearFlags = CameraClearFlags.Skybox;
        cam.backgroundColor = C(205, 213, 221); // haze colour at the horizon of the sky picture
        var sky = new Material(Resources.Load<Material>("Sky"));
        sky.mainTexture = Resources.Load<Texture2D>("sky");
        RenderSettings.skybox = sky;
        cam.farClipPlane = 900;
        cam.fieldOfView = 55;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = cam.backgroundColor;
        RenderSettings.fogStartDistance = 150;
        RenderSettings.fogEndDistance = 850;

        ground = Box(transform, Vector3.zero, new Vector3(2400, 1, 2400), Grass);
        var grassMat = new Material(baseMat) { color = Color.white, mainTexture = Resources.Load<Texture2D>("ground") };
        grassMat.SetFloat("_Glossiness", 0.02f);
        grassMat.mainTextureScale = new Vector2(300, 300);   // one tile = 8 m
        grassMat.mainTexture.anisoLevel = 8;
        Paint(ground, grassMat);
        soilMat = Textured(Soil, C(120, 55, 30), 10);
        BuildTrack();
        BuildScenery();
        BuildBridge();
        Station(StationA, "NAGERCOIL JN");
        Station(Route - 110f, "KANYAKUMARI");
        BuildTrain();
        BuildSound();
        foreach (Transform t in transform)
            if (t.name == "tree" || t.name == "palm" || t.name == "hill" || t.name == "span" ||
                t.name == "bush" || t.name == "grove" || t.name == "grass" || t.name == "rock" || t.name == "house" || t.name == "mill")
                scenery.Add(t);
    }

    Part LoadPart(string file, string image)
    {
        var r = new System.IO.BinaryReader(new System.IO.MemoryStream(Resources.Load<TextAsset>(file).bytes));
        int nv = r.ReadInt32(), ni = r.ReadInt32();
        var p = new Part { v = new Vector3[nv], uv = new Vector2[nv], tri = new int[ni] };
        for (int i = 0; i < nv; i++) p.v[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        for (int i = 0; i < nv; i++) p.uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
        for (int i = 0; i < ni; i++) p.tri[i] = r.ReadInt32();
        p.mat = new Material(baseMat) { color = Color.white, mainTexture = Resources.Load<Texture2D>(image) };
        p.mat.SetFloat("_Glossiness", 0.2f);
        if (p.mat.mainTexture != null) p.mat.mainTexture.anisoLevel = 8;
        return p;
    }

    void BuildTrack()
    {
        parts = new[] { LoadPart("rail", "railway"), LoadPart("bed", "ballast"), LoadPart("ohe", "electric") };
        for (int i = 0; i < Tiles; i++)
        {
            tileAt[i] = int.MinValue;
            for (int k = 0; k < parts.Length; k++)
            {
                var g = new GameObject("tile", typeof(MeshFilter), typeof(MeshRenderer));
                g.transform.SetParent(transform, false);
                tileMesh[i, k] = new Mesh();
                g.GetComponent<MeshFilter>().sharedMesh = tileMesh[i, k];
                g.GetComponent<MeshRenderer>().sharedMaterial = parts[k].mat;
            }
        }
    }

    // reuse a few track tiles around the train and bend each one along the map line
    void UpdateTrack()
    {
        int first = Mathf.FloorToInt(pos / Tile) - 7;
        for (int n = first; n < first + Tiles; n++)
        {
            int slot = ((n % Tiles) + Tiles) % Tiles;
            if (tileAt[slot] == n) continue;
            tileAt[slot] = n;
            for (int k = 0; k < parts.Length; k++)
            {
                var src = parts[k];
                float wide = k == 0 ? RailWide : k == 1 ? BedWide : 1f; // 0 rail, 1 ballast, 2 OHE
                int count = src.v.Length;
                var v = new Vector3[count * 2];
                var uv = new Vector2[count * 2];
                var tris = new int[src.tri.Length * 2];
                for (int line2 = 0; line2 < 2; line2++)
                {
                    for (int i = 0; i < count; i++)
                    {
                        v[line2 * count + i] = Off(n * Tile + src.v[i].z, src.v[i].x * wide + line2 * TrackGap, G + src.v[i].y);
                        uv[line2 * count + i] = k == 1 // ballast: stones mapped from above, one picture = 2 m
                            ? new Vector2(src.v[i].x * wide / 2f, (Mathf.Repeat(n * Tile, 2f) + src.v[i].z) / 2f)
                            : src.uv[i];
                    }
                    for (int i = 0; i < src.tri.Length; i++) tris[line2 * src.tri.Length + i] = src.tri[i] + line2 * count;
                }
                var m = tileMesh[slot, k];
                m.Clear();
                m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.vertices = v;
                m.uv = uv;
                m.triangles = tris;
                m.RecalculateNormals();
                m.RecalculateBounds();
            }
        }
    }

    // distance from the first line for something on the left (-1) or right (+1) of both lines
    static float Beside(int side, float d) { return side > 0 ? TrackGap + d : -d; }

    void BuildScenery()
    {
        var rnd = new System.Random(7);
        for (float z = -200; z < Route + 300; z += 14)
        {
            bool river = NearBridge(z, 12);
            foreach (int side in new[] { -1, 1 })
            {
                if (river) continue;
                bool station = z < 320 || z > Route - 260;
                float d = (station ? 22 : 9) + (float)rnd.NextDouble() * 35;
                var p = Off(z + (float)rnd.NextDouble() * 10, Beside(side, d), G);
                if (!Clear(p, 7)) continue;
                if (rnd.Next(3) == 0) Palm(p, rnd); else Tree(p, Rand(rnd, 0.75f, 1.3f), rnd);
            }
        }
        // bushes beside the line
        for (float z = 0; z < Route; z += 6)
        {
            if (NearBridge(z, 8)) continue;
            var side = rnd.Next(2) == 0 ? -1 : 1;
            if (side < 0 && (z < 320 || z > Route - 260)) continue;
            var bp = Off(z, Beside(side, 5 + rnd.Next(5)), G);
            if (!Clear(bp, 4)) continue;
            Spawn("bush", "bush" + rnd.Next(1, 3), bp, rnd.Next(360), Rand(rnd, 0.7f, 1.4f));
        }
        // grass and a few rocks close to the line
        for (float z = 0; z < Route; z += 2.2f)
        {
            if (NearBridge(z, 8)) continue;
            int side = rnd.Next(2) == 0 ? -1 : 1;
            if (side < 0 && (z < 320 || z > Route - 260)) continue;
            var gp = Off(z, Beside(side, Rand(rnd, 3.8f, 9f)), G);
            if (!Clear(gp, 3)) continue;
            if (rnd.Next(16) == 0) Spawn("rock", "rock" + rnd.Next(1, 3), gp, rnd.Next(360), Rand(rnd, 0.5f, 1.2f));
            else Card("grass", "grasscard", gp, rnd.Next(360), Rand(rnd, 1.4f, 2.4f), Rand(rnd, 0.45f, 0.85f), 2)
                .GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        // small wooded mounds in the fields
        for (float z = 380; z < Route - 340; z += 170)
        {
            if (NearBridge(z, 60)) continue;
            var gp = Off(z, Beside(rnd.Next(2) == 0 ? -1 : 1, Rand(rnd, 55f, 100f)), G - 0.8f);
            float size = Rand(rnd, 0.8f, 1.2f);
            if (Clear(gp, 35)) Card("grove", "grove", gp, 0, 30 * size, 19 * size, 1);
        }
        // village houses
        for (float z = 320; z < Route - 300; z += 210)
        {
            if (NearBridge(z, 40)) continue;
            int side = rnd.Next(2) == 0 ? -1 : 1;
            for (int i = 0; i < 4; i++)
                {
                    var hp = Off(z + i * 13, Beside(side, 28 + rnd.Next(14)), G);
                    if (Clear(hp, 15)) House(hp, rnd);
                }
        }
        // wind mills (common near Kanyakumari)
        for (float z = 1400; z < Route; z += 380)
        {
            var mp = Off(z, (rnd.Next(2) == 0 ? -1 : 1) * (90 + rnd.Next(80)), G);
            if (!Clear(mp, 40)) continue;
            var w = Node("mill", mp, Quaternion.identity);
            Box(w, new Vector3(0, 20, 0), new Vector3(1.4f, 20, 1.4f), Color.white, PrimitiveType.Cylinder);
            var hub = new GameObject("hub").transform;
            hub.SetParent(w, false);
            hub.localPosition = new Vector3(0, 40, -1.2f);
            for (int i = 0; i < 3; i++)
            {
                var q = Quaternion.Euler(0, 0, i * 120);
                Box(hub, q * new Vector3(0, 7, 0), new Vector3(1, 14, 0.2f), Color.white).localRotation = q;
            }
            blades.Add(hub);
        }
        // (clouds come from the sky picture)
        sky = Node("sky", Vector3.zero, Quaternion.identity);
        // red soil fields
        for (float z = 250; z < Route - 300; z += 170)
        {
            if (NearBridge(z, 120)) continue;
            float side = rnd.Next(2) == 0 ? -1 : 1;
            var fp = Off(z, side * 110, G);
            if (Clear(fp, 80)) Paint(Box(transform, fp, new Vector3(90, 0.06f, 120), Soil), soilMat);
        }
        // hills
        // shapes come from a terrain model, reduced to a few thousand triangles
        for (float z = -300; z < Route + 800; z += 260)
            foreach (int side in new[] { -1, 1 })
            {
                var at = Off(z, side * (330 + rnd.Next(100)), 0);
                if (!Clear(at, 200)) continue;
                float turn = R(z).eulerAngles.y + 90 * side; // long side runs along the line
                var hill = Spawn("hill", "mountain" + rnd.Next(1, 4), at, turn, 1);
                hill.localScale = new Vector3(Rand(rnd, 170, 220), Rand(rnd, 60, 150), Rand(rnd, 200, 240));
            }
    }

    void House(Vector3 p, System.Random rnd)
    {
        var t = Node("house", p, Quaternion.Euler(0, rnd.Next(-15, 15), 0));
        Color[] walls = { Cream, C(120, 170, 190), C(225, 165, 130), C(235, 215, 130) };
        Box(t, new Vector3(0, 1.8f, 0), new Vector3(7, 3.6f, 6), walls[rnd.Next(walls.Length)]);
        foreach (int d in new[] { -1, 1 })
            Box(t, new Vector3(0, 4.3f, d * 1.6f), new Vector3(7.6f, 0.2f, 3.8f), C(165, 70, 50))
                .localRotation = Quaternion.Euler(d * 28, 0, 0);
        Box(t, new Vector3(0, 1.2f, -3.02f), new Vector3(1.2f, 2.4f, 0.1f), Trunk);
        foreach (int d in new[] { -1, 1 })
            Box(t, new Vector3(d * 2.2f, 2, -3.02f), new Vector3(1.3f, 1.2f, 0.1f), Dark);
    }

    void Paint(Transform t, Material m) { t.GetComponent<Renderer>().sharedMaterial = m; }

    // value noise that repeats every "cells" steps, so the texture has no visible seams
    static float Noise(float x, float y, int cells)
    {
        int xi = (int)x, yi = (int)y;
        float tx = x - xi, ty = y - yi;
        tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
        return Mathf.Lerp(Mathf.Lerp(Hash(xi % cells, yi % cells), Hash((xi + 1) % cells, yi % cells), tx),
                          Mathf.Lerp(Hash(xi % cells, (yi + 1) % cells), Hash((xi + 1) % cells, (yi + 1) % cells), tx), ty);
    }
    static float Hash(int x, int y)
    {
        float v = Mathf.Sin(x * 127.1f + y * 311.7f) * 43758.55f;
        return v - Mathf.Floor(v);
    }

    // grass / soil texture made in code: big patches, small patches and grain
    Material Textured(Color a, Color b, float tiling)
    {
        const int n = 256;
        var tex = new Texture2D(n, n, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Repeat, anisoLevel = 8 };
        var rnd = new System.Random(3);
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float big = Noise(x * 5f / n, y * 5f / n, 5), mid = Noise(x * 19f / n, y * 19f / n, 19);
                float grain = (float)rnd.NextDouble();
                var c = Color.Lerp(a, b, Mathf.Clamp01((big - 0.35f) * 1.8f));
                px[y * n + x] = c * (0.78f + mid * 0.28f + grain * 0.18f);
            }
        tex.SetPixels(px);
        tex.Apply();
        var m = new Material(baseMat) { color = Color.white, mainTexture = tex, enableInstancing = true };
        m.SetFloat("_Glossiness", 0.05f);
        m.mainTextureScale = new Vector2(tiling, tiling);
        return m;
    }

    static float Rand(System.Random r, float a, float b) { return a + (float)r.NextDouble() * (b - a); }

    // trees, palms, bushes, grass and rocks: "Ultimate Nature Pack" by Quaternius (CC0)
    class Prop { public Mesh mesh; public Material[] mats; }
    readonly Dictionary<string, Prop> props = new Dictionary<string, Prop>();

    // one shared mesh per model, so thousands of copies stay cheap
    Transform Spawn(string kind, string model, Vector3 p, float angle, float scale)
    {
        Prop prop;
        if (!props.TryGetValue(model, out prop))
        {
            var parts = LoadModel(model);
            var join = new CombineInstance[parts.Count];
            var mats = new Material[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                join[i] = new CombineInstance { mesh = parts[i].mesh, transform = Matrix4x4.identity };
                mats[i] = parts[i].mat;
                mats[i].SetFloat("_Glossiness", 0.05f);
            }
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.CombineMeshes(join, false, true);
            props[model] = prop = new Prop { mesh = mesh, mats = mats };
        }
        var t = Node(kind, p, Quaternion.Euler(0, angle, 0));
        t.localScale = Vector3.one * scale;
        t.gameObject.AddComponent<MeshFilter>().sharedMesh = prop.mesh;
        t.gameObject.AddComponent<MeshRenderer>().sharedMaterials = prop.mats;
        return t;
    }

    // flat photo cut-outs: two crossed cards (trees, grass) or one card that turns to the camera (groves)
    Transform Card(string kind, string picture, Vector3 p, float angle, float width, float height, int cards)
    {
        Prop prop;
        string key = picture + cards;
        if (!props.TryGetValue(key, out prop))
        {
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var tri = new List<int>();
            for (int c = 0; c < cards; c++)
            {
                var side = Quaternion.Euler(0, c * 180f / cards, 0) * Vector3.right * 0.5f;
                int n = v.Count;
                v.Add(-side); v.Add(-side + Vector3.up); v.Add(side + Vector3.up); v.Add(side);
                uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(0, 1)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(1, 0));
                tri.AddRange(new[] { n, n + 1, n + 2, n, n + 2, n + 3, n, n + 2, n + 1, n, n + 3, n + 2 }); // both faces
            }
            var mesh = new Mesh();
            mesh.SetVertices(v);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(tri, 0);
            var normals = new Vector3[v.Count];
            for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up; // same light on both faces
            mesh.normals = normals;
            mesh.RecalculateBounds();
            var tex = Resources.Load<Texture2D>(picture);
            tex.wrapMode = TextureWrapMode.Clamp;
            var mat = new Material(Resources.Load<Material>("Cutout")) { mainTexture = tex, enableInstancing = true };
            props[key] = prop = new Prop { mesh = mesh, mats = new[] { mat } };
        }
        var t = Node(kind, p, Quaternion.Euler(0, angle, 0));
        t.localScale = new Vector3(width, height, width);
        t.gameObject.AddComponent<MeshFilter>().sharedMesh = prop.mesh;
        t.gameObject.AddComponent<MeshRenderer>().sharedMaterials = prop.mats;
        return t;
    }

    void Tree(Vector3 p, float s, System.Random rnd) { Card("tree", "leaftree" + rnd.Next(1, 4), p, rnd.Next(360), 7.5f * s, 7.5f * s, 2); }

    void Palm(Vector3 p, System.Random rnd) { Spawn("palm", "palm" + rnd.Next(1, 4), p, rnd.Next(360), Rand(rnd, 0.8f, 1.15f)); }

    void BuildBridge()
    {
        for (int b = 0; b < Bridges.GetLength(0); b++)
        {
            float s = Bridges[b, 0], len = Mathf.Max(Bridges[b, 1], 12);
            var t = Node("span", P(s, G), R(s));
            Box(t, new Vector3(TrackGap / 2, 0.03f, 0), new Vector3(120, 0.04f, len * 0.8f), Water);
            foreach (float x in new[] { -3f, TrackGap + 3f })
            {
                Box(t, new Vector3(x, 0.5f, 0), new Vector3(0.35f, 0.9f, len), Steel);
                for (float k = -len / 2; k <= len / 2; k += 4)
                    Box(t, new Vector3(x, 1.4f, k), new Vector3(0.15f, 0.9f, 0.15f), Grey);
                Box(t, new Vector3(x, 1.85f, 0), new Vector3(0.15f, 0.12f, len), Grey);
            }
        }
        var at = Bridges[1, 0] - 80;
        var sign = Node("sign", Off(at, -5, G), R(at));
        Box(sign, new Vector3(0, 1.2f, 0), new Vector3(0.15f, 2.4f, 0.15f), Dark);
        Board(sign, "board_bridge", new Vector3(0, 3f, 0), 0, 3.2f);
    }

    // a two-sided board showing a picture; width is in metres, height is half of it
    void Board(Transform parent, string picture, Vector3 p, float turn, float width)
    {
        var mat = new Material(baseMat) { color = Color.white, mainTexture = Resources.Load<Texture2D>(picture) };
        mat.SetFloat("_Glossiness", 0f);
        if (mat.mainTexture != null) mat.mainTexture.anisoLevel = 8; // a missing picture must not stop the game
        var holder = new GameObject("board").transform;
        holder.SetParent(parent, false);
        holder.localPosition = p;
        holder.localRotation = Quaternion.Euler(0, turn, 0);
        foreach (int face in new[] { 0, 180 })
        {
            var q = Box(holder, Quaternion.Euler(0, face, 0) * new Vector3(0, 0, -0.07f), new Vector3(width, width / 2, 1), Color.white, PrimitiveType.Quad);
            q.localRotation = Quaternion.Euler(0, face, 0);
            Paint(q, mat);
        }
        Box(holder, Vector3.zero, new Vector3(width + 0.1f, width / 2 + 0.1f, 0.12f), Dark);
    }

    // simple passenger built from basic shapes, merged into one mesh per colour set
    Prop Person(Color shirt, Color lower, Color skin, bool sari)
    {
        var shapes = new Dictionary<PrimitiveType, Mesh>();
        foreach (var type in new[] { PrimitiveType.Cube, PrimitiveType.Sphere, PrimitiveType.Cylinder })
        {
            var g = GameObject.CreatePrimitive(type);
            shapes[type] = g.GetComponent<MeshFilter>().sharedMesh;
            Destroy(g);
        }
        var groups = new Dictionary<Color, List<CombineInstance>>();
        System.Action<PrimitiveType, Color, Vector3, Vector3> add = (type, c, p, size) =>
        {
            if (!groups.ContainsKey(c)) groups[c] = new List<CombineInstance>();
            groups[c].Add(new CombineInstance { mesh = shapes[type], transform = Matrix4x4.TRS(p, Quaternion.identity, size) });
        };
        foreach (int d in new[] { -1, 1 })
        {
            if (!sari) add(PrimitiveType.Cube, lower, new Vector3(d * 0.11f, 0.43f, 0), new Vector3(0.17f, 0.86f, 0.19f));
            add(PrimitiveType.Cube, shirt, new Vector3(d * 0.28f, 1.17f, 0), new Vector3(0.1f, 0.6f, 0.13f));
        }
        if (sari) add(PrimitiveType.Cylinder, shirt, new Vector3(0, 0.46f, 0), new Vector3(0.42f, 0.46f, 0.32f));
        add(PrimitiveType.Cube, shirt, new Vector3(0, 1.19f, 0), new Vector3(0.44f, 0.64f, 0.25f));
        add(PrimitiveType.Sphere, skin, new Vector3(0, 1.67f, 0), new Vector3(0.27f, 0.3f, 0.27f));
        add(PrimitiveType.Sphere, Dark, new Vector3(0, 1.77f, -0.03f), new Vector3(0.29f, 0.18f, 0.29f));
        var join = new List<CombineInstance>();
        var mat = new List<Material>();
        foreach (var pair in groups)
        {
            var one = new Mesh();
            one.CombineMeshes(pair.Value.ToArray(), true, true);
            join.Add(new CombineInstance { mesh = one, transform = Matrix4x4.identity });
            mat.Add(M(pair.Key));
        }
        var mesh = new Mesh();
        mesh.CombineMeshes(join.ToArray(), false, true);
        return new Prop { mesh = mesh, mats = mat.ToArray() };
    }

    List<Prop> people;

    void Crowd(float z)
    {
        if (people == null)
        {
            var skin = C(165, 115, 80);
            people = new List<Prop> {
                Person(C(230, 230, 235), C(40, 45, 70), skin, false), Person(C(60, 120, 190), C(45, 45, 50), C(140, 95, 65), false),
                Person(C(190, 50, 60), C(190, 50, 60), skin, true), Person(C(40, 140, 100), C(40, 140, 100), C(150, 105, 75), true),
                Person(C(235, 165, 40), C(235, 235, 230), skin, false), Person(C(130, 60, 140), C(130, 60, 140), skin, true) };
        }
        var rnd = new System.Random((int)z);
        var group = new GameObject("crowd");
        group.transform.SetParent(transform, false);
        crowds.Add(group);
        crowdAt.Add(z);
        for (int i = 0; i < 48; i++)
        {
            float s = z + Rand(rnd, -95f, 95f);
            float x = rnd.Next(3) == 0 ? Rand(rnd, -11f, -8.6f) : Rand(rnd, -6.4f, -3.2f); // keep clear of the pillars
            var prop = people[rnd.Next(people.Count)];
            var t = new GameObject("person", typeof(MeshFilter), typeof(MeshRenderer)).transform;
            t.SetParent(group.transform, false);
            t.SetPositionAndRotation(Off(s, x, G + 1.1f), R(s) * Quaternion.Euler(0, rnd.Next(360), 0));
            t.localScale = Vector3.one * Rand(rnd, 0.9f, 1.05f);
            t.GetComponent<MeshFilter>().sharedMesh = prop.mesh;
            t.GetComponent<MeshRenderer>().sharedMaterials = prop.mats;
            if (i % 4 == 0) walkers.Add(new Walker { t = t, s = s, x = x, phase = Rand(rnd, 0, 6f), pace = Rand(rnd, 0.1f, 0.18f) });
        }
    }

    // Platform model: "railway platform india style" (CGTrader), own track removed and colours added
    List<ModelPart> platform;

    void Station(float z, string name)
    {
        if (platform == null) platform = LoadModel("station");
        const float Module = 34.44f, Side = -7.44f; // platform edge ends up 2.35 m left of the track
        for (int m = 0; m < 6; m++)
        {
            float at = z + (m - 2.5f) * Module;
            var piece = Node("platform", Off(at, Side, G), R(at));
            Place(piece, platform, 0, 1);
            foreach (Transform part in piece) part.localPosition = new Vector3(0, 0, -2.09f); // centre the model
            Box(piece, new Vector3(4.94f, 1.12f, 0), new Vector3(0.3f, 0.05f, Module), Yellow);
        }
        // station building behind the platform
        var t = Node("station", P(z, G), R(z));
        Box(t, new Vector3(-16, 3, 0), new Vector3(6, 6, 50), Cream);
        for (float k = -20; k <= 20; k += 5)
            Box(t, new Vector3(-12.95f, 2.2f, k), new Vector3(0.1f, 2.4f, 1.8f), Dark);
        // name boards: along the platform facing the line, and at both ends facing the train
        string picture = name.StartsWith("NAGER") ? "board_ncj" : "board_cape";
        foreach (float k in new[] { -70f, 0f, 70f })
        {
            var b = Node("nameboard", Off(z + k, -5.6f, G), R(z + k));
            Board(b, picture, new Vector3(0, 3.5f, 0), -90, 4f);
            foreach (int d in new[] { -1, 1 })
                Box(b, new Vector3(0, 1.8f, d * 1.7f), new Vector3(0.12f, 1.5f, 0.12f), Dark);
        }
        foreach (float k in new[] { -108f, 108f })
        {
            var b = Node("nameboard", Off(z + k, -5f, G), R(z + k));
            Board(b, picture, new Vector3(0, 3.2f, 0), 0, 4.6f);
            Box(b, new Vector3(0, 1.1f, 0), new Vector3(0.18f, 2.2f, 0.18f), Dark);
        }
        Crowd(z);
        // platform noise, louder as you come closer
        var crowd = Node("noise", P(z, 2), Quaternion.identity).gameObject.AddComponent<AudioSource>();
        crowd.clip = Resources.Load<AudioClip>("crowd");
        crowd.loop = true;
        crowd.spatialBlend = 1;
        crowd.rolloffMode = AudioRolloffMode.Linear;
        crowd.minDistance = 40;
        crowd.maxDistance = 320;
        crowd.volume = 0.8f;
        crowd.Play();
    }

    // Loco: "WAG 9 Indian Locomotive Lowpoly count" by keyframesvisual, CC BY 4.0
    // Coach: "Indian Train (Interior, Exterior)" by nayan pachori, CC BY 4.0
    class ModelPart { public Mesh mesh; public Material mat; }

    List<ModelPart> LoadModel(string name)
    {
        var r = new System.IO.BinaryReader(new System.IO.MemoryStream(Resources.Load<TextAsset>(name).bytes));
        var list = new List<ModelPart>();
        int count = r.ReadInt32();
        for (int p = 0; p < count; p++)
        {
            var color = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            int tex = r.ReadInt32(), nv = r.ReadInt32(), ni = r.ReadInt32();
            var v = new Vector3[nv];
            var uv = new Vector2[nv];
            var tri = new int[ni];
            for (int i = 0; i < nv; i++) v[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            for (int i = 0; i < nv; i++) uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
            for (int i = 0; i < ni; i++) tri[i] = r.ReadInt32();
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.vertices = v;
            mesh.uv = uv;
            mesh.triangles = tri;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var mat = new Material(baseMat) { color = color, enableInstancing = true };
            if (tex >= 0) mat.mainTexture = Resources.Load<Texture2D>(name + "_" + tex);
            mat.SetFloat("_Glossiness", 0.25f);
            list.Add(new ModelPart { mesh = mesh, mat = mat });
        }
        return list;
    }

    void Place(Transform parent, List<ModelPart> model, float height, float wide)
    {
        foreach (var p in model)
        {
            var g = new GameObject("part", typeof(MeshFilter), typeof(MeshRenderer));
            g.transform.SetParent(parent, false);
            g.transform.localPosition = new Vector3(0, height, 0);
            g.transform.localScale = new Vector3(wide, 1, 1);
            g.GetComponent<MeshFilter>().sharedMesh = p.mesh;
            g.GetComponent<MeshRenderer>().sharedMaterial = p.mat;
        }
    }

    // cars[0] = WAG-9 loco, others = coaches
    void BuildTrain()
    {
        var loco = LoadModel("loco");
        // "Exquisite 3D Indian LHB Train Model" by lakshyasharma11052002, CC BY 4.0
        var lhb = LoadModel("lhb");
        for (int i = 0; i < Coaches; i++)
        {
            var t = Node("car", Vector3.zero, Quaternion.identity);
            if (i == 0) Place(t, loco, 0.3f, LocoWide);
            else Place(t, lhb, 1.53f, 1); // wheels sit on the rail
            cars[i] = t;
        }
        // the LHB model has no interior, so the inside view swaps in the older coach
        outsideShell = new GameObject("outside").transform;
        outsideShell.SetParent(cars[1], false);
        for (int i = cars[1].childCount - 1; i >= 0; i--)
            if (cars[1].GetChild(i) != outsideShell) cars[1].GetChild(i).SetParent(outsideShell, false);
        inside = new GameObject("inside").transform;
        inside.SetParent(cars[1], false);
        Place(inside, LoadModel("coach"), 2.75f, CoachWide);
        inside.gameObject.SetActive(false);
        coachLight = new GameObject("coachLights");
        coachLight.transform.SetParent(cars[1], false);
        foreach (float z in new[] { -5f, 3f })
        {
            var l = new GameObject("lamp").AddComponent<Light>();
            l.transform.SetParent(coachLight.transform, false);
            l.transform.localPosition = new Vector3(0.5f, 3.9f, z);
            l.range = 12;
            l.intensity = 0.9f;
        }
        coachLight.SetActive(false);
    }

    AudioSource Sound(string clip, bool loop, float volume)
    {
        var a = gameObject.AddComponent<AudioSource>();
        if (clip != null) a.clip = Resources.Load<AudioClip>(clip);
        a.loop = loop;
        a.volume = volume;
        if (loop) a.Play();
        return a;
    }

    void BuildSound()
    {
        engine = Sound("engine", true, 0.25f);
        rolling = Sound("rolling", true, 0f);
        squeal = Sound("squeal", true, 0f);
        horn = Sound("horn", false, 0.9f);
        voice = Sound(null, false, 1f);
        clack = Resources.Load<AudioClip>("clack");
    }

    void Update()
    {
        // SPEED + always pulls in the chosen direction; top speed 130 km/h
        float accel = (gas ? 1.8f : 0f) - (brake ? 2.8f : 0f);
        speed = Mathf.Clamp(speed + accel * Time.deltaTime, 0f, 36.1f);
        float step = speed * warp * Time.deltaTime;
        pos = Mathf.Clamp(pos + dir * step, MinPos, Route);
        if ((dir > 0 && pos >= Route) || (dir < 0 && pos <= MinPos)) speed = 0;

        engine.pitch = 0.8f + speed / 30f;
        rolling.volume = Mathf.Clamp01(speed / 30f) * 0.5f;
        rolling.pitch = 0.7f + speed / 60f;
        squeal.volume = brake && speed > 1 && speed < 14 ? 0.12f : 0f;
        odometer += step;
        if (odometer > 13 && Time.time - lastClack > 0.35f) // wheels crossing a rail joint
        {
            odometer = 0;
            lastClack = Time.time;
            voice.PlayOneShot(clack, 0.25f + speed / 70f);
        }
        // station announcements
        if (welcomeAt > 0 && Time.time > welcomeAt)
        {
            welcomeAt = 0;
            voice.PlayOneShot(Resources.Load<AudioClip>("announce_ncj"));
        }
        if (!arrived && pos > Route - 220)
        {
            arrived = true;
            voice.PlayOneShot(Resources.Load<AudioClip>("announce_cape"));
        }
        if (pos < Route - 600) arrived = false;

        // people on the platforms
        for (int i = 0; i < crowds.Count; i++) crowds[i].SetActive(Mathf.Abs(pos - crowdAt[i]) < 600);
        foreach (var w in walkers)
        {
            if (!w.t.gameObject.activeInHierarchy) continue;
            float swing = Time.time * w.pace + w.phase;
            float s = w.s + Mathf.Sin(swing) * 7;
            w.t.position = Off(s, w.x, G + 1.1f + Mathf.Abs(Mathf.Sin(Time.time * 5 + w.phase)) * 0.04f);
            w.t.rotation = R(s) * Quaternion.Euler(0, Mathf.Cos(swing) > 0 ? 0 : 180, 0);
        }

        UpdateTrack();
        for (int i = 0; i < Coaches; i++)
        {
            float z = i == 0 ? pos - 3.5f : pos - 26.4f - (i - 1) * 23.9f;
            cars[i].SetPositionAndRotation(P(z, G), R(z));
        }
        var at = P(pos, 0);
        ground.position = new Vector3(Mathf.Floor(at.x / 8f) * 8f, 0, Mathf.Floor(at.z / 8f) * 8f);
        sky.position = new Vector3(at.x, 0, at.z - 200);
        foreach (var h in blades) h.Rotate(0, 0, 40 * Time.deltaTime);

        // draw only nearby scenery, to keep phones smooth
        var here = P(pos, 0);
        if ((int)(pos / 50) != shownAt)
        {
            shownAt = (int)(pos / 50);
            foreach (var t in scenery)
            {
                var d = t.position - here;
                // small things are drawn only close by
                float far = t.name == "grass" ? 120 : t.name == "bush" || t.name == "rock" ? 300 :
                            t.name == "tree" || t.name == "palm" || t.name == "grove" ? 600 : 900;
                if (t.name == "grove") t.rotation = Quaternion.LookRotation(new Vector3(d.x, 0, d.z));
                t.gameObject.SetActive(d.x * d.x + d.z * d.z < far * far);
            }
        }
    }

    void LateUpdate()
    {
        var cam = Camera.main.transform;
        coachLight.SetActive(view == 2);
        inside.gameObject.SetActive(view == 2);
        outsideShell.gameObject.SetActive(view != 2);
        Camera.main.nearClipPlane = view == 2 ? 0.1f : 0.3f;
        Camera.main.fieldOfView = view == 1 ? 40 : 55; // narrower lens in the cab, so the track looks wide
        var look = Quaternion.Euler(lookY, lookX, 0); // dragging turns your head
        if (view == 1)
        {
            // when reversing, ride the rear end and look back
            float s = dir > 0 ? pos + 7.6f : pos - 26.4f - (Coaches - 2) * 23.9f - 12.5f;
            cam.position = P(s, G + 3.1f);
            cam.rotation = R(s) * Quaternion.Euler(0, dir > 0 ? 0 : 180, 0) * look * Quaternion.Euler(3, 0, 0);
        }
        else if (view == 2)
        {
            cam.position = cars[1].TransformPoint(new Vector3(0.5f, 3.1f, -7.5f));
            cam.rotation = cars[1].rotation * look;
        }
        else
        {
            var target = P(pos - 8, G + 2);
            var p = target + R(pos - 8) * Quaternion.Euler(-orbitTilt, orbitYaw, 0) * Vector3.forward * orbitDist;
            p.y = Mathf.Max(p.y, G + 1.5f);
            cam.position = p;
            cam.LookAt(target);
        }
    }

    static string firstError;
    static void Catch(string message, string trace, LogType type)
    {
        if (firstError == null && (type == LogType.Exception || type == LogType.Error)) firstError = message + "\n" + trace;
    }

    void OnGUI()
    {
        float k = Screen.height / 720f;
        GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1));
        float w = Screen.width / k;
        GUI.skin.label.fontSize = 30;
        GUI.skin.button.fontSize = 34;
        if (view == 1) // simple cab dashboard
        {
            GUI.color = new Color(0.12f, 0.13f, 0.16f);
            GUI.DrawTexture(new Rect(0, 610, w, 110), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(0, 0, 18, 610), Texture2D.whiteTexture);     // window pillars at the sides,
            GUI.DrawTexture(new Rect(w - 18, 0, 18, 610), Texture2D.whiteTexture); // not across the track
            GUI.color = Color.white;
        }
        GUI.DrawTexture(new Rect(20, 20, 140, 140), logo);
        GUI.Label(new Rect(180, 30, 800, 50), "Speed: " + Mathf.RoundToInt(speed * 3.6f) + " km/h");
        GUI.Label(new Rect(180, 80, 800, 50), pos >= Route ? "Reached Kanyakumari!" :
            "Kanyakumari: " + ((Route - pos) / 1000f).ToString("0.0") + " km");
        GUI.Label(new Rect(180, 130, 800, 50), "Drag screen to move camera");
        if (GUI.Button(new Rect(w - 260, 30, 230, 90), "CAMERA"))
        {
            view = (view + 1) % 3;
            lookX = lookY = 0;
            orbitYaw = 149; orbitTilt = 15; orbitDist = 26.5f;
        }
        if (GUI.Button(new Rect(w - 260, 140, 230, 90), "HORN")) horn.Play();
        // direction can be changed only when the train has stopped
        GUI.enabled = speed < 0.5f;
        if (GUI.Button(new Rect(w - 260, 250, 230, 90), dir > 0 ? "FORWARD >>" : "<< REVERSE")) dir = -dir;
        GUI.enabled = true;
        if (GUI.Button(new Rect(w - 260, 360, 230, 90), "TIME " + warp + "x")) warp = warp >= 4 ? 1 : warp * 2;
        if (view == 0)
        {
            if (GUI.Button(new Rect(30, 190, 110, 90), "+")) orbitDist = Mathf.Max(10, orbitDist * 0.8f);
            if (GUI.Button(new Rect(30, 290, 110, 90), "-")) orbitDist = Mathf.Min(90, orbitDist * 1.25f);
        }
        bool b = GUI.RepeatButton(new Rect(40, 560, 260, 130), "BRAKE");
        bool g = GUI.RepeatButton(new Rect(w - 300, 560, 260, 130), "SPEED +");
        if (Event.current.type == EventType.Repaint) { brake = b; gas = g; }
        if (firstError != null)
        {
            GUI.skin.label.fontSize = 22;
            GUI.color = Color.red;
            GUI.Label(new Rect(20, 390, w - 40, 160), firstError);
            GUI.color = Color.white;
        }
        // a drag that did not start on a button moves the camera
        if (Event.current.type == EventType.MouseDrag && GUIUtility.hotControl == 0)
        {
            var d = Event.current.delta;
            if (view == 0)
            {
                orbitYaw += d.x * 0.3f;
                orbitTilt = Mathf.Clamp(orbitTilt + d.y * 0.2f, 2, 70);
            }
            else
            {
                lookX = Mathf.Clamp(lookX + d.x * 0.15f, view == 1 ? -90 : -180, view == 1 ? 90 : 180);
                lookY = Mathf.Clamp(lookY + d.y * 0.1f, -25, 30);
            }
        }
    }
}
