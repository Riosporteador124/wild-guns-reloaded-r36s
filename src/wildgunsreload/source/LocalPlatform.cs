using System;
using System.IO;
using UnityEngine;

public static class LocalPlatform
{
    private const int SaveLimit = 8 * 1024 * 1024;
    private static readonly int BloomLimit = ReadBloomLimit();
    private static readonly int BloomMode = ReadBloomMode();
    private static readonly int CapFps = ReadCapFps();
    private static bool showFps;
    private static int lastFrame = -1, rendered;
    private static float sampleStart;
    private static string fps = "FPS ...";

    // Cached joystick count for skipping disconnected P2-P4 polling
    private static int padCheckFrame = -999;
    private static int connectedPads = 1;

    // Precomputed zero-GC Unity Input axis & button name tables (eliminates 10x box + String.Format + Concat per frame)
    private static readonly string[] HorizAxes = new string[] { "P1 Horizontal", "P2 Horizontal", "P3 Horizontal", "P4 Horizontal" };
    private static readonly string[] VertAxes = new string[] { "P1 Vertical", "P2 Vertical", "P3 Vertical", "P4 Vertical" };
    private static readonly string[] StartBtns = new string[] { "P1 Start", "P2 Start", "P3 Start", "P4 Start" };
    private static readonly string[,] PadBtns = new string[,]
    {
        { "P1 RL", "P1 RU", "P1 RR", "P1 RD", "P1 L1", "P1 R1", "P1 L2", "P1 R2" },
        { "P2 RL", "P2 RU", "P2 RR", "P2 RD", "P2 L1", "P2 R1", "P2 L2", "P2 R2" },
        { "P3 RL", "P3 RU", "P3 RR", "P3 RD", "P3 L1", "P3 R1", "P3 L2", "P3 R2" },
        { "P4 RL", "P4 RU", "P4 RR", "P4 RD", "P4 L1", "P4 R1", "P4 L2", "P4 R2" }
    };

    // Cached shader property IDs for zero-hash Material property updates in SFCGSpriteRenderer
    private static readonly int PropDmg = Shader.PropertyToID("_Dmg");
    private static readonly int PropDmgPos = Shader.PropertyToID("_DmgPos");
    private static readonly int PropDying = Shader.PropertyToID("_Dying");
    private static readonly int PropShibire = Shader.PropertyToID("_Shibire");
    private static readonly int PropAtb = Shader.PropertyToID("_Atb");
    private static readonly int PropAtbBank = Shader.PropertyToID("_AtbBank");

    // Zero-GC fixed-size palette slice memoization cache (eliminates redundant fb6/fb7/fb8 FBO switches)
    private struct PalSlot
    {
        public int dstId;
        public int dstX, dstY, w;
        public int srcId;
        public int srcX, srcY;
        public int srcXB, srcYB;
        public int alpBits;
        public bool used;
    }
    private const int PalCacheSize = 64;
    private static readonly PalSlot[] palCache = new PalSlot[PalCacheSize];
    private static Texture2D blendStripTex;
    private static Color[] blendStripBuf;

    // ---- Steam & platform safety guards (zero P/Invoke crashes on boss kills / achievements / menus) ----
    public static bool SteamAvailable() { return false; }
    public static bool AlwaysTrue() { return true; }
    public static bool SetAchievement(string pchName) { return false; }
    public static bool ResetAllStats(bool bAchievementsToo) { return false; }
    public static void IgnoreSetResolution(int width, int height, bool fullscreen) { }

    public static void ApplyFullscreen(Camera camera, float width, float height)
    {
        if (width <= 0f || height <= 0f) return;
        // Keep the original projection and scale the whole scene to the panel.
        // This keeps the playfield, crosshair and HUD inside the view.
        Rect viewport = camera.rect;
        if (viewport.x != 0f || viewport.y != 0f || viewport.width != 1f || viewport.height != 1f)
            camera.rect = new Rect(0f, 0f, 1f, 1f);
        float aspect = width / height;
        if (Mathf.Abs(camera.aspect - aspect) > 0.0001f)
            camera.aspect = aspect;
    }

    public static void HideDisplayPreviewBars(Transform menu)
    {
        Transform canvas = menu.parent;
        if (canvas == null) return;
        // The PC Display menu has four black masks around its 16:9 preview.
        // Keep the separate dimming layer used behind the menu text.
        for (int i = 1; i <= 4; ++i)
        {
            Transform bar = canvas.Find("Border (" + i + ")");
            if (bar != null) bar.gameObject.SetActive(false);
        }
    }

    public static Resolution[] SafeResolutions()
    {
        Resolution[] list = Screen.resolutions;
        if (list != null)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i].width >= 640 && list[i].height >= 480)
                    return list;
            }
        }
        Resolution cur = new Resolution();
        cur.width = Screen.width >= 640 ? Screen.width : 640;
        cur.height = Screen.height >= 480 ? Screen.height : 480;
        cur.refreshRate = 60;
        return new Resolution[] { cur };
    }

    public static byte[] ReadScoreBoard(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            throw new FileNotFoundException("Scoreboard file not found", path);
        return File.ReadAllBytes(path);
    }

    public static string GameLanguage()
    {
        return Application.systemLanguage == SystemLanguage.Japanese ? "japanese" : "english";
    }

    private static int ReadBloomLimit()
    {
        int value;
        return int.TryParse(Environment.GetEnvironmentVariable("WILDGUNS_BLOOM_PASSES"), out value)
            ? Mathf.Clamp(value, 0, 10) : 1;
    }

    private static int ReadBloomMode()
    {
        string m = Environment.GetEnvironmentVariable("WILDGUNS_BLOOM_MODE");
        if (string.IsNullOrEmpty(m)) return 0; // default: off (crisp pixel art + eliminates 10 FBO passes)
        if (m == "off" || m == "0") return 0;
        if (m == "fast" || m == "1") return 1;
        return 2;
    }

    private static int ReadCapFps()
    {
        int value;
        if (int.TryParse(Environment.GetEnvironmentVariable("UA_FRAME_RATE"), out value) && value > 0)
            return value;
        return 60;
    }

    public static int BloomPasses(int original)
    {
        return BloomLimit == 0 ? original : Math.Min(original, BloomLimit);
    }

    public static bool HandleBloom(MonoBehaviour bloom, RenderTexture source, RenderTexture destination)
    {
        if (BloomMode == 0)
        {
            Graphics.Blit(source, destination);
            return true;
        }
        return false;
    }

    // Clamp simulation step delta so loading hitches never trigger multi-tick spirals of death
    public static float ClampedDeltaTime()
    {
        float dt = Time.deltaTime;
        return dt > 0.034f ? 0.034f : dt;
    }

    // ---- Zero-GC native D-Pad ("flechitas") + Left Stick input helpers ----
    private static float CombineDirection(float axisVal, bool negKey, bool posKey)
    {
        float k = 0f;
        if (negKey && !posKey) k = -1f;
        else if (posKey && !negKey) k = 1f;
        if (k != 0f) return k;
        return axisVal;
    }

    public static float GetMenuHorizontal()
    {
        float a = Input.GetAxisRaw("Horizontal");
        return CombineDirection(a, Input.GetKey(KeyCode.LeftArrow), Input.GetKey(KeyCode.RightArrow));
    }

    public static float GetMenuVertical()
    {
        float a = Input.GetAxisRaw("Vertical");
        return CombineDirection(a, Input.GetKey(KeyCode.DownArrow), Input.GetKey(KeyCode.UpArrow));
    }

    public static float GetPadHorizontal(int index)
    {
        if (index < 0 || index >= 4) return 0f;
        float a = Input.GetAxisRaw(HorizAxes[index]);
        if (index == 0)
            return CombineDirection(a, Input.GetKey(KeyCode.LeftArrow), Input.GetKey(KeyCode.RightArrow));
        return a;
    }

    public static float GetPadVertical(int index)
    {
        if (index < 0 || index >= 4) return 0f;
        float a = Input.GetAxisRaw(VertAxes[index]);
        if (index == 0)
            return CombineDirection(a, Input.GetKey(KeyCode.DownArrow), Input.GetKey(KeyCode.UpArrow));
        return a;
    }

    public static bool SkipUnusedPad(int index)
    {
        if (index <= 0) return false;
        int fc = Time.frameCount;
        if (fc - padCheckFrame >= 120)
        {
            padCheckFrame = fc;
            string[] names = Input.GetJoystickNames();
            int count = 0;
            if (names != null)
            {
                for (int i = 0; i < names.Length; i++)
                    if (!string.IsNullOrEmpty(names[i])) count++;
            }
            connectedPads = count > 1 ? count : 1;
        }
        return index >= connectedPads;
    }

    // Complete zero-GC Pad.Update replacement: D-Pad + Left Stick + user key mappings
    public static int PollPadBits(int index, bool conv,
                                  int keyJump, int keyShot, int keyBomb,
                                  KeyCode kcShot, KeyCode kcJump, KeyCode kcBomb)
    {
        if (index < 0 || index >= 4 || SkipUnusedPad(index)) return 0;
        int bits = 0;
        float hx = GetPadHorizontal(index);
        if (hx < -0.5f) bits |= 1;   // LL
        if (hx > 0.5f)  bits |= 2;   // LR
        float vy = GetPadVertical(index);
        if (vy < -0.5f) bits |= 8;   // LD
        if (vy > 0.5f)  bits |= 4;   // LU

        if (conv)
        {
            if ((uint)keyJump < 8u && Input.GetButton(PadBtns[index, keyJump])) bits |= 128; // RD (Jump)
            if ((uint)keyShot < 8u && Input.GetButton(PadBtns[index, keyShot])) bits |= 16;  // RL (Shot)
            if ((uint)keyBomb < 8u && Input.GetButton(PadBtns[index, keyBomb])) bits |= 64;  // RU (Bomb)
            if (index == 0)
            {
                if (Input.GetKey(kcShot)) bits |= 16;
                if (Input.GetKey(kcJump)) bits |= 128;
                if (Input.GetKey(kcBomb)) bits |= 64;
            }
        }
        else
        {
            if (Input.GetButton(PadBtns[index, 3])) bits |= 128; // RD
            if (Input.GetButton(PadBtns[index, 0])) bits |= 16;  // RL
            if (Input.GetButton(PadBtns[index, 1])) bits |= 64;  // RU
        }

        if (Input.GetButton(PadBtns[index, 2])) bits |= 32;    // RR
        if (Input.GetButton(StartBtns[index]))  bits |= 1024;  // START
        if (index == 0 && Input.GetButton("Start")) bits |= 1024;

        if ((bits & 3) == 3) bits &= ~3;
        if ((bits & 12) == 12) bits &= ~12;
        return bits;
    }

    // ---- Cached Material + ShaderPropertyID helpers for SFCGSpriteRenderer ----
    public static void ApplySpriteDamage(Renderer renderer, ref Material cachedMat,
                                         float dmg, Vector3 dmgPos, float dying, float shibire)
    {
        if ((object)cachedMat == null)
        {
            if ((object)renderer == null) return;
            cachedMat = renderer.material;
            if ((object)cachedMat == null) return;
        }
        cachedMat.SetFloat(PropDmg, dmg);
        cachedMat.SetVector(PropDmgPos, dmgPos);
        cachedMat.SetFloat(PropDying, dying);
        cachedMat.SetFloat(PropShibire, shibire);
    }

    public static void ApplySpriteAtb(Renderer renderer, ref Material cachedMat, int atb, int atbBank)
    {
        if ((object)cachedMat == null)
        {
            if ((object)renderer == null) return;
            cachedMat = renderer.material;
            if ((object)cachedMat == null) return;
        }
        cachedMat.SetInt(PropAtb, atb);
        cachedMat.SetInt(PropAtbBank, atbBank);
    }

    // ---- Zero-GC buffer reuse for SFCGAsciiRenderer (score/timer text ticks) ----
    public static Vector3[] ReuseVec3(int count, ref Vector3[] buf)
    {
        if (buf == null || buf.Length != count) buf = new Vector3[count];
        return buf;
    }

    public static Vector2[] ReuseVec2(int count, ref Vector2[] buf)
    {
        if (buf == null || buf.Length != count) buf = new Vector2[count];
        return buf;
    }

    public static int[] ReuseInts(int count, ref int[] buf)
    {
        if (buf == null || buf.Length != count) buf = new int[count];
        return buf;
    }

    // Fast cached Transform pixel-snap for wgObjBase._ObjUpdate (replaces 14 native calls with 1)
    public static void RestorePixelPos(Component self, ref Transform tr, Vector3 backup)
    {
        if ((object)tr == null) tr = self.transform;
        float fx = Mathf.Floor(backup.x + 0.5f);
        float fy = Mathf.Floor(backup.y + 0.5f);
        if (fx != backup.x || fy != backup.y)
            tr.localPosition = backup;
    }

    public static void SnapPixelPos(Component self, ref Transform tr, ref Vector3 backup)
    {
        if ((object)tr == null) tr = self.transform;
        Vector3 p = tr.localPosition;
        backup = p;
        float fx = Mathf.Floor(p.x + 0.5f);
        float fy = Mathf.Floor(p.y + 0.5f);
        if (fx != p.x || fy != p.y)
            tr.localPosition = new Vector3(fx, fy, p.z);
    }

    public static void InvalidatePaletteCache(RenderTexture dst)
    {
        if ((object)dst == null) return;
        int id = dst.GetInstanceID();
        for (int i = 0; i < PalCacheSize; i++)
        {
            if (palCache[i].used && palCache[i].dstId == id)
                palCache[i].used = false;
        }
    }

    private static bool CheckOrStorePal(int dstId, int dstX, int dstY, int w,
                                        int srcId, int sx, int sy, int sxB, int syB, int alpBits)
    {
        int freeIdx = -1;
        for (int i = 0; i < PalCacheSize; i++)
        {
            if (!palCache[i].used)
            {
                if (freeIdx < 0) freeIdx = i;
                continue;
            }
            if (palCache[i].dstId == dstId && palCache[i].dstY == dstY)
            {
                if (palCache[i].dstX == dstX && palCache[i].w == w)
                {
                    if (palCache[i].srcId == srcId && palCache[i].srcX == sx && palCache[i].srcY == sy &&
                        palCache[i].srcXB == sxB && palCache[i].srcYB == syB && palCache[i].alpBits == alpBits)
                        return true;
                    palCache[i].srcId = srcId;
                    palCache[i].srcX = sx; palCache[i].srcY = sy;
                    palCache[i].srcXB = sxB; palCache[i].srcYB = syB;
                    palCache[i].alpBits = alpBits;
                    return false;
                }
                int a0 = palCache[i].dstX, a1 = a0 + palCache[i].w;
                if (dstX < a1 && dstX + w > a0)
                {
                    palCache[i].used = false;
                    if (freeIdx < 0) freeIdx = i;
                }
            }
        }
        int slot = freeIdx >= 0 ? freeIdx : ((dstId ^ (dstY * 17) ^ dstX) & (PalCacheSize - 1));
        palCache[slot].used = true;
        palCache[slot].dstId = dstId;
        palCache[slot].dstX = dstX; palCache[slot].dstY = dstY; palCache[slot].w = w;
        palCache[slot].srcId = srcId;
        palCache[slot].srcX = sx; palCache[slot].srcY = sy;
        palCache[slot].srcXB = sxB; palCache[slot].srcYB = syB;
        palCache[slot].alpBits = alpBits;
        return false;
    }

    public static bool SkipRedundantCopyTex(RenderTexture dst, Texture2D src,
                                            int dstX, int dstY, int srcX, int srcY, int w)
    {
        if ((object)dst == null || (object)src == null || !dst.IsCreated()) return false;
        return CheckOrStorePal(dst.GetInstanceID(), dstX, dstY, w,
                               src.GetInstanceID(), srcX, srcY, -1, -1, -1);
    }

    public static bool FastCopyTexBlend(RenderTexture dst, Texture2D src, Material mat,
                                        int dstX, int dstY, int sxA, int syA, int sxB, int syB, int w, float alp)
    {
        if ((object)dst == null || (object)src == null || (object)mat == null || !dst.IsCreated() || w <= 0 || w > 256)
            return false;
        int alpQ = Mathf.RoundToInt(alp * 255f);
        if (CheckOrStorePal(dst.GetInstanceID(), dstX, dstY, w,
                            src.GetInstanceID(), sxA, syA, sxB, syB, alpQ))
            return true;

        if ((object)blendStripTex == null)
        {
            blendStripTex = new Texture2D(256, 1, TextureFormat.RGBA32, false);
            blendStripTex.filterMode = FilterMode.Point;
            blendStripTex.wrapMode = TextureWrapMode.Clamp;
            blendStripBuf = new Color[256];
        }
        for (int i = 0; i < w; i++)
        {
            Color a = src.GetPixel(sxA + i, syA);
            Color b = src.GetPixel(sxB + i, syB);
            blendStripBuf[i] = Color.Lerp(a, b, alp);
        }
        blendStripTex.SetPixels(0, 0, w, 1, blendStripBuf);
        blendStripTex.Apply(false, false);

        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = dst;
        GL.PushMatrix();
        GL.LoadPixelMatrix(0f, dst.width, dst.height, 0f);
        mat.SetColor("_Color", Color.white);
        Graphics.DrawTexture(
            new Rect(dstX, dst.height - dstY - 1, w, 1f),
            blendStripTex,
            new Rect(0f, 0f, w / 256f, 1f),
            0, 0, 0, 0, mat);
        GL.PopMatrix();
        RenderTexture.active = prev;
        return true;
    }

    public static string MenuValue(string[] values, int index)
    {
        if (values == null || values.Length == 0) return string.Empty;
        return values[Mathf.Clamp(index, 0, values.Length - 1)] ?? string.Empty;
    }

    public static Mesh ReuseMesh(ref Mesh mesh)
    {
        if (mesh != null) mesh.Clear();
        else
        {
            mesh = new Mesh();
            mesh.MarkDynamic();
        }
        return mesh;
    }

    public static void DestroyPreviousMesh(UnityEngine.Object previous, Mesh current)
    {
        if (!ReferenceEquals(previous, current) && previous != null)
            UnityEngine.Object.DestroyImmediate(previous);
    }

    public static void AssignMesh(MeshFilter filter, Mesh mesh)
    {
        if (!ReferenceEquals(filter.sharedMesh, mesh)) filter.sharedMesh = mesh;
    }

    public static void BindPortMesh(Component self, ref MeshFilter cached, ref bool bound, Mesh mesh)
    {
        if (bound) return;
        if ((object)cached == null) cached = self.GetComponent<MeshFilter>();
        if ((object)cached == null) return;
        Mesh prev = cached.sharedMesh;
        if ((object)prev != null && !ReferenceEquals(prev, mesh))
            UnityEngine.Object.DestroyImmediate(prev);
        cached.sharedMesh = mesh;
        bound = true;
    }

    public static void ClearPortMesh(Component self, ref MeshFilter cached, ref Mesh mesh, ref bool bound)
    {
        if ((object)mesh != null)
        {
            mesh.Clear();
            if (bound) return;
        }
        if ((object)cached == null) cached = self.GetComponent<MeshFilter>();
        if ((object)cached == null) return;
        if ((object)mesh == null)
        {
            mesh = new Mesh();
            mesh.MarkDynamic();
        }
        Mesh prev = cached.sharedMesh;
        if ((object)prev != null && !ReferenceEquals(prev, mesh))
            UnityEngine.Object.DestroyImmediate(prev);
        cached.sharedMesh = mesh;
        bound = true;
    }

    public static MeshFilter GetCachedFilter(Component self, ref MeshFilter cached)
    {
        if ((object)cached == null) cached = self.GetComponent<MeshFilter>();
        return cached;
    }

    private static string SavePath(string name)
    {
        if (name != "savedata.dat") throw new ArgumentException("Unexpected save name", "name");
        return Path.Combine(Application.persistentDataPath, name);
    }

    public static bool FileExists(string name) { return File.Exists(SavePath(name)); }

    public static int GetFileSize(string name)
    {
        try
        {
            long size = new FileInfo(SavePath(name)).Length;
            return size > 0 && size <= SaveLimit ? (int)size : 0;
        }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
    }

    public static int FileRead(string name, byte[] buffer, int count)
    {
        if (count <= 0 || count > SaveLimit || count > buffer.Length) return 0;
        try
        {
            using (FileStream stream = File.OpenRead(SavePath(name)))
            {
                int total = 0;
                while (total < count)
                {
                    int length = stream.Read(buffer, total, count - total);
                    if (length == 0) break;
                    total += length;
                }
                return total;
            }
        }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
    }

    public static bool GetQuota(out int total, out int available)
    {
        total = available = SaveLimit;
        return true;
    }

    public static bool FileWrite(string name, byte[] buffer, int count)
    {
        if (count <= 0 || count > SaveLimit || count > buffer.Length) return false;
        try { WriteLocal(SavePath(name), buffer, count); return true; }
        catch (IOException error) { Debug.LogWarning(error.Message); return false; }
        catch (UnauthorizedAccessException error) { Debug.LogWarning(error.Message); return false; }
    }

    public static void WriteScoreBoard(string path, byte[] buffer)
    {
        WriteLocal(path, buffer, buffer.Length);
    }

    private static void WriteLocal(string path, byte[] buffer, int count)
    {
        string temp = path + ".next";
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (FileStream stream = File.Create(temp)) stream.Write(buffer, 0, count);
        if (File.Exists(path)) File.Replace(temp, path, null);
        else File.Move(temp, path);
    }

    public static void Update()
    {
        if (!Input.GetKeyDown(KeyCode.F8)) return;
        showFps = !showFps;
        rendered = 0;
        lastFrame = -1;
        sampleStart = Time.realtimeSinceStartup;
        fps = "FPS .../" + CapFps;
    }

    public static void Draw()
    {
        if (!showFps || Event.current.type != EventType.Repaint) return;
        if (lastFrame != Time.frameCount)
        {
            lastFrame = Time.frameCount;
            float now = Time.realtimeSinceStartup;
            rendered++;
            if (now - sampleStart >= 1.0f)
            {
                fps = "FPS " + (rendered / (now - sampleStart)).ToString("F1") + "/" + CapFps;
                rendered = 0;
                sampleStart = now;
            }
        }
        GUI.Box(new Rect(8, 8, 106, 25), fps);
    }
}
