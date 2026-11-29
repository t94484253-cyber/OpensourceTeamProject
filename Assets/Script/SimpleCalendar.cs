using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.SceneManagement;


public class SimpleCalendar : MonoBehaviour
{
    [Header("한글을 지원하는 글꼴 파일을 연결하세요")]
    [SerializeField] private Font koreanFont;

    private const string SaveKey = "ConvenienceApp.CalendarNotes.v1";

    private readonly Dictionary<string, string> notes =
        new Dictionary<string, string>();

    private readonly List<DayCell> dayCells =
        new List<DayCell>();

    private DateTime displayedMonth;
    private DateTime selectedDate;

    private Text monthText;
    private Text selectedDateText;
    private Text messageText;
    private InputField memoInput;

    private Font uiFont;
    private bool suppressInputEvent;
    private bool dataLoaded;
    private bool allowSave = true;

    private readonly Color backgroundColor =
        new Color32(245, 246, 248, 255);

    private readonly Color primaryColor =
        new Color32(36, 87, 214, 255);

    private readonly Color normalTextColor =
        new Color32(40, 46, 60, 255);

    private readonly Color todayColor =
        new Color32(232, 238, 252, 255);

    private readonly Color outsideMonthColor =
        new Color32(245, 245, 245, 255);

    private readonly CultureInfo koreanCulture =
        CultureInfo.GetCultureInfo("ko-KR");

    private class DayCell
    {
        public DateTime date;
        public Button button;
        public Text label;
    }

    [Serializable]
    private class NoteEntry
    {
        public string date;
        public string memo;
    }

    [Serializable]
    private class NoteSaveData
    {
        public List<NoteEntry> entries = new List<NoteEntry>();
    }

    private void Start()
    {
        uiFont = koreanFont;

        if (uiFont == null)
        {
#if UNITY_2022_2_OR_NEWER
            uiFont = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf"
            );
#else
            uiFont = Resources.GetBuiltinResource<Font>(
                "Arial.ttf"
            );
#endif

            Debug.LogWarning(
                "한글 글꼴이 연결되지 않았습니다. " +
                "Korean Font에 한글 글꼴을 연결하세요."
            );
        }

        selectedDate = DateTime.Today;

        displayedMonth = new DateTime(
            selectedDate.Year,
            selectedDate.Month,
            1
        );

        LoadNotes();
        BuildUI();
        RefreshCalendar();
        ShowSelectedMemo();

        dataLoaded = true;

        if (!allowSave)
        {
            messageText.text =
                "저장 데이터를 읽지 못해 이번 실행에서는 저장하지 않아요.";
        }
    }

    // =========================
    // 화면 자동 생성
    // =========================

    private void BuildUI()
    {
        EnsureEventSystem();

        GameObject canvasObject = new GameObject(
            "CalendarCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster)
        );

        canvasObject.transform.SetParent(transform, false);

        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        CanvasScaler scaler =
            canvasObject.GetComponent<CanvasScaler>();

        scaler.uiScaleMode =
            CanvasScaler.ScaleMode.ScaleWithScreenSize;

        scaler.referenceResolution = new Vector2(1080f, 1920f);
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform background = CreateRect(
            "Background",
            canvasObject.transform,
            Vector2.zero,
            Vector2.one
        );

        background.gameObject.AddComponent<Image>().color =
            backgroundColor;

        // 상단 제목
        // 상단 제목: 오른쪽에 버튼이 들어갈 공간 확보
        CreateText(
            "Title",
            background,
            "나의 캘린더",
            56,
            new Vector2(0.06f, 0.88f),
            new Vector2(0.70f, 0.94f)
        );

        // 오른쪽 상단 돌아가기 버튼
        CreateButton(
            "BackButton",
            background,
            "돌아가기",
            new Vector2(0.73f, 0.885f),
            new Vector2(0.95f, 0.935f),
            ReturnToMain
        );


        // 월 이동 영역
        CreateButton(
            "PreviousMonth",
            background,
            "이전",
            new Vector2(0.05f, 0.80f),
            new Vector2(0.23f, 0.86f),
            () => ChangeMonth(-1)
        );

        monthText = CreateText(
            "MonthText",
            background,
            "",
            43,
            new Vector2(0.25f, 0.80f),
            new Vector2(0.75f, 0.86f)
        );

        CreateButton(
            "NextMonth",
            background,
            "다음",
            new Vector2(0.77f, 0.80f),
            new Vector2(0.95f, 0.86f),
            () => ChangeMonth(1)
        );

        // 요일 표시
        string[] weekdays =
        {
            "일", "월", "화", "수", "목", "금", "토"
        };

        for (int column = 0; column < 7; column++)
        {
            float left = 0.05f + column * (0.90f / 7f);
            float right = 0.05f + (column + 1) * (0.90f / 7f);

            Text weekdayText = CreateText(
                "Weekday_" + column,
                background,
                weekdays[column],
                32,
                new Vector2(left, 0.75f),
                new Vector2(right, 0.79f)
            );

            if (column == 0)
            {
                weekdayText.color =
                    new Color32(220, 70, 70, 255);
            }
            else if (column == 6)
            {
                weekdayText.color = primaryColor;
            }
        }

        // 7열 × 6행 달력
        RectTransform gridRoot = CreateRect(
            "DayGrid",
            background,
            new Vector2(0.05f, 0.40f),
            new Vector2(0.95f, 0.74f)
        );

        for (int index = 0; index < 42; index++)
        {
            int row = index / 7;
            int column = index % 7;

            float left = column / 7f;
            float right = (column + 1) / 7f;
            float bottom = 1f - (row + 1) / 6f;
            float top = 1f - row / 6f;

            DayCell cell = new DayCell();

            cell.button = CreateButton(
                "Day_" + index,
                gridRoot,
                "",
                new Vector2(left, bottom),
                new Vector2(right, top),
                () => SelectDate(cell.date)
            );

            RectTransform cellRect =
                cell.button.GetComponent<RectTransform>();

            cellRect.offsetMin = new Vector2(4f, 4f);
            cellRect.offsetMax = new Vector2(-4f, -4f);

            cell.label =
                cell.button.GetComponentInChildren<Text>();

            cell.label.fontSize = 32;

            dayCells.Add(cell);
        }

        // 선택 날짜와 오늘 버튼
        selectedDateText = CreateText(
            "SelectedDate",
            background,
            "",
            34,
            new Vector2(0.05f, 0.34f),
            new Vector2(0.73f, 0.39f)
        );

        CreateButton(
            "TodayButton",
            background,
            "오늘",
            new Vector2(0.77f, 0.34f),
            new Vector2(0.95f, 0.39f),
            GoToToday
        );

        // 메모 입력창
        memoInput = CreateMemoInput(
            background,
            new Vector2(0.05f, 0.14f),
            new Vector2(0.95f, 0.33f)
        );

        memoInput.onValueChanged.AddListener(OnMemoChanged);

        // 저장 / 삭제
        CreateButton(
            "SaveButton",
            background,
            "메모 저장",
            new Vector2(0.05f, 0.075f),
            new Vector2(0.49f, 0.125f),
            SaveSelectedMemo
        );

        CreateButton(
            "DeleteButton",
            background,
            "메모 삭제",
            new Vector2(0.51f, 0.075f),
            new Vector2(0.95f, 0.125f),
            DeleteSelectedMemo
        );

        messageText = CreateText(
            "Message",
            background,
            "날짜를 선택하고 메모를 작성해 보세요.",
            25,
            new Vector2(0.05f, 0.025f),
            new Vector2(0.95f, 0.065f)
        );
    }

    private void EnsureEventSystem()
    {
        if (EventSystem.current != null)
        {
            return;
        }

        GameObject eventSystemObject =
            new GameObject("CalendarEventSystem");

        eventSystemObject.transform.SetParent(transform, false);
        eventSystemObject.AddComponent<EventSystem>();

#if ENABLE_INPUT_SYSTEM
        eventSystemObject.AddComponent<
            UnityEngine.InputSystem.UI.InputSystemUIInputModule
        >();
#else
        eventSystemObject.AddComponent<StandaloneInputModule>();
#endif
    }

    // =========================
    // 달력 처리
    // =========================

    private void RefreshCalendar()
    {
        monthText.text = displayedMonth.ToString(
            "yyyy년 M월",
            koreanCulture
        );

        // 일요일부터 시작하는 달력
        int startOffset = (int)displayedMonth.DayOfWeek;

        DateTime firstVisibleDate =
            displayedMonth.AddDays(-startOffset);

        for (int index = 0; index < dayCells.Count; index++)
        {
            DayCell cell = dayCells[index];

            cell.date = firstVisibleDate.AddDays(index);

            bool isCurrentMonth =
                cell.date.Month == displayedMonth.Month &&
                cell.date.Year == displayedMonth.Year;

            bool isSelected =
                cell.date.Date == selectedDate.Date;

            bool isToday =
                cell.date.Date == DateTime.Today;

            string key = GetDateKey(cell.date);

            bool hasMemo =
                notes.TryGetValue(key, out string memo) &&
                !string.IsNullOrWhiteSpace(memo);

            cell.label.text =
                cell.date.Day + (hasMemo ? "\n●" : "");

            Image image = cell.button.GetComponent<Image>();

            if (isSelected)
            {
                image.color = primaryColor;
                cell.label.color = Color.white;
            }
            else
            {
                image.color = isToday
                    ? todayColor
                    : isCurrentMonth
                        ? Color.white
                        : outsideMonthColor;

                if (!isCurrentMonth)
                {
                    cell.label.color =
                        new Color32(165, 170, 180, 255);
                }
                else if (cell.date.DayOfWeek == DayOfWeek.Sunday)
                {
                    cell.label.color =
                        new Color32(220, 70, 70, 255);
                }
                else if (cell.date.DayOfWeek == DayOfWeek.Saturday)
                {
                    cell.label.color = primaryColor;
                }
                else
                {
                    cell.label.color = normalTextColor;
                }
            }
        }
    }

    private void SelectDate(DateTime date)
    {
        // 다른 날짜로 이동하기 전 현재 메모 저장
        CommitCurrentMemo();

        selectedDate = date;

        displayedMonth = new DateTime(
            date.Year,
            date.Month,
            1
        );

        RefreshCalendar();
        ShowSelectedMemo();

        messageText.text = "선택한 날짜의 메모를 작성해 주세요.";
    }

    private void ChangeMonth(int amount)
    {
        CommitCurrentMemo();

        displayedMonth = displayedMonth.AddMonths(amount);

        // 이동한 달의 1일 선택
        selectedDate = displayedMonth;

        RefreshCalendar();
        ShowSelectedMemo();

        messageText.text = "선택한 날짜의 메모를 작성해 주세요.";
    }

    private void GoToToday()
    {
        SelectDate(DateTime.Today);
    }

    private void ReturnToMain()
    {
        // 작성 중인 메모를 먼저 저장
        bool success = CommitCurrentMemo();

        if (!success)
        {
            messageText.text =
                "메모 저장에 실패해 이동하지 않았어요. 저장 상태를 확인해 주세요.";

            return;
        }

        // 실제 메인 화면 씬 이름으로 변경하세요.
        SceneManager.LoadScene("MainScene");
    }

    private void ShowSelectedMemo()
    {
        selectedDateText.text = selectedDate.ToString(
            "yyyy년 M월 d일 dddd",
            koreanCulture
        );

        string key = GetDateKey(selectedDate);

        suppressInputEvent = true;

        memoInput.text = notes.TryGetValue(key, out string memo)
            ? memo
            : "";

        suppressInputEvent = false;
    }

    // =========================
    // 메모 처리
    // =========================

    private void OnMemoChanged(string value)
    {
        if (suppressInputEvent)
        {
            return;
        }

        // 입력값은 우선 메모리에 반영
        UpdateCurrentMemoInMemory();

        messageText.text =
            "작성 중 · 저장 버튼을 누르거나 날짜를 이동하면 저장돼요.";

        RefreshCalendar();
    }

    private void UpdateCurrentMemoInMemory()
    {
        if (memoInput == null)
        {
            return;
        }

        string key = GetDateKey(selectedDate);
        string value = memoInput.text;

        if (string.IsNullOrWhiteSpace(value))
        {
            notes.Remove(key);
        }
        else
        {
            notes[key] = value;
        }
    }

    public void SaveSelectedMemo()
    {
        bool success = CommitCurrentMemo();

        RefreshCalendar();

        messageText.text = success
            ? "메모를 저장했어요."
            : "저장하지 못했어요. 저장 공간이나 콘솔을 확인해 주세요.";
    }

    public void DeleteSelectedMemo()
    {
        suppressInputEvent = true;
        memoInput.text = "";
        suppressInputEvent = false;

        notes.Remove(GetDateKey(selectedDate));

        bool success = SaveNotes();

        RefreshCalendar();

        messageText.text = success
            ? "선택한 날짜의 메모를 삭제했어요."
            : "화면에서는 삭제했지만 기기에 저장하지 못했어요.";
    }

    private bool CommitCurrentMemo()
    {
        UpdateCurrentMemoInMemory();
        return SaveNotes();
    }

    private static string GetDateKey(DateTime date)
    {
        return date.ToString(
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture
        );
    }

    // =========================
    // 기기 내부 저장 / 불러오기
    // =========================

    private bool SaveNotes()
    {
        if (!allowSave)
        {
            return false;
        }

        try
        {
            NoteSaveData data = new NoteSaveData();

            foreach (KeyValuePair<string, string> item in notes)
            {
                data.entries.Add(new NoteEntry
                {
                    date = item.Key,
                    memo = item.Value
                });
            }

            string json = JsonUtility.ToJson(data);

            PlayerPrefs.SetString(SaveKey, json);
            PlayerPrefs.Save();

            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError("메모 저장 실패: " + exception.Message);
            return false;
        }
    }

    private void LoadNotes()
    {
        notes.Clear();

        if (!PlayerPrefs.HasKey(SaveKey))
        {
            return;
        }

        try
        {
            string json = PlayerPrefs.GetString(SaveKey);

            NoteSaveData data =
                JsonUtility.FromJson<NoteSaveData>(json);

            if (data == null || data.entries == null)
            {
                throw new Exception("저장 데이터 형식이 올바르지 않습니다.");
            }

            foreach (NoteEntry entry in data.entries)
            {
                if (entry == null ||
                    string.IsNullOrEmpty(entry.date) ||
                    string.IsNullOrWhiteSpace(entry.memo))
                {
                    continue;
                }

                notes[entry.date] = entry.memo;
            }
        }
        catch (Exception exception)
        {
            // 읽기 실패한 원본을 빈 데이터로 덮어쓰지 않음
            allowSave = false;

            Debug.LogError(
                "메모 불러오기 실패: " + exception.Message
            );
        }
    }

    private void OnApplicationPause(bool pauseStatus)
    {
        if (pauseStatus && dataLoaded)
        {
            CommitCurrentMemo();
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus && dataLoaded)
        {
            CommitCurrentMemo();
        }
    }

    private void OnApplicationQuit()
    {
        if (dataLoaded)
        {
            CommitCurrentMemo();
        }
    }

    private void OnDestroy()
    {
        // 다른 씬으로 이동할 때도 저장
        if (dataLoaded)
        {
            CommitCurrentMemo();
        }
    }

    // =========================
    // 사용자 인터페이스 생성 도구
    // =========================

    private RectTransform CreateRect(
        string objectName,
        Transform parent,
        Vector2 anchorMin,
        Vector2 anchorMax
    )
    {
        GameObject obj = new GameObject(
            objectName,
            typeof(RectTransform)
        );

        RectTransform rect = obj.GetComponent<RectTransform>();

        rect.SetParent(parent, false);
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        return rect;
    }

    private Text CreateText(
        string objectName,
        Transform parent,
        string content,
        int fontSize,
        Vector2 anchorMin,
        Vector2 anchorMax
    )
    {
        RectTransform rect = CreateRect(
            objectName,
            parent,
            anchorMin,
            anchorMax
        );

        Text text = rect.gameObject.AddComponent<Text>();

        text.font = uiFont;
        text.text = content;
        text.fontSize = fontSize;
        text.color = normalTextColor;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        text.supportRichText = false;

        return text;
    }

    private Button CreateButton(
        string objectName,
        Transform parent,
        string label,
        Vector2 anchorMin,
        Vector2 anchorMax,
        UnityEngine.Events.UnityAction onClick
    )
    {
        RectTransform rect = CreateRect(
            objectName,
            parent,
            anchorMin,
            anchorMax
        );

        Image image = rect.gameObject.AddComponent<Image>();
        image.color = Color.white;

        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;

        // 선택 날짜의 배경색을 코드에서 직접 관리
        button.transition = Selectable.Transition.None;

        button.onClick.AddListener(onClick);

        CreateText(
            "Label",
            rect,
            label,
            32,
            Vector2.zero,
            Vector2.one
        );

        return button;
    }

    private InputField CreateMemoInput(
        Transform parent,
        Vector2 anchorMin,
        Vector2 anchorMax
    )
    {
        RectTransform rect = CreateRect(
            "MemoInput",
            parent,
            anchorMin,
            anchorMax
        );

        Image image = rect.gameObject.AddComponent<Image>();
        image.color = Color.white;

        InputField input = rect.gameObject.AddComponent<InputField>();

        input.targetGraphic = image;
        input.lineType = InputField.LineType.MultiLineNewline;
        input.contentType = InputField.ContentType.Standard;
        input.characterLimit = 2000;

        Text text = CreateText(
            "InputText",
            rect,
            "",
            32,
            Vector2.zero,
            Vector2.one
        );

        RectTransform textRect = text.rectTransform;
        textRect.offsetMin = new Vector2(24f, 20f);
        textRect.offsetMax = new Vector2(-24f, -20f);

        text.alignment = TextAnchor.UpperLeft;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;

        Text placeholder = CreateText(
            "Placeholder",
            rect,
            "이 날짜에 남길 메모를 입력하세요...",
            30,
            Vector2.zero,
            Vector2.one
        );

        placeholder.rectTransform.offsetMin = new Vector2(24f, 20f);
        placeholder.rectTransform.offsetMax = new Vector2(-24f, -20f);
        placeholder.alignment = TextAnchor.UpperLeft;
        placeholder.color = new Color32(155, 160, 170, 255);

        input.textComponent = text;
        input.placeholder = placeholder;

        return input;
    }
}

