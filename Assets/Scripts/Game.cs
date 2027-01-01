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
        Application.targetFrameRate = 60;
        LoadLine();
        QualitySettings.shadowDistance = 90;
        QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable; // sharper track and ground far away
        baseMat = Resources.Load<Material>("Base");
        logo = Resources.Load<Texture2D>("logo");
        var cam = Camera.main;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = C(170, 200, 220);
        cam.farClipPlane = 900;
        cam.fieldOfView = 55;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = cam.backgroundColor;
        RenderSettings.fogStartDistance = 150;
        RenderSettings.fogEndDistance = 850;

        ground = Box(transform, Vector3.zero, new Vector3(2400, 1, 2400), Grass);
        Paint(ground, Textured(Grass, C(140, 130, 70), 60));   // one tile = 40 m
        soilMat = Textured(Soil, C(120, 55, 30), 10);
        BuildTrack();
        BuildScenery();
        BuildBridge();
        Station(150f, "NAGERCOIL JN");
        Station(Route - 110f, "KANYAKUMARI");
        BuildTrain();
        BuildSound();
        foreach (Transform t in transform)
            if (t.name == "tree" || t.name == "palm" || t.name == "hill" || t.name == "span" ||
                t.name == "bush" || t.name == "grass" || t.name == "rock" || t.name == "house" || t.name == "mill")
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
        parts = new[] { LoadPart("rail", "railway"), LoadPart("bed", "railway"), LoadPart("ohe", "electric") };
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
                var v = new Vector3[src.v.Length];
                for (int i = 0; i < v.Length; i++)
                    v[i] = Off(n * Tile + src.v[i].z, src.v[i].x * wide, G + src.v[i].y);
                var m = tileMesh[slot, k];
                m.Clear();
                m.vertices = v;
                m.uv = src.uv;
                m.triangles = src.tri;
                m.RecalculateNormals();
                m.RecalculateBounds();
            }
        }
    }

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
                var p = Off(z + (float)rnd.NextDouble() * 10, side * d, G);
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
            var bp = Off(z, side * (5 + rnd.Next(5)), G);
            if (!Clear(bp, 4)) continue;
            Spawn("bush", "bush" + rnd.Next(1, 3), bp, rnd.Next(360), Rand(rnd, 0.7f, 1.4f));
        }
        // grass tufts and a few rocks close to the line
        for (float z = 0; z < Route; z += 2.5f)
        {
            if (NearBridge(z, 8)) continue;
            int side = rnd.Next(2) == 0 ? -1 : 1;
            if (side < 0 && (z < 320 || z > Route - 260)) continue;
            var gp = Off(z, side * Rand(rnd, 3.5f, 9f), G);
            if (!Clear(gp, 3)) continue;
            if (rnd.Next(14) == 0) Spawn("rock", "rock" + rnd.Next(1, 3), gp, rnd.Next(360), Rand(rnd, 0.5f, 1.2f));
            else Spawn("grass", "grass", gp, rnd.Next(360), Rand(rnd, 0.7f, 1.5f))
                .GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        // village houses
        for (float z = 320; z < Route - 300; z += 210)
        {
            if (NearBridge(z, 40)) continue;
            int side = rnd.Next(2) == 0 ? -1 : 1;
            for (int i = 0; i < 4; i++)
                {
                    var hp = Off(z + i * 13, side * (28 + rnd.Next(14)), G);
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
        // clouds (move with the train)
        sky = Node("sky", Vector3.zero, Quaternion.identity);
        for (int i = 0; i < 14; i++)
            Box(sky, new Vector3((rnd.Next(2) == 0 ? -1 : 1) * (150 + rnd.Next(300)), 130 + rnd.Next(60), rnd.Next(-200, 800)),
                new Vector3(70, 12, 40), C(240, 242, 245), PrimitiveType.Sphere);
        // red soil fields
        for (float z = 250; z < Route - 300; z += 170)
        {
            if (NearBridge(z, 120)) continue;
            float side = rnd.Next(2) == 0 ? -1 : 1;
            var fp = Off(z, side * 110, G);
            if (Clear(fp, 80)) Paint(Box(transform, fp, new Vector3(90, 0.06f, 120), Soil), soilMat);
        }
        // hills
        var hillShapes = new[] { HillMesh(31), HillMesh(32), HillMesh(33), HillMesh(34) };
        for (float z = -300; z < Route + 800; z += 160)
            foreach (int side in new[] { -1, 1 })
            {
                var g = new GameObject("hill", typeof(MeshFilter), typeof(MeshRenderer));
                g.transform.SetParent(transform, false);
                g.GetComponent<MeshFilter>().sharedMesh = hillShapes[rnd.Next(hillShapes.Length)];
                float h = 45 + (float)rnd.NextDouble() * 110;
                g.GetComponent<MeshRenderer>().sharedMaterials = new[] {
                    M(rnd.Next(2) == 0 ? C(55, 92, 52) : C(72, 108, 60)), M(rnd.Next(2) == 0 ? C(105, 112, 100) : C(92, 105, 88)) };
                g.transform.rotation = Quaternion.Euler(0, rnd.Next(360), 0);
                g.transform.position = Off(z, side * (320 + rnd.Next(120)), 0);
                if (!Clear(g.transform.position, 220)) { Destroy(g); continue; }
                g.name = "hill";
                g.transform.localScale = new Vector3(170, h, 190);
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

    // every triangle gets its own corners, which gives crisp low-poly shading
    static void Tri(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c)
    {
        t.Add(v.Count); v.Add(a);
        t.Add(v.Count); v.Add(b);
        t.Add(v.Count); v.Add(c);
    }

    static Mesh Build(List<Vector3> v, params List<int>[] subs)
    {
        var m = new Mesh { subMeshCount = subs.Length };
        m.SetVertices(v);
        for (int i = 0; i < subs.Length; i++) m.SetTriangles(subs[i], i);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    static float Rand(System.Random r, float a, float b) { return a + (float)r.NextDouble() * (b - a); }

    // uneven ridge with several shoulders; submesh 0 = forest slopes, 1 = rocky top
    Mesh HillMesh(int seed)
    {
        const int n = 20, rings = 6;
        var rnd = new System.Random(seed);
        var pts = new Vector3[rings, n];
        float phase = Rand(rnd, 0, 6.28f);
        for (int r = 0; r < rings; r++)
            for (int i = 0; i < n; i++)
            {
                float f = r / (float)rings;
                float a = (i + (r % 2) * 0.5f) * Mathf.PI * 2 / n;
                float spur = 1 + 0.18f * Mathf.Sin(a * 3 + phase) + Rand(rnd, -0.1f, 0.1f);
                float rad = (1 - f) * spur;
                float h = r == 0 ? 0 : Mathf.Pow(f, 1.25f) * (1 + 0.22f * Mathf.Sin(a * 2 + phase)) + Rand(rnd, -0.07f, 0.07f);
                pts[r, i] = new Vector3(Mathf.Cos(a) * rad, h, Mathf.Sin(a) * rad);
            }
        var v = new List<Vector3>();
        var low = new List<int>();
        var top = new List<int>();
        var peak = new Vector3(Rand(rnd, -0.08f, 0.08f), 1.05f, Rand(rnd, -0.08f, 0.08f));
        for (int r = 0; r < rings; r++)
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                var tris = r >= rings - 2 ? top : low;
                if (r == rings - 1) { Tri(v, tris, pts[r, i], peak, pts[r, j]); continue; }
                Tri(v, tris, pts[r, i], pts[r + 1, i], pts[r, j]);
                Tri(v, tris, pts[r, j], pts[r + 1, i], pts[r + 1, j]);
            }
        return Build(v, low, top);
    }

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

    void Tree(Vector3 p, float s, System.Random rnd) { Spawn("tree", "tree" + rnd.Next(1, 5), p, rnd.Next(360), s); }

    void Palm(Vector3 p, System.Random rnd) { Spawn("palm", "palm" + rnd.Next(1, 4), p, rnd.Next(360), Rand(rnd, 0.8f, 1.15f)); }

    void BuildBridge()
    {
        for (int b = 0; b < Bridges.GetLength(0); b++)
        {
            float s = Bridges[b, 0], len = Mathf.Max(Bridges[b, 1], 12);
            var t = Node("span", P(s, G), R(s));
            Box(t, new Vector3(0, 0.03f, 0), new Vector3(120, 0.04f, len * 0.8f), Water);
            foreach (float x in new[] { -3f, 3f })
            {
                Box(t, new Vector3(x, 0.5f, 0), new Vector3(0.35f, 0.9f, len), Steel);
                for (float k = -len / 2; k <= len / 2; k += 4)
                    Box(t, new Vector3(x, 1.4f, k), new Vector3(0.15f, 0.9f, 0.15f), Grey);
                Box(t, new Vector3(x, 1.85f, 0), new Vector3(0.15f, 0.12f, len), Grey);
            }
        }
        Sign(Off(Bridges[1, 0] - 80, -5, G), "BRIDGE\nAAGE HAI");
    }

    void Sign(Vector3 p, string text)
    {
        var t = Node("sign", p, R(Bridges[1, 0] - 80));
        Box(t, new Vector3(0, 1.2f, 0), new Vector3(0.15f, 2.4f, 0.15f), Dark);
        Box(t, new Vector3(0, 3f, 0), new Vector3(3.6f, 1.6f, 0.12f), Yellow);
        Label(t, text, new Vector3(0, 3f, -0.08f), Quaternion.identity, 0.09f);
    }

    void Label(Transform parent, string text, Vector3 p, Quaternion r, float size)
    {
        var g = new GameObject("text", typeof(MeshRenderer), typeof(TextMesh));
        g.transform.SetParent(parent, false);
        g.transform.localPosition = p;
        g.transform.localRotation = r;
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var tm = g.GetComponent<TextMesh>();
        tm.font = font; tm.text = text; tm.fontSize = 60; tm.characterSize = size;
        tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center;
        tm.color = Color.black;
        g.GetComponent<MeshRenderer>().sharedMaterial = font.material;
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
        var board = Node("board", Off(z + 40, -5, G), R(z + 40));
        Box(board, new Vector3(0, 3.4f, 0), new Vector3(5, 1.4f, 0.12f), Yellow);
        Box(board, new Vector3(0, 2, 0), new Vector3(0.15f, 2, 0.15f), Dark);
        Label(board, name, new Vector3(0, 3.4f, -0.08f), Quaternion.identity, 0.1f);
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

    AudioClip Tone(string name, float seconds, params float[] freqs)
    {
        int rate = 22050, n = (int)(rate * seconds);
        var d = new float[n];
        for (int i = 0; i < n; i++)
            foreach (var f in freqs) d[i] += Mathf.Sin(2 * Mathf.PI * f * i / rate) / freqs.Length;
        var clip = AudioClip.Create(name, n, 1, rate, false);
        clip.SetData(d, 0);
        return clip;
    }

    void BuildSound()
    {
        engine = gameObject.AddComponent<AudioSource>();
        engine.clip = Tone("engine", 1f, 50, 101, 149);
        engine.loop = true; engine.volume = 0.2f; engine.Play();
        horn = gameObject.AddComponent<AudioSource>();
        horn.clip = Tone("horn", 1.5f, 311, 370);
    }

    void Update()
    {
        float accel = (gas ? 0.8f : 0f) - (brake ? 1.2f : 0f) - (speed > 0 ? 0.05f : 0f);
        speed = Mathf.Clamp(speed + accel * Time.deltaTime, 0f, 36f);   // ~130 km/h
        pos = Mathf.Min(pos + speed * Time.deltaTime, Route);
        if (pos >= Route) speed = 0;
        engine.pitch = 0.8f + speed / 30f;

        UpdateTrack();
        for (int i = 0; i < Coaches; i++)
        {
            float z = i == 0 ? pos - 3.5f : pos - 26.4f - (i - 1) * 23.9f;
            cars[i].SetPositionAndRotation(P(z, G), R(z));
        }
        var at = P(pos, 0);
        ground.position = new Vector3(Mathf.Floor(at.x / 40f) * 40f, 0, Mathf.Floor(at.z / 40f) * 40f);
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
                float far = t.name == "grass" ? 160 : t.name == "bush" || t.name == "rock" ? 300 :
                            t.name == "tree" || t.name == "palm" ? 600 : 900;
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
        if (view == 1)
        {
            cam.position = P(pos + 7.6f, G + 3.1f);
            cam.rotation = R(pos + 7.6f) * Quaternion.Euler(3, 0, 0); // look slightly down at the rails
        }
        else if (view == 2)
        {
            cam.position = cars[1].TransformPoint(new Vector3(0.5f, 3.1f, -7.5f));
            cam.rotation = cars[1].rotation;
        }
        else
        {
            cam.position = Off(pos - 30, 13, G + 9);
            cam.LookAt(P(pos - 8, G + 2));
        }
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
        GUI.Label(new Rect(180, 80, 800, 50), pos >= Route ? "Kanyakumari aa gaya!" :
            "Kanyakumari: " + ((Route - pos) / 1000f).ToString("0.0") + " km");
        if (GUI.Button(new Rect(w - 260, 30, 230, 90), "CAMERA")) view = (view + 1) % 3;
        if (GUI.Button(new Rect(w - 260, 140, 230, 90), "HORN")) horn.Play();
        bool b = GUI.RepeatButton(new Rect(40, 560, 260, 130), "BRAKE");
        bool g = GUI.RepeatButton(new Rect(w - 300, 560, 260, 130), "SPEED +");
        if (Event.current.type == EventType.Repaint) { brake = b; gas = g; }
    }
}
