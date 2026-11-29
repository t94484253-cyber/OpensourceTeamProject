using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 애플 시계 앱처럼 위아래로 돌려서 값을 고르는 휠.
/// 가운데 칸이 선택된 값이고, 손을 떼면 가장 가까운 값에 딱 맞춰 멈춥니다.
/// SettingsPanel 이 코드로 만들어 쓰므로 씬에 붙일 필요는 없습니다.
/// </summary>
public class WheelPicker : MonoBehaviour, IBeginDragHandler, IEndDragHandler
{
    public const float ItemHeight = 44f;
    const int Rows = 5;          // 한 번에 보이는 줄 수 (홀수)
    const int Pad = Rows / 2;    // 위·아래 빈 줄 수

    /// <summary>돌리는 중에도 가운데 값이 바뀔 때마다</summary>
    public event Action<int> Changed;
    /// <summary>손을 떼고 휠이 완전히 멈췄을 때</summary>
    public event Action<int> Settled;

    public int Value { get; private set; }

    ScrollRect scroll;
    RectTransform content;
    TMP_Text[] labels;
    int count;
    bool dragging;
    bool settleReported = true;
    float lastStyleY = float.NaN;

    public static WheelPicker Create(AppUIKit kit, Transform parent, string name, string[] items)
    {
        // 손가락을 받는 투명 배경 + 바깥은 잘라내는 마스크
        var bg = kit.Box(parent, name, AppUIKit.Clear, false);
        GameObject go = bg.gameObject;
        AppUIKit.Size(go, flexW: 1, h: ItemHeight * Rows);
        go.AddComponent<RectMask2D>();

        // 가운데 선택 띠
        var band = kit.Box(go.transform, "Band", AppUIKit.AccentSoft, true);
        band.raycastTarget = false;
        RectTransform brt = band.rectTransform;
        brt.anchorMin = new Vector2(0, 0.5f);
        brt.anchorMax = new Vector2(1, 0.5f);
        brt.pivot = new Vector2(0.5f, 0.5f);
        brt.sizeDelta = new Vector2(0, ItemHeight);
        brt.anchoredPosition = Vector2.zero;

        // 값들이 세로로 늘어선 내용 영역
        GameObject contentGo = AppUIKit.UI("Content", go.transform);
        RectTransform crt = contentGo.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(0, 1);
        crt.anchorMax = new Vector2(1, 1);
        crt.pivot = new Vector2(0.5f, 1);
        crt.sizeDelta = new Vector2(0, (items.Length + Rows - 1) * ItemHeight);
        crt.anchoredPosition = Vector2.zero;

        WheelPicker picker = go.AddComponent<WheelPicker>();
        picker.count = items.Length;
        picker.content = crt;
        picker.labels = new TMP_Text[items.Length];

        for (int i = 0; i < items.Length; i++)
        {
            TMP_Text t = kit.Label(crt, items[i], 24, AppUIKit.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
            t.enableWordWrapping = false;
            RectTransform rt = t.rectTransform;
            rt.anchorMin = new Vector2(0, 1);
            rt.anchorMax = new Vector2(1, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.sizeDelta = new Vector2(0, ItemHeight);
            rt.anchoredPosition = new Vector2(0, -(Pad + i) * ItemHeight);
            picker.labels[i] = t;
        }

        ScrollRect sr = go.AddComponent<ScrollRect>();
        sr.content = crt;
        sr.horizontal = false;
        sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Unrestricted;   // 끝 처리는 아래 Update 에서 직접
        sr.inertia = true;
        sr.decelerationRate = 0.05f;
        sr.scrollSensitivity = ItemHeight;                         // 에디터 마우스 휠 한 칸 = 한 줄
        picker.scroll = sr;

        picker.SetValue(0);
        return picker;
    }

    /// <summary>값을 바로 지정 (애니메이션 없이)</summary>
    public void SetValue(int index)
    {
        index = Mathf.Clamp(index, 0, Mathf.Max(0, count - 1));
        Value = index;
        settleReported = true;
        if (scroll != null) scroll.StopMovement();
        content.anchoredPosition = new Vector2(0, index * ItemHeight);
        lastStyleY = float.NaN;
        Style(index * ItemHeight);
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        dragging = true;
        settleReported = false;
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        dragging = false;
    }

    void Update()
    {
        float y = content.anchoredPosition.y;
        float maxY = (count - 1) * ItemHeight;
        int idx = Mathf.Clamp(Mathf.RoundToInt(y / ItemHeight), 0, count - 1);

        if (idx != Value)
        {
            Value = idx;
            settleReported = false;           // 마우스 휠처럼 드래그 없이 바뀐 경우도 멈추면 알려 줌
            if (Changed != null) Changed(idx);
        }

        Style(y);

        if (dragging) return;

        // 관성이 거의 끝났거나 끝을 넘어갔으면 가장 가까운 칸에 부드럽게 맞춤
        bool outOfRange = y < 0f || y > maxY;
        if (outOfRange || Mathf.Abs(scroll.velocity.y) < 40f)
        {
            scroll.StopMovement();

            float target = idx * ItemHeight;
            float ny = Mathf.Lerp(y, target, 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime));
            if (Mathf.Abs(ny - target) < 0.4f) ny = target;
            content.anchoredPosition = new Vector2(0, ny);

            if (ny == target && !settleReported)
            {
                settleReported = true;
                if (Settled != null) Settled(Value);
            }
        }
    }

    // 가운데에서 멀수록 작고 흐리게 (글자 크기를 바꾸면 텍스트를 다시 만들어야 해서 scale 만 사용)
    void Style(float y)
    {
        if (Mathf.Approximately(y, lastStyleY)) return;
        lastStyleY = y;

        float pos = y / ItemHeight;
        Color near = AppUIKit.Ink;
        Color far = new Color(AppUIKit.Sub.r, AppUIKit.Sub.g, AppUIKit.Sub.b, 0.45f);

        for (int i = 0; i < labels.Length; i++)
        {
            float d = Mathf.Abs(i - pos);
            if (d > 3.5f) continue;   // 안 보이는 줄은 건너뜀

            float t = Mathf.Clamp01(d / 2f);
            labels[i].color = Color.Lerp(near, far, t);
            float s = Mathf.Lerp(1.15f, 0.85f, t);
            labels[i].rectTransform.localScale = new Vector3(s, s, 1f);
        }
    }
}
