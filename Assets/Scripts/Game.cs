using System.Collections.Generic;
using UnityEngine;

// Ongole -> Kanyakumari, about 1000 km. The last 17.5 km follow the OpenStreetMap line; the rest of the line,
// the station distances and the scenery are illustrative.
public class Game : MonoBehaviour
{
    const float G = 0.5f, Gap = 10f;
    // width tuning: track and loco slightly wider (close to Indian broad gauge), over-wide coach slimmer
    const float RailWide = 1.15f, BedWide = 1.2f, LocoWide = 1.15f, CoachWide = 0.8f;
    static Vector2[] line;
    static float Route;
    // real bridge positions (metres from start, length) taken from the map data
    static readonly float[,] Bridges = { {990340,43}, {991150,77}, {995455,13}, {996260,11}, {996495,13}, {997565,12}, {997920,12}, {998220,15} };
    const int Coaches = 8;
    const float TrackGap = 5.5f;   // second line runs this far to the right
    const float MinPos = 20f;      // how far back the train can reverse
    const float ChunkLen = 400f;
    int dir = 1, warp = 1;         // 1 forward / -1 backward, and time speed-up
    // camera controlled by dragging the screen
    float orbitYaw = 149f, orbitTilt = 24f, orbitDist = 26.5f, lookX, lookY;
    float odometer, lastClack;
    bool arrived;
    AudioSource rolling, squeal, voice;
    AudioClip clack, farHorn;
    AudioSource passing;
    class Walker { public Transform t; public float s, x, phase, pace; }
    readonly List<Walker> walkers = new List<Walker>();
    readonly List<GameObject> crowds = new List<GameObject>();
    readonly List<float> crowdAt = new List<float>();
    double pos = 200; // metres from the start; double keeps a 1000 km line smooth
    float speed;
    bool welcomed;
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
    List<ModelPart> locoModel, lhbModel;
    Transform locoBody, cab, throttle, brakeLever, gearLever;
    readonly Transform[] needles = new Transform[3];
    Transform[] other; // the oncoming train on the second line
    double otherAt;
    int otherWay;
    float otherWait = 40f;
    bool otherHeard;
    int hornFor = -1;
    Transform ground;
    readonly List<Transform> scenery = new List<Transform>();
    readonly Dictionary<int, Transform> chunks = new Dictionary<int, Transform>();
    Transform holder; // new objects go under this chunk while it is being built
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
    static Vector3 P(double s, float y)
    {
        int i = Mathf.Clamp((int)(s / Gap), 0, line.Length - 2);
        var v = Vector2.LerpUnclamped(line[i], line[i + 1], (float)(s / Gap - i));
        return new Vector3(v.x, y, v.y);
    }
    static Quaternion R(double s) { return Quaternion.LookRotation(P(s + 5, 0) - P(s - 5, 0)); }
    // point "off" metres to the right (negative = left) of the track
    static Vector3 Off(double s, float off, float y) { return P(s, y) + R(s) * Vector3.right * off; }

    static bool NearBridge(float s, float margin)
    {
        for (int i = 0; i < Bridges.GetLength(0); i++)
            if (Mathf.Abs(s - Bridges[i, 0]) < Bridges[i, 1] / 2 + margin) return true;
        return false;
    }

    // true if a point is clear of the line around distance s (stops objects landing on curves)
    static bool Clear(Vector3 p, float d, float s)
    {
        var q = new Vector2(p.x, p.z);
        int mid = (int)(s / Gap);
        int from = Mathf.Max(0, mid - 120), to = Mathf.Min(line.Length - 1, mid + 120);
        for (int i = from; i <= to; i++)
            if ((line[i] - q).sqrMagnitude < d * d) return false;
        return true;
    }

    // metres before the end of the line (illustrative, except near Kanyakumari)
    static readonly float[] FromEnd = { 999850, 920000, 745000, 690000, 585000, 530000, 405000,
                                        310000, 245000, 200000, 90000, 49850, 30380, 17380, 110 };
    static readonly string[] StopNames = { "ONGOLE", "NELLORE", "CHENNAI EGMORE", "CHENGALPATTU", "VILLUPURAM",
        "VRIDDHACHALAM", "TIRUCHCHIRAPPALLI", "DINDIGUL", "MADURAI", "VIRUDHUNAGAR", "TIRUNELVELI",
        "VALLIYUR", "ARALVAYMOZHI", "NAGERCOIL JN", "KANYAKUMARI" };
    static readonly string[] StopBoards = { "ongole", "nellore", "egmore", "chengalpattu", "villupuram",
        "vriddhachalam", "trichy", "dindigul", "madurai", "virudhunagar", "tirunelveli",
        "valliyur", "aral", "ncj", "cape" };
    static float[] stopList;
    static float StationC; // Nagercoil Jn

    static float[] Stops()
    {
        if (stopList == null)
        {
            stopList = new float[FromEnd.Length];
            for (int i = 0; i < FromEnd.Length; i++) stopList[i] = Route - FromEnd[i];
            StationC = stopList[FromEnd.Length - 2];
        }
        return stopList;
    }

    static bool NearStation(float s)
    {
        foreach (float st in Stops())
            if (Mathf.Abs(s - st) < 170) return true;
        return false;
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
        t.SetParent(holder != null ? holder : transform, false);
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
        BuildBridge();
        stationRoots = new GameObject[Stops().Length];
        UpdateStations();
        BuildTrain();
        BuildSound();
        foreach (Transform t in transform)
            if (t.name == "span") scenery.Add(t);
        this.sky = Node("sky", Vector3.zero, Quaternion.identity);
        UpdateChunks(true);
        MakeSkins();
    }

    // scenery exists only around the train: build chunks ahead and behind, remove far ones
    void UpdateChunks(bool all)
    {
        int here = (int)System.Math.Floor(pos / ChunkLen);
        var gone = new List<int>();
        foreach (var c in chunks)
            if (Mathf.Abs(c.Key - here) > 3) gone.Add(c.Key);
        foreach (int k in gone)
        {
            Destroy(chunks[k].gameObject);
            chunks.Remove(k);
        }
        bool changed = gone.Count > 0;
        for (int d = 0; d <= 3; d++)
            foreach (int k in new[] { here + d, here - d })
            {
                if (chunks.ContainsKey(k)) continue;
                var root = new GameObject("chunk").transform;
                root.SetParent(transform, false);
                chunks[k] = root;
                holder = root;
                BuildChunk(k);
                holder = null;
                changed = true;
                if (!all) { shownAt = -1; return; } // one chunk per frame
            }
        if (changed) shownAt = -1;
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
        int first = (int)System.Math.Floor(pos / Tile) - 7;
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
                        v[line2 * count + i] = Off(n * (double)Tile + src.v[i].z, src.v[i].x * wide + line2 * TrackGap, G + src.v[i].y);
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

    void BuildChunk(int k)
    {
        var rnd = new System.Random(7000 + k);
        float a = k * ChunkLen, b = a + ChunkLen;
        // a temple beside the line every few kilometres
        float tmz = a + 200;
        bool temple = ((k % 25) + 25) % 25 == 2 && !NearStation(tmz) && !NearBridge(tmz, 80);
        int templeSide = rnd.Next(2) == 0 ? -1 : 1;
        if (temple)
        {
            var tp = Off(tmz, Beside(templeSide, 68), G);
            if (Clear(tp, 45, tmz)) Spawn("temple", "temple", tp, R(tmz).eulerAngles.y + 90, 1.2f);
        }
        // trees
        for (float z = a; z < b; z += 14)
        {
            if (NearBridge(z, 12)) continue;
            foreach (int side in new[] { -1, 1 })
            {
                float d = (NearStation(z) ? 25 : 9) + (float)rnd.NextDouble() * 35;
                if (temple && side == templeSide && Mathf.Abs(z - tmz) < 30) d = 9 + d % 20;
                var p = Off(z + (float)rnd.NextDouble() * 10, Beside(side, d), G);
                if (!Clear(p, 7, z)) continue;
                // more palms towards the coast
                if (rnd.Next(z > Route - 20000 ? 3 : 7) == 0) Palm(p, rnd); else Tree(p, Rand(rnd, 0.75f, 1.3f), rnd);
            }
        }
        // bushes beside the line
        for (float z = a; z < b; z += 6)
        {
            if (NearBridge(z, 8) || NearStation(z)) continue;
            var bp = Off(z, Beside(rnd.Next(2) == 0 ? -1 : 1, 5 + rnd.Next(5)), G);
            if (!Clear(bp, 4, z)) continue;
            Spawn("bush", "bush" + rnd.Next(1, 3), bp, rnd.Next(360), Rand(rnd, 0.7f, 1.4f));
        }
        // grass and a few rocks close to the line
        for (float z = a; z < b; z += 2.2f)
        {
            if (NearBridge(z, 8) || NearStation(z)) continue;
            var gp = Off(z, Beside(rnd.Next(2) == 0 ? -1 : 1, Rand(rnd, 3.8f, 9f)), G);
            if (!Clear(gp, 3, z)) continue;
            if (rnd.Next(16) == 0) Spawn("rock", "rock" + rnd.Next(1, 3), gp, rnd.Next(360), Rand(rnd, 0.5f, 1.2f));
            else Card("grass", "grasscard", gp, rnd.Next(360), Rand(rnd, 1.4f, 2.4f), Rand(rnd, 0.45f, 0.85f), 2)
                .GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        // small wooded mounds in the fields
        float mz = a + 200;
        if (!temple && !NearBridge(mz, 60) && !NearStation(mz))
        {
            var gp = Off(mz, Beside(rnd.Next(2) == 0 ? -1 : 1, Rand(rnd, 55f, 100f)), G - 0.8f);
            float size = Rand(rnd, 0.8f, 1.2f);
            if (Clear(gp, 35, mz)) Card("grove", "grove", gp, 0, 30 * size, 19 * size, 1);
        }
        // village cottages
        float hz = a + 60;
        if (!NearBridge(hz, 80) && !NearStation(hz) && !NearStation(hz + 70))
        {
            int side = rnd.Next(2) == 0 ? -1 : 1;
            for (int i = 0; i < 4; i++)
            {
                float z = hz + i * 20;
                var hp = Off(z, Beside(side, 28 + rnd.Next(14)), G);
                if (Clear(hp, 15, z))
                    Spawn("house", "cottage", hp, R(z).eulerAngles.y + 90 * side + Rand(rnd, -20, 20), Rand(rnd, 0.9f, 1.15f));
            }
        }
        // wind mills (near Kanyakumari)
        if (a > Route - 16000 && k % 2 == 0)
        {
            var mp = Off(a, (rnd.Next(2) == 0 ? -1 : 1) * (90 + rnd.Next(80)), G);
            if (Clear(mp, 40, a))
            {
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
        }
        // red soil fields
        float fz = a + 300;
        if (!temple && !NearBridge(fz, 120) && k % 2 != 0)
        {
            var fp = Off(fz, (rnd.Next(2) == 0 ? -1 : 1) * 110, G);
            if (Clear(fp, 80, fz)) Paint(Box(holder, fp, new Vector3(90, 0.06f, 120), Soil), soilMat);
        }
        // hills: shapes come from a terrain model, reduced to a few thousand triangles
        float tz = a + 130;
        foreach (int side in new[] { -1, 1 })
        {
            var at = Off(tz, side * (330 + rnd.Next(100)), 0);
            if (!Clear(at, 200, tz)) continue;
            float turn = R(tz).eulerAngles.y + 90 * side; // long side runs along the line
            var hill = Spawn("hill", "mountain" + rnd.Next(1, 4), at, turn, 1);
            hill.localScale = new Vector3(Rand(rnd, 170, 220), Rand(rnd, 60, 150), Rand(rnd, 260, 330));
        }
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
    Prop Model(string model)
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
        return prop;
    }

    Transform Spawn(string kind, string model, Vector3 p, float angle, float scale)
    {
        var prop = Model(model);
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
    List<Prop> people;
    void Crowd(float z)
    {
        // people: "Ultimate Modular Men / Women" by Quaternius (CC0), arms lowered
        if (people == null)
        {
            people = new List<Prop>();
            for (int i = 1; i <= 9; i++) people.Add(Model("person" + i));
        }
        var rnd = new System.Random((int)z);
        var group = new GameObject("crowd");
        group.transform.SetParent(holder != null ? holder : transform, false);
        crowds.Add(group);
        crowdAt.Add(z);
        for (int i = 0; i < 56; i++)
        {
            float s = z + Rand(rnd, -95f, 95f);
            float x = rnd.Next(3) == 0 ? Rand(rnd, -11f, -8.6f) : Rand(rnd, -6.4f, -3.2f); // keep clear of the pillars
            if (i % 2 == 1) x = Mirror(1, x);
            var prop = people[rnd.Next(people.Count)];
            var t = new GameObject("person", typeof(MeshFilter), typeof(MeshRenderer)).transform;
            t.SetParent(group.transform, false);
            t.SetPositionAndRotation(Off(s, x, G + 1.1f), R(s) * Quaternion.Euler(0, rnd.Next(360), 0));
            t.localScale = Vector3.one * Rand(rnd, 0.9f, 1.05f);
            t.GetComponent<MeshFilter>().sharedMesh = prop.mesh;
            t.GetComponent<MeshRenderer>().sharedMaterials = prop.mats;
            t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (i % 4 < 2 && i % 8 < 4) walkers.Add(new Walker { t = t, s = s, x = x, phase = Rand(rnd, 0, 6f), pace = Rand(rnd, 0.1f, 0.18f) });
        }
    }

    // Platform model: "railway platform india style" (CGTrader), own track removed and colours added
    List<ModelPart> platform;

    // same place on the other side: the two lines are centred on TrackGap / 2
    static float Mirror(int hand, float x) { return hand < 0 ? x : TrackGap - x; }

    GameObject[] stationRoots;

    // stations are made when the train first gets close, and hidden when far away
    void UpdateStations()
    {
        var stops = Stops();
        for (int i = 0; i < stops.Length; i++)
        {
            bool near = System.Math.Abs(pos - stops[i]) < 1500;
            if (near && stationRoots[i] == null)
            {
                stationRoots[i] = new GameObject("stationArea");
                stationRoots[i].transform.SetParent(transform, false);
                holder = stationRoots[i].transform;
                Station(stops[i], StopBoards[i]);
                holder = null;
            }
            if (stationRoots[i] != null) stationRoots[i].SetActive(near);
        }
    }

    void Station(float z, string board)
    {
        if (platform == null) platform = LoadModel("station");
        const float Module = 34.44f, Side = -7.44f; // platform edge ends up 2.35 m left of the track
        string picture = "board_" + board;
        foreach (int hand in new[] { -1, 1 }) // -1 = left of the train, 1 = right
        {
            var flip = Quaternion.Euler(0, hand < 0 ? 0 : 180, 0);
            for (int m = 0; m < 6; m++)
            {
                float at = z + (m - 2.5f) * Module;
                var piece = Node("platform", Off(at, Mirror(hand, Side), G), R(at) * flip);
                Place(piece, platform, 0, 1);
                foreach (Transform part in piece) part.localPosition = new Vector3(0, 0, -2.09f); // centre the model
                Box(piece, new Vector3(4.94f, 1.12f, 0), new Vector3(0.3f, 0.05f, Module), Yellow);
            }
            // station building behind the platform
            var t = Node("station", P(z, G), R(z));
            Box(t, new Vector3(Mirror(hand, -16), 3, 0), new Vector3(6, 6, 50), Cream);
            Box(t, new Vector3(Mirror(hand, -16), 6.2f, 0), new Vector3(7, 0.5f, 52), C(190, 90, 50));
            for (float k = -20; k <= 20; k += 5)
                Box(t, new Vector3(Mirror(hand, -12.95f), 2.2f, k), new Vector3(0.1f, 2.4f, 1.8f), Dark);
            // name boards: along the platform facing the line, and at both ends facing the train
            foreach (float k in new[] { -70f, 0f, 70f })
            {
                var b = Node("nameboard", Off(z + k, Mirror(hand, -5.6f), G), R(z + k));
                Board(b, picture, new Vector3(0, 3.5f, 0), 90 * hand, 4f);
                foreach (int d in new[] { -1, 1 })
                    Box(b, new Vector3(0, 1.8f, d * 1.7f), new Vector3(0.12f, 1.5f, 0.12f), Dark);
            }
            foreach (float k in new[] { -108f, 108f })
            {
                var b = Node("nameboard", Off(z + k, Mirror(hand, -5f), G), R(z + k));
                Board(b, picture, new Vector3(0, 3.2f, 0), 0, 4.6f);
                Box(b, new Vector3(0, 1.1f, 0), new Vector3(0.18f, 2.2f, 0.18f), Dark);
            }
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
        locoModel = loco;
        lhbModel = lhb;
        for (int i = 0; i < Coaches; i++)
        {
            var t = Node("car", Vector3.zero, Quaternion.identity);
            if (i == 0) Place(t, loco, 0.3f, LocoWide);
            else Place(t, lhb, 1.53f, 1); // wheels sit on the rail
            cars[i] = t;
        }
        locoBody = new GameObject("body").transform;
        locoBody.SetParent(cars[0], false);
        for (int i = cars[0].childCount - 1; i >= 0; i--)
            if (cars[0].GetChild(i) != locoBody) cars[0].GetChild(i).SetParent(locoBody, false);
        BuildCab();
        // the LHB model has no interior, so the inside view swaps in the older coach
        outsideShell = new GameObject("outside").transform;
        outsideShell.SetParent(cars[1], false);
        for (int i = cars[1].childCount - 1; i >= 0; i--)
            if (cars[1].GetChild(i) != outsideShell) cars[1].GetChild(i).SetParent(outsideShell, false);
        inside = new GameObject("inside").transform;
        inside.SetParent(cars[1], false);
        // seats: "trains compartments" by ROY, CC BY (recoloured, rails and bogies removed)
        Place(inside, LoadModel("cabin"), 2.57f, 1);
        var wine = C(112, 30, 44);
        var cream = C(246, 232, 190);
        var sand = C(226, 200, 140);
        Box(inside, new Vector3(0, 1.47f, 0), new Vector3(3.3f, 0.06f, 23), wine);   // floor
        Box(inside, new Vector3(0, 4.71f, 0), new Vector3(3.3f, 0.06f, 23), cream);  // ceiling
        foreach (float x in new[] { -1.64f, 1.64f })
        {
            Box(inside, new Vector3(x, 4.29f, 0), new Vector3(0.06f, 0.8f, 23), sand); // above the windows
            Box(inside, new Vector3(x, 1.77f, 0), new Vector3(0.06f, 0.6f, 23), sand); // below the windows
        }
        foreach (float x in new[] { -0.6f, 0.6f }) // ceiling light strips
            Box(inside, new Vector3(x, 4.66f, 0), new Vector3(0.15f, 0.04f, 22), Color.white);
        foreach (var part in inside.GetComponentsInChildren<Renderer>())
            part.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; // keeps the coach bright
        inside.gameObject.SetActive(false);
        coachLight = new GameObject("coachLights");
        coachLight.transform.SetParent(cars[1], false);
        foreach (float z in new[] { -7f, 0f, 7f })
        {
            var l = new GameObject("lamp").AddComponent<Light>();
            l.transform.SetParent(coachLight.transform, false);
            l.transform.localPosition = new Vector3(0, 3.9f, z);
            l.range = 12;
            l.intensity = 0.9f;
            l.color = new Color(1f, 0.85f, 0.55f);
        }
        coachLight.SetActive(false);
    }

    // a pivot with no picture of its own, for levers and needles
    Transform Pivot(Transform parent, Vector3 p)
    {
        var t = new GameObject("pivot").transform;
        t.SetParent(parent, false);
        t.localPosition = p;
        return t;
    }

    // a lever: rod with a coloured knob, turning about its foot
    Transform Lever(Transform panel, float x, float z, Color knob)
    {
        Box(panel, new Vector3(x, 0.04f, z), new Vector3(0.14f, 0.02f, 0.2f), Dark);
        var t = Pivot(panel, new Vector3(x, 0.04f, z));
        Box(t, new Vector3(0, 0.1f, 0), new Vector3(0.028f, 0.2f, 0.028f), Grey);
        Box(t, new Vector3(0, 0.21f, 0), new Vector3(0.085f, 0.085f, 0.085f), knob, PrimitiveType.Sphere);
        return t;
    }

    // the driver's room, made from simple shapes; (0,0,0) is a standing driver's eye between the two seats
    void BuildCab()
    {
        cab = new GameObject("cab").transform;
        cab.SetParent(transform, false);
        var wall = C(226, 204, 150);
        var trim = C(190, 145, 45);
        var desk = C(52, 60, 84);
        var blue = C(30, 62, 138);
        var floor = C(86, 40, 40);

        Box(cab, new Vector3(0, -1.72f, 0), new Vector3(3.2f, 0.06f, 3.8f), floor);
        Box(cab, new Vector3(0, 1.24f, -0.1f), new Vector3(3.2f, 0.08f, 3.8f), C(246, 232, 190));
        // front: lower panel and the window frame (nothing across the middle, so the track stays visible)
        Box(cab, new Vector3(0, -1.2f, 1.78f), new Vector3(3.2f, 1.1f, 0.08f), desk);
        Box(cab, new Vector3(0, -0.63f, 1.76f), new Vector3(3.2f, 0.07f, 0.12f), trim);
        Box(cab, new Vector3(0, 1.0f, 1.76f), new Vector3(3.2f, 0.42f, 0.1f), wall);
        Box(cab, new Vector3(0, 0.79f, 1.74f), new Vector3(3.2f, 0.05f, 0.12f), trim);
        foreach (float x in new[] { -1.46f, 1.46f })
            Box(cab, new Vector3(x, 0.08f, 1.76f), new Vector3(0.14f, 1.45f, 0.12f), trim);
        foreach (float x in new[] { -0.75f, 0.75f }) // wipers
        {
            var w = Box(cab, new Vector3(x, 0.58f, 1.72f), new Vector3(0.025f, 0.45f, 0.02f), Dark);
            w.localRotation = Quaternion.Euler(0, 0, x * 60);
        }
        // side walls with open windows
        foreach (float x in new[] { -1.6f, 1.6f })
        {
            Box(cab, new Vector3(x, -1.08f, -0.1f), new Vector3(0.08f, 1.25f, 3.8f), wall);
            Box(cab, new Vector3(x, 1.0f, -0.1f), new Vector3(0.08f, 0.42f, 3.8f), wall);
            Box(cab, new Vector3(x, -0.43f, -0.1f), new Vector3(0.14f, 0.06f, 3.8f), trim);
            Box(cab, new Vector3(x, 0.77f, -0.1f), new Vector3(0.12f, 0.05f, 3.8f), trim);
            foreach (float z in new[] { -1.9f, -0.5f, 0.8f, 1.74f })
                Box(cab, new Vector3(x, 0.17f, z), new Vector3(0.09f, 1.2f, 0.1f), trim);
        }
        // back wall with a door
        Box(cab, new Vector3(0, -0.24f, -1.95f), new Vector3(3.2f, 2.95f, 0.08f), wall);
        Box(cab, new Vector3(0, -0.62f, -1.9f), new Vector3(0.9f, 2.15f, 0.04f), blue);
        Box(cab, new Vector3(0, 0.05f, -1.87f), new Vector3(0.5f, 0.55f, 0.03f), C(150, 200, 235));
        Box(cab, new Vector3(0.32f, -0.65f, -1.86f), new Vector3(0.06f, 0.18f, 0.05f), Yellow);
        // driver and assistant seats
        foreach (float x in new[] { -0.82f, 0.82f })
        {
            Box(cab, new Vector3(x, -1.52f, 0.3f), new Vector3(0.14f, 0.34f, 0.14f), Steel, PrimitiveType.Cylinder);
            Box(cab, new Vector3(x, -1.14f, 0.3f), new Vector3(0.58f, 0.14f, 0.55f), blue);
            Box(cab, new Vector3(x, -0.68f, 0.03f), new Vector3(0.55f, 0.82f, 0.13f), blue);
            Box(cab, new Vector3(x, -0.18f, 0.03f), new Vector3(0.34f, 0.2f, 0.12f), blue);
            Box(cab, new Vector3(x, -0.4f, 0.1f), new Vector3(0.5f, 0.06f, 0.02f), Yellow);
            foreach (float side in new[] { -0.31f, 0.31f })
                Box(cab, new Vector3(x + side, -0.94f, 0.25f), new Vector3(0.07f, 0.07f, 0.42f), Dark);
        }
        // sloping control desk
        var panel = Pivot(cab, new Vector3(0, -0.74f, 1.42f));
        panel.localRotation = Quaternion.Euler(-24, 0, 0);
        Box(panel, Vector3.zero, new Vector3(2.5f, 0.06f, 0.62f), desk);
        Box(panel, new Vector3(0, 0, -0.32f), new Vector3(2.54f, 0.08f, 0.04f), trim);
        // three dials with moving needles: speed, brake, power
        for (int i = 0; i < 3; i++)
        {
            float x = -0.3f + i * 0.3f;
            Box(panel, new Vector3(x, 0.035f, 0.12f), new Vector3(0.27f, 0.008f, 0.27f), Gold, PrimitiveType.Cylinder);
            Box(panel, new Vector3(x, 0.045f, 0.12f), new Vector3(0.235f, 0.008f, 0.235f), C(245, 245, 235), PrimitiveType.Cylinder);
            for (int m = 0; m <= 8; m++)
            {
                var turn = Quaternion.Euler(0, -120 + m * 30, 0);
                Box(panel, new Vector3(x, 0.055f, 0.12f) + turn * new Vector3(0, 0, 0.095f), new Vector3(0.008f, 0.004f, 0.022f), Dark).localRotation = turn;
            }
            needles[i] = Pivot(panel, new Vector3(x, 0.062f, 0.12f));
            Box(needles[i], new Vector3(0, 0, 0.045f), new Vector3(0.012f, 0.006f, 0.1f), Red);
            Box(panel, new Vector3(x, 0.066f, 0.12f), new Vector3(0.03f, 0.006f, 0.03f), Dark, PrimitiveType.Cylinder);
        }
        // rows of coloured push buttons and switches
        var colours = new[] { C(220, 30, 40), C(40, 190, 70), C(250, 200, 20), C(40, 120, 230), C(245, 120, 20), C(170, 70, 220) };
        for (int i = 0; i < 12; i++)
        {
            float x = -0.46f + i * 0.084f;
            Box(panel, new Vector3(x, 0.045f, -0.12f), new Vector3(0.06f, 0.018f, 0.06f), colours[i % 6], PrimitiveType.Cylinder);
            Box(panel, new Vector3(x, 0.055f, -0.23f), new Vector3(0.022f, 0.05f, 0.022f), Grey);
        }
        // two display screens
        foreach (float x in new[] { -0.95f, 0.95f })
        {
            Box(panel, new Vector3(x, 0.035f, 0.12f), new Vector3(0.42f, 0.015f, 0.27f), Dark);
            for (int i = 0; i < 5; i++)
                Box(panel, new Vector3(x - 0.14f + i * 0.07f, 0.047f, 0.05f + (i % 3) * 0.025f), new Vector3(0.04f, 0.004f, 0.07f + (i % 3) * 0.05f), colours[(i + 1) % 6]);
        }
        brakeLever = Lever(panel, -0.68f, -0.05f, C(220, 30, 40));
        throttle = Lever(panel, 0.68f, -0.05f, C(40, 190, 70));
        gearLever = Lever(panel, 0.52f, -0.08f, Gold); // forward / reverse gear

        foreach (var part in cab.GetComponentsInChildren<Renderer>())
            part.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        cab.gameObject.SetActive(false);
    }

    void UpdateCab()
    {
        float kmh = speed * 3.6f, k = Time.deltaTime * 8;
        needles[0].localRotation = Quaternion.Euler(0, -120 + kmh / 300f * 240, 0);
        needles[1].localRotation = Quaternion.Euler(0, brake ? 60 : -100, 0);
        needles[2].localRotation = Quaternion.Euler(0, gas ? 80 + Mathf.Sin(Time.time * 9) * 4 : -110, 0);
        throttle.localRotation = Quaternion.Slerp(throttle.localRotation, Quaternion.Euler(gas ? 40 : -30, 0, 0), k);
        brakeLever.localRotation = Quaternion.Slerp(brakeLever.localRotation, Quaternion.Euler(brake ? -40 : 30, 0, 0), k);
        gearLever.localRotation = Quaternion.Slerp(gearLever.localRotation, Quaternion.Euler(dir * 28, 0, 0), k);
    }

    // now and then another train comes the other way on the second line
    void UpdateOther(float step)
    {
        if (other == null)
        {
            if (speed < 2) return;
            otherWait -= Time.deltaTime;
            double at = pos + dir * 750.0;
            if (otherWait > 0 || at < 300 || at > Route - 300) return;
            other = new Transform[6];
            for (int i = 0; i < other.Length; i++)
            {
                other[i] = Node("othercar", Vector3.zero, Quaternion.identity);
                if (i == 0) Place(other[i], locoModel, 0.3f, LocoWide);
                else Place(other[i], lhbModel, 1.53f, 1);
            }
            otherAt = at;
            otherWay = -dir;
            otherHeard = false;
            voice.PlayOneShot(farHorn, 0.7f);
        }
        otherAt += otherWay * 28.0 * warp * Time.deltaTime;
        for (int i = 0; i < other.Length; i++)
        {
            double z = otherAt - otherWay * (i == 0 ? 0 : 22.9 + (i - 1) * 23.9);
            other[i].SetPositionAndRotation(Off(z, TrackGap, G), R(z) * Quaternion.Euler(0, otherWay > 0 ? 0 : 180, 0));
        }
        double gap = (otherAt - pos) * -otherWay; // positive while it is still coming
        if (!otherHeard && gap < 150)
        {
            otherHeard = true;
            passing.Play();
        }
        if (gap < -500 || gap > 1200) RemoveOther();
    }

    void RemoveOther()
    {
        if (other == null) return;
        foreach (var t in other) Destroy(t.gameObject);
        other = null;
        otherWait = Random.Range(60f, 140f);
    }

    // jump to just before the next station, for long runs
    void Skip(int next)
    {
        pos = System.Math.Max(MinPos, System.Math.Min(Stops()[next] - dir * 700.0, Route));
        RemoveOther();
        UpdateStations();
        UpdateChunks(true);
        shownAt = -1;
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
        rolling = Sound("run", true, 0f);
        passing = Sound("passby", false, 0.9f);
        farHorn = Resources.Load<AudioClip>("farhorn");
        squeal = Sound("squeal", true, 0f);
        horn = Sound("horn", false, 0.9f);
        voice = Sound(null, false, 1f);
        clack = Resources.Load<AudioClip>("clack");
    }

    void Update()
    {
        // SPEED + always pulls in the chosen direction; top speed 300 km/h
        float accel = (gas ? 3.2f : 0f) - (brake ? 5f : 0f);
        speed = Mathf.Clamp(speed + accel * Time.deltaTime, 0f, 83.4f);
        float step = speed * warp * Time.deltaTime;
        pos = System.Math.Max(MinPos, System.Math.Min(pos + dir * (double)step, Route));
        if ((dir > 0 && pos >= Route) || (dir < 0 && pos <= MinPos)) speed = 0;

        engine.pitch = 0.8f + speed / 70f;
        rolling.volume = Mathf.Clamp01(speed / 30f) * 0.8f;
        rolling.pitch = 0.85f + speed / 250f;
        squeal.volume = brake && speed > 1 && speed < 14 ? 0.12f : 0f;
        odometer += step;
        if (odometer > 13 && Time.time - lastClack > 0.35f) // wheels crossing a rail joint
        {
            odometer = 0;
            lastClack = Time.time;
            voice.PlayOneShot(clack, 0.12f);
        }
        // station announcements
        if (!welcomed && pos > StationC - 220 && pos < StationC)
        {
            welcomed = true;
            voice.PlayOneShot(Resources.Load<AudioClip>("announce_ncj"));
        }
        if (pos < StationC - 600 || pos > StationC + 600) welcomed = false;
        if (!arrived && pos > Route - 220)
        {
            arrived = true;
            voice.PlayOneShot(Resources.Load<AudioClip>("announce_cape"));
        }
        if (pos < Route - 600) arrived = false;

        // a distant horn while coming up to a station
        var halts = Stops();
        for (int i = 0; i < halts.Length; i++)
        {
            double ahead = (halts[i] - pos) * dir;
            if (ahead > 500 && ahead < 900 && hornFor != i)
            {
                hornFor = i;
                voice.PlayOneShot(farHorn, 0.6f);
            }
        }
        UpdateStations();

        // people on the platforms
        for (int i = 0; i < crowds.Count; i++) crowds[i].SetActive(System.Math.Abs(pos - crowdAt[i]) < 350);
        foreach (var w in walkers)
        {
            if (!w.t.gameObject.activeInHierarchy) continue;
            float swing = Time.time * w.pace + w.phase;
            float s = w.s + Mathf.Sin(swing) * 7;
            w.t.position = Off(s, w.x, G + 1.1f + Mathf.Abs(Mathf.Sin(Time.time * 5 + w.phase)) * 0.04f);
            w.t.rotation = R(s) * Quaternion.Euler(0, Mathf.Cos(swing) > 0 ? 0 : 180, 0);
        }

        UpdateTrack();
        UpdateChunks(false);
        for (int i = 0; i < Coaches; i++)
        {
            double z = i == 0 ? pos - 3.5 : pos - 26.4 - (i - 1) * 23.9;
            cars[i].SetPositionAndRotation(P(z, G), R(z));
        }
        UpdateOther(step);
        UpdateCab();
        var at = P(pos, 0);
        ground.position = new Vector3(Mathf.Floor(at.x / 8f) * 8f, 0, Mathf.Floor(at.z / 8f) * 8f);
        sky.position = new Vector3(at.x, 0, at.z - 200);
        blades.RemoveAll(h => h == null);
        foreach (var h in blades) h.Rotate(0, 0, 40 * Time.deltaTime);

        // draw only nearby scenery, to keep phones smooth
        var here = P(pos, 0);
        if ((int)(pos / 50) != shownAt)
        {
            shownAt = (int)(pos / 50);
            foreach (var t in scenery) Show(t, here);
            foreach (var c in chunks.Values)
                foreach (Transform t in c) Show(t, here);
        }
    }

    void Show(Transform t, Vector3 here)
    {
        var d = t.position - here;
        // small things are drawn only close by
        float far = t.name == "grass" ? 120 : t.name == "bush" || t.name == "rock" ? 300 : t.name == "house" ? 500 : t.name == "temple" ? 800 :
                    t.name == "tree" || t.name == "palm" || t.name == "grove" ? 600 : 900;
        if (t.name == "grove") t.rotation = Quaternion.LookRotation(new Vector3(d.x, 0, d.z));
        t.gameObject.SetActive(d.x * d.x + d.z * d.z < far * far);
    }

    void LateUpdate()
    {
        var cam = Camera.main.transform;
        coachLight.SetActive(view == 2);
        inside.gameObject.SetActive(view == 2);
        outsideShell.gameObject.SetActive(view != 2);
        Camera.main.nearClipPlane = view == 0 ? 0.3f : 0.08f;
        Camera.main.fieldOfView = view == 1 ? 58 : 55;
        cab.gameObject.SetActive(view == 1);
        locoBody.gameObject.SetActive(view != 1); // the cab takes its place
        var look = Quaternion.Euler(lookY, lookX, 0); // dragging turns your head
        if (view == 1)
        {
            // when reversing, ride the rear end and look back
            double s = dir > 0 ? pos + 7.6 : pos - 26.4 - (Coaches - 2) * 23.9 - 12.5;
            var turn = R(s) * Quaternion.Euler(0, dir > 0 ? 0 : 180, 0);
            cab.SetPositionAndRotation(P(s, G + 3.1f), turn);
            cam.position = cab.TransformPoint(new Vector3(0, 0.15f, -0.75f));
            cam.rotation = turn * look * Quaternion.Euler(6, 0, 0);
        }
        else if (view == 2)
        {
            cam.position = cars[1].TransformPoint(new Vector3(0, 3.35f, -6f));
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

    // ---------- golden UI, all pictures are drawn in code ----------
    static readonly Color Gold = C(255, 204, 64), GoldDeep = C(150, 98, 16), Ink = C(18, 14, 28);
    GUIStyle panel, big, small, mid, camStyle, hornStyle, dirStyle, timeStyle, zoomStyle, brakeStyle, goStyle;
    Texture2D goldBar;

    // rounded box with a gold rim and a top-to-bottom colour fade
    static Texture2D Rounded(Color top, Color bottom, int radius)
    {
        const int n = 96;
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = Mathf.Max(radius - x - 0.5f, x + 0.5f - (n - radius), 0);
                float dy = Mathf.Max(radius - y - 0.5f, y + 0.5f - (n - radius), 0);
                float edge = dx > 0 && dy > 0 ? radius - Mathf.Sqrt(dx * dx + dy * dy)
                                              : Mathf.Min(x + 0.5f, n - x - 0.5f, Mathf.Min(y + 0.5f, n - y - 0.5f));
                float v = y / (n - 1f);
                var c = Color.Lerp(bottom, top, v);
                if (v > 0.55f) c = Color.Lerp(c, Color.white, 0.12f); // glossy upper half
                c.a = 0.95f;
                if (edge < 6) c = Color.Lerp(GoldDeep, Gold, v);
                c.a *= Mathf.Clamp01(edge);
                px[y * n + x] = c;
            }
        t.SetPixels(px);
        t.Apply();
        return t;
    }

    static GUIStyle Skin(Color top, Color bottom, int radius, int font)
    {
        var s = new GUIStyle { fontSize = font, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        s.border = new RectOffset(radius + 4, radius + 4, radius + 4, radius + 4);
        s.normal.background = Rounded(top, bottom, radius);
        s.active.background = Rounded(bottom, top, radius);
        s.normal.textColor = Color.white;
        s.active.textColor = Gold;
        return s;
    }

    static GUIStyle Text(int font, Color c, TextAnchor at)
    {
        var s = new GUIStyle { fontSize = font, fontStyle = FontStyle.Bold, alignment = at };
        s.normal.textColor = c;
        return s;
    }

    void MakeSkins()
    {
        camStyle = Skin(C(60, 170, 255), C(20, 70, 190), 30, 32);
        hornStyle = Skin(C(255, 165, 40), C(215, 80, 0), 30, 32);
        dirStyle = Skin(C(70, 220, 120), C(10, 125, 70), 30, 28);
        timeStyle = Skin(C(190, 100, 255), C(100, 35, 180), 30, 32);
        zoomStyle = Skin(C(60, 220, 215), C(0, 120, 135), 30, 44);
        brakeStyle = Skin(C(255, 80, 80), C(160, 10, 30), 36, 40);
        goStyle = Skin(C(140, 235, 60), C(30, 140, 20), 36, 40);
        panel = Skin(new Color(0.16f, 0.12f, 0.24f, 1), Ink, 24, 20);
        big = Text(60, Gold, TextAnchor.MiddleCenter);
        mid = Text(28, Color.white, TextAnchor.MiddleCenter);
        small = Text(22, Gold, TextAnchor.MiddleCenter);
        goldBar = new Texture2D(1, 32) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < 32; y++)
            goldBar.SetPixel(0, y, Color.Lerp(GoldDeep, C(255, 226, 130), Mathf.Sin(y / 31f * Mathf.PI)));
        goldBar.Apply();
    }

    void Fill(Rect r, Color c)
    {
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = Color.white;
    }

    void OnGUI()
    {
        if (goStyle == null) return;
        float k = Screen.height / 720f;
        GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1));
        float w = Screen.width / k;

        if (view == 2) // golden trim inside the coach
        {
            GUI.DrawTexture(new Rect(0, 0, w, 14), goldBar);
            GUI.DrawTexture(new Rect(0, 706, w, 14), goldBar);
            GUI.DrawTexture(new Rect(0, 0, 14, 720), goldBar);
            GUI.DrawTexture(new Rect(w - 14, 0, 14, 720), goldBar);
        }

        // next station ahead in the direction of travel
        var stops = Stops();
        int next = dir > 0 ? stops.Length - 1 : 0;
        if (dir > 0) { for (int i = stops.Length - 1; i >= 0; i--) if (stops[i] > pos + 30) next = i; }
        else { for (int i = 0; i < stops.Length; i++) if (stops[i] < pos - 30) next = i; }
        float left = (float)System.Math.Max(0, (stops[next] - pos) * dir);
        float done = (float)(pos / Route);

        GUI.Box(new Rect(24, 22, 420, 150), GUIContent.none, panel);
        GUI.DrawTexture(new Rect(36, 36, 122, 122), logo);
        GUI.Label(new Rect(166, 34, 266, 34), view == 2 ? "COACH B1" : "RAILWAYS", small);
        GUI.Label(new Rect(166, 66, 266, 66), Mathf.RoundToInt(speed * 3.6f).ToString(), big);
        GUI.Label(new Rect(166, 130, 266, 30), "km/h", small);

        float bw = Mathf.Max(300, w - 760); // station board in the middle
        var board = new Rect((w - bw) / 2 + 80, 22, bw, 118);
        GUI.Box(board, GUIContent.none, panel);
        GUI.Label(new Rect(board.x, board.y + 10, bw, 28), left < 30 ? "ARRIVED" : "NEXT STATION", small);
        GUI.Label(new Rect(board.x, board.y + 38, bw, 36), StopNames[next] + "  " + (left / 1000f).ToString("0.0") + " km", mid);
        // line map: a dot for every station and a white marker for the train
        var bar = new Rect(board.x + 30, board.y + 90, bw - 60, 6);
        Fill(bar, GoldDeep);
        Fill(new Rect(bar.x, bar.y, bar.width * done, bar.height), Gold);
        foreach (float st in stops) Fill(new Rect(bar.x + bar.width * st / Route - 5, bar.y - 4, 10, 14), Gold);
        Fill(new Rect(bar.x + bar.width * done - 5, bar.y - 9, 10, 24), Color.white);

        if (GUI.Button(new Rect(w - 250, 30, 220, 90), "CAMERA", camStyle))
        {
            view = (view + 1) % 3;
            lookX = lookY = 0;
            orbitYaw = 149; orbitTilt = 24; orbitDist = 26.5f;
        }
        if (GUI.Button(new Rect(w - 250, 136, 220, 90), "HORN", hornStyle)) horn.Play();
        // direction can be changed only when the train has stopped
        GUI.enabled = speed < 0.5f;
        if (GUI.Button(new Rect(w - 250, 242, 220, 90), dir > 0 ? "FORWARD >>" : "<< REVERSE", dirStyle)) dir = -dir;
        GUI.enabled = true;
        if (GUI.Button(new Rect(w - 250, 348, 220, 90), "TIME " + warp + "x", timeStyle)) warp = warp >= 8 ? 1 : warp * 2;
        if (left > 900 && GUI.Button(new Rect(w - 250, 454, 220, 90), "SKIP >>", camStyle)) Skip(next);
        if (view == 0)
        {
            if (GUI.Button(new Rect(30, 200, 100, 90), "+", zoomStyle)) orbitDist = Mathf.Max(10, orbitDist * 0.8f);
            if (GUI.Button(new Rect(30, 306, 100, 90), "-", zoomStyle)) orbitDist = Mathf.Min(90, orbitDist * 1.25f);
        }
        bool b = GUI.RepeatButton(new Rect(40, 560, 260, 130), "BRAKE", brakeStyle);
        bool g = GUI.RepeatButton(new Rect(w - 300, 560, 260, 130), "SPEED +", goStyle);
        if (Event.current.type == EventType.Repaint) { brake = b; gas = g; }
        if (firstError != null)
        {
            GUI.skin.label.fontSize = 22;
            GUI.color = Color.red;
            GUI.Label(new Rect(20, 420, w - 40, 130), firstError);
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
                lookX = Mathf.Clamp(lookX + d.x * 0.15f, -180, 180);
                lookY = Mathf.Clamp(lookY + d.y * 0.1f, -25, 40);
            }
        }
    }
}
