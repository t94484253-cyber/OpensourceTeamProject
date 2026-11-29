using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
using UnityEngine.UI;

// RectMask2D가 있는 지도 패널에 추가합니다. 모바일 네이티브 빌드용입니다.
public class CampusTileMap : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
{
    [SerializeField] Font koreanFont;
    [SerializeField] string tileUrl = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";
    [SerializeField] string userAgent = "SoonchunhyangStudentCommute/0.1";
    [SerializeField] Text mapStatus;
    class Pin { public string title; public double lat, lon; public Action action; public RectTransform view; }
    readonly List<Pin> pins = new List<Pin>();
    readonly List<Texture2D> textures = new List<Texture2D>();
    RectTransform rect, layer, tileLayer, pinLayer;
    Vector2 lastPointer;
    double centerX, centerY;
    int zoom = 17, revision;
    bool ready;
    string cacheDirectory;

    public void Configure(Font font, Text status) { koreanFont = font; mapStatus = status; }

    void Awake()
    {
        rect = GetComponent<RectTransform>();
        if (!GetComponent<Image>()) gameObject.AddComponent<Image>();
        GetComponent<Image>().color = new Color32(228, 234, 238, 255);
        GetComponent<Image>().raycastTarget = true;
        if (!GetComponent<RectMask2D>()) gameObject.AddComponent<RectMask2D>();
        cacheDirectory = Path.Combine(Application.persistentDataPath, "ViewedMapTiles");
        try { Directory.CreateDirectory(cacheDirectory); } catch { }
        layer = Child("MapLayer", rect); tileLayer = Child("Tiles", layer); pinLayer = Child("Pins", layer);
        ready = true;
        StartCoroutine(InitialRefresh());
    }
    IEnumerator InitialRefresh() { yield return null; if (centerX != 0 || centerY != 0) Rebuild(); }
    RectTransform Child(string title, Transform parent)
    {
        GameObject obj = new GameObject(title, typeof(RectTransform));
        RectTransform r = obj.GetComponent<RectTransform>(); r.SetParent(parent, false);
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero; return r;
    }
    public void Focus(double latitude, double longitude, int level)
    {
        zoom = Mathf.Clamp(level, 3, 19);
        Project(latitude, longitude, out centerX, out centerY);
        if (ready) Rebuild();
    }
    public void ZoomIn() => ChangeZoom(1);
    public void ZoomOut() => ChangeZoom(-1);
    void ChangeZoom(int delta)
    {
        int next = Mathf.Clamp(zoom + delta, 3, 19);
        if (next == zoom) return;
        double factor = Math.Pow(2, next - zoom);
        centerX *= factor; centerY *= factor; zoom = next; Rebuild();
    }
    void Project(double latitude, double longitude, out double x, out double y)
    {
        double world = 256 * Math.Pow(2, zoom);
        double lat = Math.Max(-85.05112878, Math.Min(85.05112878, latitude)) * Math.PI / 180;
        x = (longitude + 180) / 360 * world;
        y = (1 - Math.Log(Math.Tan(lat) + 1 / Math.Cos(lat)) / Math.PI) / 2 * world;
    }
    public void ClearPins()
    {
        foreach (Pin p in pins) if (p.view) Destroy(p.view.gameObject);
        pins.Clear();
    }
    public void AddPin(string title, double lat, double lon, Action action)
    {
        pins.Add(new Pin { title = title, lat = lat, lon = lon, action = action });
        if (ready) DrawPins();
    }
    void DrawPins()
    {
        foreach (Pin p in pins) {
            if (!p.view) {
                RectTransform r = Child(p.title, pinLayer);
                r.anchorMin = r.anchorMax = new Vector2(.5f, .5f);
                r.sizeDelta = new Vector2(150, 44);
                Image image = r.gameObject.AddComponent<Image>(); image.color = new Color32(50, 103, 210, 240);
                Button button = r.gameObject.AddComponent<Button>(); button.targetGraphic = image;
                Pin captured = p; button.onClick.AddListener(() => captured.action?.Invoke());
                RectTransform label = Child("Label", r);
                Text text = label.gameObject.AddComponent<Text>();
                text.font = koreanFont;
                if (!text.font) {
#if UNITY_2022_2_OR_NEWER
                    text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
                    text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
                }
                text.text = p.title; text.fontSize = 21; text.alignment = TextAnchor.MiddleCenter;
                text.color = Color.white; text.raycastTarget = false;
                p.view = r;
            }
            Project(p.lat, p.lon, out double x, out double y);
            p.view.anchoredPosition = new Vector2((float)(x - centerX), (float)(centerY - y));
        }
    }
    void Rebuild()
    {
        if (!ready || !isActiveAndEnabled) return;
        revision++;
        StopAllCoroutines();
        layer.anchoredPosition = Vector2.zero;
        foreach (Transform t in tileLayer) { t.gameObject.SetActive(false); Destroy(t.gameObject); }
        foreach (Texture2D t in textures) if (t) Destroy(t);
        textures.Clear();
        DrawPins();
        StartCoroutine(LoadVisibleTiles(revision));
    }
    IEnumerator LoadVisibleTiles(int version)
    {
        // 현재 화면에 보이는 타일만 순서대로 요청합니다. 다른 범위는 미리 받지 않습니다.
        float width = rect.rect.width, height = rect.rect.height;
        int left = (int)Math.Floor((centerX - width / 2) / 256);
        int right = (int)Math.Ceiling((centerX + width / 2) / 256) - 1;
        int top = (int)Math.Floor((centerY - height / 2) / 256);
        int bottom = (int)Math.Ceiling((centerY + height / 2) / 256) - 1;
        int limit = 1 << zoom;
        bool failed = false;
        if (mapStatus) mapStatus.text = "지도 불러오는 중...";
        for (int y = top; y <= bottom; y++) for (int x = left; x <= right; x++) {
            if (version != revision) yield break;
            if (y < 0 || y >= limit) continue;
            int wrappedX = (x % limit + limit) % limit;
            string cache = Path.Combine(cacheDirectory, zoom + "_" + wrappedX + "_" + y + ".png");
            byte[] bytes = null;
            bool fresh = false;
            try {
                if (File.Exists(cache)) {
                    bytes = File.ReadAllBytes(cache);
                    fresh = (DateTime.UtcNow - File.GetLastWriteTimeUtc(cache)).TotalDays < 7;
                }
            } catch { bytes = null; }
            if (!fresh) {
                string url = tileUrl.Replace("{z}", zoom.ToString()).Replace("{x}", wrappedX.ToString()).Replace("{y}", y.ToString());
                using (UnityWebRequest req = UnityWebRequest.Get(url)) {
                    req.timeout = 15; req.SetRequestHeader("User-Agent", userAgent);
                    if (bytes != null) {
                        try { req.SetRequestHeader("If-Modified-Since", File.GetLastWriteTimeUtc(cache).ToString("R")); } catch { }
                    }
                    yield return req.SendWebRequest();
                    if (req.responseCode == 304 && bytes != null) {
                        try { File.SetLastWriteTimeUtc(cache, DateTime.UtcNow); } catch { }
                    } else if (req.result == UnityWebRequest.Result.Success) {
                        bytes = req.downloadHandler.data;
                        try { File.WriteAllBytes(cache, bytes); } catch { }
                    } else { failed = true; }
                }
            }
            if (version != revision) yield break;
            if (bytes == null) continue;
            Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(bytes)) { Destroy(texture); failed = true; continue; }
            textures.Add(texture);
            RectTransform tile = Child("Tile", tileLayer);
            tile.anchorMin = tile.anchorMax = new Vector2(.5f, .5f);
            tile.sizeDelta = new Vector2(256, 256);
            tile.anchoredPosition = new Vector2((float)(x * 256 + 128 - centerX), (float)(centerY - y * 256 - 128));
            RawImage image = tile.gameObject.AddComponent<RawImage>();
            image.texture = texture; image.raycastTarget = false;
        }
        if (mapStatus) mapStatus.text = failed ? "일부 지도 요청 실패 · 저장된 타일은 이전 자료일 수 있어요." : "드래그로 이동 · + / - 로 확대·축소";
    }
    public void OnBeginDrag(PointerEventData e)
    {
        RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, e.position, e.pressEventCamera, out lastPointer);
    }
    public void OnDrag(PointerEventData e)
    {
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, e.position, e.pressEventCamera, out Vector2 p)) return;
        Vector2 delta = p - lastPointer; lastPointer = p;
        centerX -= delta.x; centerY += delta.y; layer.anchoredPosition += delta;
    }
    public void OnEndDrag(PointerEventData e)
    {
        double world = 256 * Math.Pow(2, zoom);
        centerX = (centerX % world + world) % world;
        centerY = Math.Max(0, Math.Min(world, centerY));
        Rebuild();
    }
    public void OnScroll(PointerEventData e) { if (e.scrollDelta.y != 0) ChangeZoom(e.scrollDelta.y > 0 ? 1 : -1); }
    public void OpenAttribution() => Application.OpenURL("https://www.openstreetmap.org/copyright");
    void OnDestroy() { foreach (Texture2D t in textures) if (t) Destroy(t); }
}
