using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Applies distance-based mesh, texture and collision LOD to MapTileLoader tiles.
/// CPU-only pixel and grid preparation runs on worker tasks. Unity objects are
/// created and swapped on the main thread, with a strict apply budget per frame.
/// </summary>
[DisallowMultipleComponent]
public sealed class TileStreamManager : MonoBehaviour
{
    public static TileStreamManager Instance { get; private set; }

    [Header("Streaming Radii")]
    [Min(500f)] public float loadRadius = 2000f;
    [Min(500f)] public float unloadRadius = 3000f;

    [Header("LOD Thresholds")]
    [Min(1f)] public float tier1Radius = 200f;
    [Min(1f)] public float tier2Radius = 500f;

    [Header("Performance")]
    [Min(.1f)] public float auditInterval = 1f;
    [Range(1, 4)] public int maxConcurrentLodBuilds = 2;
    [Range(1, 4)] public int maxLodAppliesPerFrame = 2;
    [Min(1)] public int tier1GridSegments = 10;
    [Min(1)] public int tier2GridSegmentsX = 8;
    [Min(1)] public int tier2GridSegmentsY = 5;
    [Range(16, 256)] public int tier3TextureSize = 64;

    [Header("Scene References")]
    public GpsTracker gpsTracker;
    [Tooltip("Optional scene spinner; TileStreamingIndicator drives it (and builds one if empty).")]
    public Image loadingSpinner;

    sealed class TileEntry
    {
        public GameObject root;
        public MeshFilter meshFilter;
        public MeshRenderer meshRenderer;
        public MeshCollider meshCollider;
        public Mesh baseMesh;
        public Mesh generatedMesh;
        public MapTileLoader loader;
        public Texture2D texture;
        public int x, y;
        public int currentTier = -1;
        public int desiredTier;
        public int generation;
        public bool building;
        public bool destroyed;
    }

    sealed class LodBuildResult
    {
        public byte[] textureBytes;
        public int textureWidth, textureHeight;
        public bool fullResolution;
        public Vector3[] vertices;
        public Vector2[] uvs;
        public int[] triangles;
    }

    sealed class LodJob
    {
        public TileEntry entry;
        public int generation;
        public int targetTier;
        public int width, height;
        public Task<LodBuildResult> task;
    }

    readonly Dictionary<GameObject, TileEntry> tiles = new Dictionary<GameObject, TileEntry>();
    readonly List<LodJob> lodJobs = new List<LodJob>();
    MapTileLoader mapTileLoader;
    Transform busTransform;
    float nextAuditTime;
    int activeJobs;
    bool shuttingDown;

    public int ActiveTileCount => tiles.Count;
    public int PendingTileCount => activeJobs;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
    }

    void Start()
    {
        if (gpsTracker == null) gpsTracker = FindAnyObjectByType<GpsTracker>();
        if (mapTileLoader == null) mapTileLoader = FindAnyObjectByType<MapTileLoader>();
        ResolveBusTransform();
        // Section 3.4 loading indicator. Covers tile downloads as well as LOD
        // builds, and builds its own spinner when the scene has not assigned one.
        if (!TryGetComponent(out TileStreamingIndicator indicator))
            indicator = gameObject.AddComponent<TileStreamingIndicator>();
        if (indicator.spinner == null) indicator.spinner = loadingSpinner;
    }

    void Update()
    {
        ApplyCompletedBuilds();
        if (Time.unscaledTime < nextAuditTime) return;
        nextAuditTime = Time.unscaledTime + Mathf.Max(.1f, auditInterval);
        ResolveBusTransform();
        if (busTransform == null) return;

        foreach (TileEntry entry in tiles.Values)
        {
            if (entry.destroyed || entry.root == null) continue;
            int target = TierForDistance(DistanceToTile(entry, busTransform.position), tier1Radius, tier2Radius, loadRadius);
            if (target != entry.desiredTier)
            {
                entry.desiredTier = target;
                entry.generation++;
                entry.building = false;
            }
            if (entry.currentTier != entry.desiredTier && !entry.building)
                BeginTierBuild(entry);
        }
    }

    public void BindLoader(MapTileLoader loader)
    {
        if (loader != null) mapTileLoader = loader;
    }

    public void RegisterTile(GameObject root, Texture2D texture, int x, int y)
    {
        if (root == null || texture == null) return;
        if (mapTileLoader == null) mapTileLoader = root.GetComponentInParent<MapTileLoader>();
        var meshFilter = root.GetComponent<MeshFilter>();
        var meshRenderer = root.GetComponent<MeshRenderer>();
        if (meshFilter == null || meshRenderer == null) return;

        var entry = new TileEntry
        {
            root = root,
            meshFilter = meshFilter,
            meshRenderer = meshRenderer,
            meshCollider = root.GetComponent<MeshCollider>(),
            baseMesh = meshFilter.sharedMesh,
            loader = mapTileLoader,
            texture = texture,
            x = x,
            y = y,
            desiredTier = 0
        };
        tiles[root] = entry;

        ResolveBusTransform();
        if (busTransform != null)
        {
            entry.desiredTier = TierForDistance(DistanceToTile(entry, busTransform.position), tier1Radius, tier2Radius, loadRadius);
            BeginTierBuild(entry);
        }
    }

    public void UnregisterTile(GameObject root)
    {
        if (root == null || !tiles.TryGetValue(root, out TileEntry entry)) return;
        entry.destroyed = true;
        entry.generation++;
        entry.building = false;
        tiles.Remove(root);
        DestroyGeneratedMesh(entry);
    }

    /// <summary>0 = full, 1 = reduced, 2 = background quad, 3 = outside the active radius.</summary>
    public static int TierForDistance(float distance, float nearRadius = 200f, float mediumRadius = 500f, float farRadius = 2000f)
        => distance <= nearRadius ? 0 : distance <= mediumRadius ? 1 : distance <= farRadius ? 2 : 3;

    void BeginTierBuild(TileEntry entry)
    {
        if (entry == null || entry.destroyed || entry.root == null || entry.building) return;

        if (entry.desiredTier == 3)
        {
            // The far edge uses only the loader's already-flat quad and no image.
            // The task boundary ensures visibility/collider changes are applied
            // asynchronously with the other tier swaps.
            if (activeJobs >= Mathf.Max(1, maxConcurrentLodBuilds)) return;
            int generation = entry.generation;
            entry.building = true;
            activeJobs++;
            lodJobs.Add(new LodJob
            {
                entry = entry,
                generation = generation,
                targetTier = 3,
                task = Task.Run(() => new LodBuildResult())
            });
            return;
        }

        if (activeJobs >= Mathf.Max(1, maxConcurrentLodBuilds)) return;
        Texture2D source = entry.texture;
        if (source == null || (entry.currentTier >= 0 && entry.desiredTier < entry.currentTier))
        {
            if (entry.loader == null) entry.loader = mapTileLoader;
            if (entry.loader == null) return;
            int reloadGeneration = entry.generation;
            entry.building = true;
            entry.loader.RequestFullTileTexture(entry.x, entry.y, loaded =>
            {
                if (!IsCurrent(entry, reloadGeneration))
                {
                    if (loaded != null) Destroy(loaded);
                    return;
                }
                entry.building = false;
                if (loaded == null) return;
                QueueTextureBuild(entry, loaded);
            });
            return;
        }

        QueueTextureBuild(entry, source);
    }

    void QueueTextureBuild(TileEntry entry, Texture2D source)
    {
        if (entry == null || source == null || entry.destroyed || entry.building) return;
        if (activeJobs >= Mathf.Max(1, maxConcurrentLodBuilds)) return;

        Color32[] pixels;
        try { pixels = source.GetPixels32(); }
        catch (UnityException)
        {
            // Recover readable source data from the cache; the worker only receives
            // a managed pixel array and never touches Unity objects.
            if (entry.loader == null) entry.loader = mapTileLoader;
            if (entry.loader == null) return;
            int retryGeneration = entry.generation;
            entry.building = true;
            entry.loader.RequestFullTileTexture(entry.x, entry.y, loaded =>
            {
                if (!IsCurrent(entry, retryGeneration))
                {
                    if (loaded != null) Destroy(loaded);
                    return;
                }
                entry.building = false;
                if (loaded != null) QueueTextureBuild(entry, loaded);
            });
            return;
        }

        int sourceWidth = source.width;
        int sourceHeight = source.height;
        int targetTier = entry.desiredTier;
        if (targetTier == 3) return;
        int width, height;
        if (targetTier == 0)
        {
            width = sourceWidth;
            height = sourceHeight;
        }
        else if (targetTier == 1)
        {
            width = Mathf.Max(32, Mathf.RoundToInt(sourceWidth * .4f));
            height = Mathf.Max(32, Mathf.RoundToInt(sourceHeight * .4f));
        }
        else
        {
            width = Mathf.Min(tier3TextureSize, sourceWidth);
            height = Mathf.Min(tier3TextureSize, sourceHeight);
        }

        int segmentsX = targetTier == 0 ? Mathf.Max(1, tier1GridSegments)
            : targetTier == 1 ? Mathf.Max(1, tier2GridSegmentsX) : 1;
        int segmentsY = targetTier == 0 ? Mathf.Max(1, tier1GridSegments)
            : targetTier == 1 ? Mathf.Max(1, tier2GridSegmentsY) : 1;
        int generation = entry.generation;
        entry.building = true;
        activeJobs++;
        lodJobs.Add(new LodJob
        {
            entry = entry,
            generation = generation,
            targetTier = targetTier,
            width = width,
            height = height,
            task = Task.Run(() => BuildLod(pixels, sourceWidth, sourceHeight, width, height,
                segmentsX, segmentsY, targetTier == 0))
        });

        // A reloaded cache texture is only a temporary source. The current displayed
        // lower tier remains visible until the completed result is applied.
        if (source != entry.texture) Destroy(source);
    }

    static LodBuildResult BuildLod(Color32[] source, int sourceWidth, int sourceHeight,
        int width, int height, int segmentsX, int segmentsY, bool fullResolution)
    {
        var result = new LodBuildResult
        {
            textureWidth = width,
            textureHeight = height,
            fullResolution = fullResolution
        };
        int bytesPerPixel = fullResolution ? 4 : 2;
        result.textureBytes = new byte[width * height * bytesPerPixel];
        for (int y = 0; y < height; y++)
        {
            int sy = y * sourceHeight / height;
            if (sy >= sourceHeight) sy = sourceHeight - 1;
            for (int x = 0; x < width; x++)
            {
                int sx = x * sourceWidth / width;
                if (sx >= sourceWidth) sx = sourceWidth - 1;
                Color32 c = source[sy * sourceWidth + sx];
                int offset = (y * width + x) * bytesPerPixel;
                if (fullResolution)
                {
                    result.textureBytes[offset] = c.r;
                    result.textureBytes[offset + 1] = c.g;
                    result.textureBytes[offset + 2] = c.b;
                    result.textureBytes[offset + 3] = c.a;
                }
                else
                {
                    ushort rgb565 = (ushort)(((c.r >> 3) << 11) | ((c.g >> 2) << 5) | (c.b >> 3));
                    result.textureBytes[offset] = (byte)(rgb565 & 0xff);
                    result.textureBytes[offset + 1] = (byte)(rgb565 >> 8);
                }
            }
        }

        int vertexWidth = segmentsX + 1;
        int vertexCount = vertexWidth * (segmentsY + 1);
        result.vertices = new Vector3[vertexCount];
        result.uvs = new Vector2[vertexCount];
        result.triangles = new int[segmentsX * segmentsY * 6];
        int v = 0;
        for (int z = 0; z <= segmentsY; z++)
        for (int x = 0; x <= segmentsX; x++)
        {
            float u = x / (float)segmentsX;
            float t = z / (float)segmentsY;
            result.vertices[v] = new Vector3(u - .5f, .5f - t, 0f);
            result.uvs[v] = new Vector2(u, 1f - t);
            v++;
        }

        int tri = 0;
        for (int z = 0; z < segmentsY; z++)
        for (int x = 0; x < segmentsX; x++)
        {
            int i = z * vertexWidth + x;
            result.triangles[tri++] = i;
            result.triangles[tri++] = i + 1;
            result.triangles[tri++] = i + vertexWidth;
            result.triangles[tri++] = i + 1;
            result.triangles[tri++] = i + vertexWidth + 1;
            result.triangles[tri++] = i + vertexWidth;
        }
        return result;
    }

    void ApplyCompletedBuilds()
    {
        int applied = 0;
        for (int i = lodJobs.Count - 1; i >= 0 && applied < Mathf.Max(1, maxLodAppliesPerFrame); i--)
        {
            LodJob job = lodJobs[i];
            if (!job.task.IsCompleted) continue;
            lodJobs.RemoveAt(i);
            activeJobs = Mathf.Max(0, activeJobs - 1);
            applied++;

            TileEntry entry = job.entry;
            if (!IsCurrent(entry, job.generation)) continue;
            entry.building = false;
            if (job.task.IsFaulted || job.task.IsCanceled)
            {
                Debug.LogWarning("TileStreamManager: asynchronous LOD build failed; current tile detail was kept.");
                continue;
            }

            if (TierForDistance(DistanceToTile(entry, busTransform != null ? busTransform.position : entry.root.transform.position),
                    tier1Radius, tier2Radius, loadRadius) != job.targetTier)
                continue;

            if (job.targetTier == 3)
            {
                SetCollider(entry, false, null);
                if (entry.meshFilter != null) entry.meshFilter.sharedMesh = entry.baseMesh;
                DestroyGeneratedMesh(entry);
                if (entry.meshRenderer != null && entry.meshRenderer.sharedMaterial != null)
                    entry.meshRenderer.sharedMaterial.mainTexture = null;
                if (entry.texture != null) Destroy(entry.texture);
                entry.texture = null;
                if (entry.meshRenderer != null) entry.meshRenderer.enabled = false;
                entry.currentTier = 3;
                continue;
            }

            LodBuildResult built = job.task.Result;
            TextureFormat format = job.targetTier == 0 ? TextureFormat.RGBA32 : TextureFormat.RGB565;
            var texture = new Texture2D(built.textureWidth, built.textureHeight, format, false)
            {
                name = job.targetTier == 0 ? "Map Tile Tier 1" : job.targetTier == 1 ? "Map Tile Tier 2" : "Map Tile Tier 3"
            };
            texture.LoadRawTextureData(built.textureBytes);
            texture.Apply(false, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = job.targetTier == 2 ? FilterMode.Bilinear : FilterMode.Trilinear;
            texture.anisoLevel = job.targetTier == 0 ? 8 : 1;

            var mesh = new Mesh { name = $"Map Tile Mesh Tier {job.targetTier + 1}" };
            mesh.vertices = built.vertices;
            mesh.triangles = built.triangles;
            mesh.uv = built.uvs;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            if (entry.meshFilter != null) entry.meshFilter.sharedMesh = mesh;
            if (entry.meshRenderer != null)
            {
                if (entry.meshRenderer.sharedMaterial != null)
                    entry.meshRenderer.sharedMaterial.mainTexture = texture;
                entry.meshRenderer.enabled = true;
            }
            SetCollider(entry, job.targetTier == 0, job.targetTier == 0 ? mesh : null);
            DestroyGeneratedMesh(entry);
            entry.generatedMesh = mesh;
            if (entry.texture != null) Destroy(entry.texture);
            entry.texture = texture;
            entry.currentTier = job.targetTier;
        }
    }

    static void SetCollider(TileEntry entry, bool enabled, Mesh mesh)
    {
        if (entry.meshCollider == null && enabled && entry.root != null)
            entry.meshCollider = entry.root.AddComponent<MeshCollider>();
        if (entry.meshCollider == null) return;
        entry.meshCollider.enabled = enabled;
        entry.meshCollider.sharedMesh = enabled ? mesh : null;
    }

    static void DestroyGeneratedMesh(TileEntry entry)
    {
        if (entry.generatedMesh == null) return;
        if (entry.meshCollider != null && entry.meshCollider.sharedMesh == entry.generatedMesh)
            entry.meshCollider.sharedMesh = null;
        if (entry.meshFilter != null && entry.meshFilter.sharedMesh == entry.generatedMesh)
            entry.meshFilter.sharedMesh = entry.baseMesh;
        Destroy(entry.generatedMesh);
        entry.generatedMesh = null;
    }

    bool IsCurrent(TileEntry entry, int generation)
        => !shuttingDown && entry != null && !entry.destroyed && entry.root != null &&
           entry.generation == generation && tiles.ContainsKey(entry.root);

    Transform ResolveBusTransform()
    {
        if (gpsTracker == null) gpsTracker = FindAnyObjectByType<GpsTracker>();
        if (gpsTracker != null && gpsTracker.busTransform != null)
            busTransform = gpsTracker.busTransform;
        else if (MissionManager.Instance != null && MissionManager.Instance.busController != null)
            busTransform = MissionManager.Instance.busController.transform;
        else
        {
            BusController bus = FindAnyObjectByType<BusController>();
            if (bus != null) busTransform = bus.transform;
        }
        return busTransform;
    }

    static float DistanceToTile(TileEntry entry, Vector3 position)
    {
        if (entry.meshRenderer == null) return FlatDistance(position, entry.root.transform.position);
        Vector3 nearest = entry.meshRenderer.bounds.ClosestPoint(position);
        return FlatDistance(position, nearest);
    }

    static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = b.y = 0f;
        return Vector3.Distance(a, b);
    }

    void OnDestroy()
    {
        shuttingDown = true;
        if (Instance == this) Instance = null;
        foreach (TileEntry entry in tiles.Values)
        {
            entry.destroyed = true;
            entry.generation++;
            if (entry.texture != null) Destroy(entry.texture);
            DestroyGeneratedMesh(entry);
        }
        tiles.Clear();
        lodJobs.Clear();
    }
}
