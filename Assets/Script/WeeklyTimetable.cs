using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 주간 시간표. 하루에 수업을 여러 개 넣을 수 있고, 수업마다 과목명·강의실·시작·종료 시각을 적습니다.
///
/// 저장은 두 군데에 합니다.
///  - v2 키: 과목별 상세 목록 (이 화면이 읽고 씁니다)
///  - v1 키: 요일별 "첫 수업 시작 / 마지막 수업 종료" 요약 (등교 알림, 교통 화면이 읽습니다)
/// v1 은 v2 에서 자동으로 만들어지므로 알림과 교통 화면은 고치지 않아도 그대로 동작합니다.
/// </summary>
public class WeeklyTimetable : MonoBehaviour
{
    [Header("한글 원본 글꼴 연결")]
    [SerializeField] private Font koreanFont;

    [Header("메인 화면 씬 이름")]
    [SerializeField] private string mainSceneName = "MainScene";

    // 알림·교통 화면이 읽는 요약 (요일별 첫/마지막)
    private const string SaveKey = "ConvenienceApp.WeeklyTimetable.v1";
    // 과목별 상세 목록
    private const string DetailKey = "ConvenienceApp.WeeklyTimetable.v2";

    // 표시·입력 범위: 08:00 ~ 21:00
    private const int StartMinute = 8 * 60;
    private const int EndMinute = 21 * 60;

    private readonly string[] dayNames =
    {
        "월", "화", "수", "목", "금", "토", "일"
    };

    private readonly Color[] dayColors =
    {
        new Color32(111, 155, 232, 255),
        new Color32(116, 183, 153, 255),
        new Color32(238, 177, 103, 255),
        new Color32(166, 142, 214, 255),
        new Color32(229, 137, 151, 255),
        new Color32(104, 182, 199, 255),
        new Color32(190, 164, 109, 255)
    };

    private Font uiFont;
    private DetailData data;
    private int selectedDay;
    private ClassEntry selected;   // 지금 수정 중인 수업 (null 이면 새 수업 추가)

    private Text selectedDayText;
    private Text messageText;

    private InputField nameInput;
    private InputField placeInput;
    private InputField startInput;
    private InputField endInput;

    private RectTransform blockLayer;

    private readonly Button[] dayButtons = new Button[7];

    private bool allowSave = true;

    // ───── 저장 형식 ─────

    [Serializable]
    private class ClassEntry
    {
        public int day;            // 월=0 … 일=6
        public string name;
        public string place;
        public int startMinute;
        public int endMinute;
    }

    [Serializable]
    private class DetailData
    {
        public List<ClassEntry> classes = new List<ClassEntry>();
    }

    // v1 요약 (MorningAlarmService, CommuteController 가 읽는 형식 그대로)
    [Serializable]
    private class DayRecord
    {
        public bool registered;
        public int firstMinute;
        public int lastMinute;
    }

    [Serializable]
    private class SummaryData
    {
        public DayRecord[] days = new DayRecord[7];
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
                "한글 표시를 위해 Korean Font에 한글 글꼴을 연결하세요."
            );
        }

        LoadData();
        BuildUI();

        // 월요일=0, 일요일=6
        SelectDay(((int)DateTime.Today.DayOfWeek + 6) % 7);

        if (!allowSave)
        {
            messageText.text =
                "저장 데이터를 읽지 못해 이번 실행에서는 저장하지 않아요.";
        }
    }

    // =========================
    // 화면 구성
    // =========================

    private void BuildUI()
    {
        EnsureEventSystem();

        GameObject canvasObject = new GameObject(
            "TimetableCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster)
        );

        canvasObject.transform.SetParent(transform, false);

        canvasObject.GetComponent<Canvas>().renderMode =
            RenderMode.ScreenSpaceOverlay;

        CanvasScaler scaler =
            canvasObject.GetComponent<CanvasScaler>();

        scaler.uiScaleMode =
            CanvasScaler.ScaleMode.ScaleWithScreenSize;

        scaler.referenceResolution = new Vector2(1080, 1920);
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform background = MakeRect(
            "Background",
            canvasObject.transform,
            0, 0, 1, 1
        );

        background.gameObject.AddComponent<Image>().color =
            new Color32(245, 246, 248, 255);

        MakeText(
            "Title", background, "나의 시간표",
            52, 0.05f, 0.89f, 0.69f, 0.95f
        );

        MakeButton(
            "Back", background, "돌아가기",
            0.74f, 0.895f, 0.95f, 0.945f,
            ReturnToMain
        );

        MakeText(
            "Guide", background,
            "요일을 고르고 수업을 추가하세요. 시간표의 수업을 누르면 수정할 수 있어요.",
            25, 0.04f, 0.85f, 0.96f, 0.885f
        );

        // 시간표 본문
        RectTransform grid = MakeRect(
            "Grid", background,
            0.12f, 0.35f, 0.96f, 0.79f
        );

        grid.gameObject.AddComponent<Image>().color = Color.white;

        // 요일 머리글
        for (int day = 0; day < 7; day++)
        {
            int capturedDay = day;

            float left = 0.12f + day * (0.84f / 7f);
            float right = 0.12f + (day + 1) * (0.84f / 7f);

            dayButtons[day] = MakeButton(
                "Day_" + day,
                background,
                dayNames[day],
                left, 0.795f, right, 0.835f,
                () => SelectDay(capturedDay)
            );
        }

        // 시간 눈금과 가로선: 1시간 간격으로 표시
        int firstHour = StartMinute / 60;
        int lastHour = EndMinute / 60;

        for (int hour = firstHour; hour <= lastHour; hour++)
        {
            float ratio =
                (hour * 60 - StartMinute) /
                (float)(EndMinute - StartMinute);

            float localY = 1f - ratio;
            float screenY = 0.79f - ratio * 0.44f;

            MakeText(
                "Hour_" + hour,
                background,
                hour.ToString("00") + ":00",
                21,
                0.005f, screenY - 0.009f,
                0.115f, screenY + 0.009f
            );

            RectTransform line = MakeRect(
                "Horizontal_" + hour,
                grid,
                0, localY, 1, localY
            );

            line.sizeDelta = new Vector2(0, 1);

            Image lineImage = line.gameObject.AddComponent<Image>();

            lineImage.color = new Color32(222, 226, 234, 255);
            lineImage.raycastTarget = false;
        }

        // 세로선
        for (int column = 0; column <= 7; column++)
        {
            float x = column / 7f;

            RectTransform line = MakeRect(
                "Vertical_" + column,
                grid,
                x, 0, x, 1
            );

            line.sizeDelta = new Vector2(1, 0);

            Image lineImage = line.gameObject.AddComponent<Image>();
            lineImage.color = new Color32(222, 226, 234, 255);
            lineImage.raycastTarget = false;
        }

        blockLayer = MakeRect(
            "Blocks", grid,
            0, 0, 1, 1
        );

        // ───── 입력 영역 ─────
        selectedDayText = MakeText(
            "SelectedDay", background, "",
            34, 0.05f, 0.288f, 0.95f, 0.328f
        );

        nameInput = MakeInput(
            "NameInput", background,
            "과목명",
            0.05f, 0.234f, 0.60f, 0.284f,
            false, 12
        );

        placeInput = MakeInput(
            "PlaceInput", background,
            "강의실(선택)",
            0.62f, 0.234f, 0.95f, 0.284f,
            false, 10
        );

        startInput = MakeInput(
            "StartInput", background,
            "시작 09:00",
            0.05f, 0.18f, 0.45f, 0.23f
        );

        MakeText(
            "Tilde", background, "~",
            34, 0.45f, 0.18f, 0.55f, 0.23f
        );

        endInput = MakeInput(
            "EndInput", background,
            "종료 10:30",
            0.55f, 0.18f, 0.95f, 0.23f
        );

        MakeButton(
            "Save", background, "저장",
            0.05f, 0.115f, 0.36f, 0.172f,
            SaveClass
        );

        MakeButton(
            "Delete", background, "삭제",
            0.38f, 0.115f, 0.64f, 0.172f,
            DeleteClass
        );

        MakeButton(
            "New", background, "새로 입력",
            0.66f, 0.115f, 0.95f, 0.172f,
            NewClass
        );

        messageText = MakeText(
            "Message", background,
            "24시간제로 입력하세요. 예: 09:30 (숫자 0930도 가능)",
            25, 0.04f, 0.045f, 0.96f, 0.108f
        );
    }

    // =========================
    // 선택 / 표시
    // =========================

    private void SelectDay(int day)
    {
        selectedDay = day;
        selected = null;
        ClearInputs();
        UpdateDayButtons();
        UpdateLabel();
        RefreshBlocks();

        if (messageText != null)
        {
            messageText.text =
                "수업 정보를 입력하고 '저장'을 눌러 주세요.";
        }
    }

    private void SelectClass(ClassEntry entry)
    {
        selected = entry;
        selectedDay = entry.day;

        nameInput.text = entry.name ?? "";
        placeInput.text = entry.place ?? "";
        startInput.text = FormatMinute(entry.startMinute);
        endInput.text = FormatMinute(entry.endMinute);

        UpdateDayButtons();
        UpdateLabel();
        RefreshBlocks();

        messageText.text =
            "고친 뒤 '저장'을 누르거나, '삭제'로 지울 수 있어요.";
    }

    private void ClearInputs()
    {
        nameInput.text = "";
        placeInput.text = "";
        startInput.text = "";
        endInput.text = "";
    }

    private void UpdateDayButtons()
    {
        for (int i = 0; i < dayButtons.Length; i++)
        {
            bool isSelected = i == selectedDay;

            dayButtons[i].GetComponent<Image>().color =
                isSelected ? dayColors[i] : Color.white;

            dayButtons[i].GetComponentInChildren<Text>().color =
                isSelected ? Color.white : new Color32(45, 50, 65, 255);
        }
    }

    private void UpdateLabel()
    {
        int count = 0;
        foreach (ClassEntry c in data.classes)
        {
            if (c.day == selectedDay) count++;
        }

        selectedDayText.text = selected != null
            ? dayNames[selectedDay] + "요일 · 수업 수정"
            : dayNames[selectedDay] + "요일 · 새 수업 추가 (이 날 " + count + "개)";
    }

    private void RefreshBlocks()
    {
        // 이전 블록은 즉시 숨긴 후 제거
        for (int i = blockLayer.childCount - 1; i >= 0; i--)
        {
            GameObject child = blockLayer.GetChild(i).gameObject;
            child.SetActive(false);
            Destroy(child);
        }

        float range = EndMinute - StartMinute;

        foreach (ClassEntry entry in data.classes)
        {
            // 표시 범위 밖으로 나간 부분은 잘라서 그림
            int from = Mathf.Max(entry.startMinute, StartMinute);
            int to = Mathf.Min(entry.endMinute, EndMinute);
            if (to <= from) continue;

            ClassEntry captured = entry;

            float left = entry.day / 7f;
            float right = (entry.day + 1) / 7f;

            float top = 1f - (from - StartMinute) / range;
            float bottom = 1f - (to - StartMinute) / range;

            string title = string.IsNullOrEmpty(entry.name) ? "수업" : entry.name;
            string label = (to - from) >= 90
                ? title + "\n" + FormatMinute(entry.startMinute) + "\n" + FormatMinute(entry.endMinute)
                : title;

            Button block = MakeButton(
                "Class_" + entry.day + "_" + entry.startMinute,
                blockLayer,
                label,
                left, bottom, right, top,
                () => SelectClass(captured)
            );

            Color color = ClassColor(title);
            if (captured == selected)
            {
                color = Color.Lerp(color, Color.black, 0.28f);
            }

            block.GetComponent<Image>().color = color;

            RectTransform rect = block.GetComponent<RectTransform>();

            // 위아래로 1px 띄워서 붙어 있는 수업이 구분되게 함
            rect.offsetMin = new Vector2(3, 1);
            rect.offsetMax = new Vector2(-3, -1);

            Text text = block.GetComponentInChildren<Text>();

            text.fontSize = 22;
            text.color = Color.white;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 9;
            text.resizeTextMaxSize = 22;
        }
    }

    // 같은 과목명은 항상 같은 색 (실행할 때마다 달라지지 않는 간단한 해시)
    private Color ClassColor(string name)
    {
        int hash = 17;
        foreach (char ch in name)
        {
            hash = unchecked(hash * 31 + ch);
        }

        int index = ((hash % dayColors.Length) + dayColors.Length) % dayColors.Length;
        return dayColors[index];
    }

    // =========================
    // 입력 및 저장
    // =========================

    private void NewClass()
    {
        selected = null;
        ClearInputs();
        UpdateLabel();
        RefreshBlocks();

        messageText.text =
            "새 수업을 입력하고 '저장'을 눌러 주세요.";
    }

    private void SaveClass()
    {
        if (!allowSave)
        {
            messageText.text =
                "기존 데이터를 읽지 못해 저장이 비활성화되어 있어요.";
            return;
        }

        if (!TryReadMinute(startInput.text, out int first) ||
            !TryReadMinute(endInput.text, out int last))
        {
            messageText.text =
                "시간 형식을 확인해 주세요. 예: 09:00 / 10:30";
            return;
        }

        if (first < StartMinute || last > EndMinute)
        {
            messageText.text =
                FormatMinute(StartMinute) + "~" + FormatMinute(EndMinute) +
                " 범위로 입력해 주세요.";
            return;
        }

        if (last <= first)
        {
            messageText.text =
                "종료 시간은 시작 시간보다 늦어야 해요.";
            return;
        }

        // 같은 요일의 다른 수업과 시간이 겹치는지 확인
        foreach (ClassEntry other in data.classes)
        {
            if (other == selected || other.day != selectedDay) continue;

            if (first < other.endMinute && last > other.startMinute)
            {
                string otherName = string.IsNullOrEmpty(other.name) ? "수업" : other.name;
                messageText.text =
                    "'" + otherName + "' (" + FormatMinute(other.startMinute) + "~" +
                    FormatMinute(other.endMinute) + ") 과 시간이 겹쳐요.";
                return;
            }
        }

        string name = nameInput.text.Trim();
        if (name.Length == 0) name = "수업";

        ClassEntry entry = new ClassEntry
        {
            day = selectedDay,
            name = name,
            place = placeInput.text.Trim(),
            startMinute = first,
            endMinute = last
        };

        List<ClassEntry> previous = new List<ClassEntry>(data.classes);

        int index = selected != null ? data.classes.IndexOf(selected) : -1;
        if (index >= 0) data.classes[index] = entry;
        else data.classes.Add(entry);

        SortClasses();

        if (!SaveDataToDevice())
        {
            data.classes = previous;

            messageText.text =
                "저장하지 못했어요. 저장 공간과 콘솔을 확인해 주세요.";
            return;
        }

        selected = entry;
        nameInput.text = entry.name;
        startInput.text = FormatMinute(first);
        endInput.text = FormatMinute(last);

        UpdateLabel();
        RefreshBlocks();

        messageText.text =
            dayNames[selectedDay] + "요일 '" + name + "' 수업을 저장했어요.";
    }

    private void DeleteClass()
    {
        if (!allowSave)
        {
            messageText.text =
                "기존 데이터를 읽지 못해 삭제할 수 없어요.";
            return;
        }

        if (selected == null)
        {
            messageText.text =
                "지울 수업을 시간표에서 눌러 선택해 주세요.";
            return;
        }

        List<ClassEntry> previous = new List<ClassEntry>(data.classes);
        data.classes.Remove(selected);

        if (!SaveDataToDevice())
        {
            data.classes = previous;
            messageText.text = "삭제 내용을 저장하지 못했어요.";
            return;
        }

        selected = null;
        ClearInputs();
        UpdateLabel();
        RefreshBlocks();

        messageText.text = "수업을 삭제했어요.";
    }

    private void SortClasses()
    {
        data.classes.Sort((a, b) =>
        {
            int byDay = a.day.CompareTo(b.day);
            return byDay != 0 ? byDay : a.startMinute.CompareTo(b.startMinute);
        });
    }

    private static bool TryReadMinute(string input, out int minute)
    {
        minute = 0;
        string value = input.Trim();

        // 모바일 숫자 키패드에는 ':' 가 없어서 "930", "0930", "9" 같은 숫자만 입력해도 읽도록 처리
        if (value.IndexOf(':') < 0)
        {
            string digits = "";
            foreach (char ch in value)
                if (ch >= '0' && ch <= '9') digits += ch;

            if (digits.Length == 0 || digits.Length > 4)
                return false;

            if (digits.Length <= 2)
                value = digits + ":00";
            else
                value = digits.Substring(0, digits.Length - 2) + ":" +
                        digits.Substring(digits.Length - 2);
        }

        if (value == "24:00")
        {
            minute = 24 * 60;
            return true;
        }

        string[] formats = { "H:mm", "HH:mm" };

        if (!DateTime.TryParseExact(
                value,
                formats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateTime parsed))
        {
            return false;
        }

        minute = parsed.Hour * 60 + parsed.Minute;
        return true;
    }

    private static string FormatMinute(int minute)
    {
        return (minute / 60).ToString("00") + ":" +
               (minute % 60).ToString("00");
    }

    // =========================
    // 불러오기 / 저장
    // =========================

    private void LoadData()
    {
        data = new DetailData();

        try
        {
            if (PlayerPrefs.HasKey(DetailKey))
            {
                // 새 형식(과목별)
                DetailData loaded = JsonUtility.FromJson<DetailData>(
                    PlayerPrefs.GetString(DetailKey)
                );

                if (loaded == null || loaded.classes == null)
                {
                    throw new Exception("저장 형식 오류");
                }

                foreach (ClassEntry c in loaded.classes)
                {
                    if (c == null ||
                        c.day < 0 || c.day > 6 ||
                        c.startMinute < 0 || c.endMinute > 24 * 60 ||
                        c.endMinute <= c.startMinute)
                    {
                        throw new Exception("저장된 수업 정보 오류");
                    }
                }

                data = loaded;
                SortClasses();
            }
            else if (PlayerPrefs.HasKey(SaveKey))
            {
                // 예전 형식(요일별 첫/마지막)을 수업 하나로 옮김
                MigrateFromSummary();
            }
        }
        catch (Exception exception)
        {
            // 손상된 데이터를 빈 데이터로 덮어쓰지 않음
            allowSave = false;
            data = new DetailData();

            Debug.LogError(
                "시간표 불러오기 실패: " + exception.Message
            );
        }
    }

    private void MigrateFromSummary()
    {
        SummaryData old = JsonUtility.FromJson<SummaryData>(
            PlayerPrefs.GetString(SaveKey)
        );

        if (old == null || old.days == null || old.days.Length != 7)
        {
            throw new Exception("이전 시간표 형식 오류");
        }

        for (int day = 0; day < 7; day++)
        {
            DayRecord record = old.days[day];

            if (record == null || !record.registered) continue;
            if (record.firstMinute < 0 || record.lastMinute > 24 * 60 ||
                record.lastMinute <= record.firstMinute) continue;

            data.classes.Add(new ClassEntry
            {
                day = day,
                name = "수업",
                place = "",
                startMinute = record.firstMinute,
                endMinute = record.lastMinute
            });
        }
    }

    // 상세(v2)와 요약(v1)을 함께 저장하고 등교 알림을 다시 예약
    private bool SaveDataToDevice()
    {
        try
        {
            PlayerPrefs.SetString(
                DetailKey,
                JsonUtility.ToJson(data)
            );

            PlayerPrefs.SetString(
                SaveKey,
                JsonUtility.ToJson(BuildSummary())
            );

            PlayerPrefs.Save();

            // 시간표가 바뀌었으니 등교 알림을 새로 예약
            MorningAlarmService.RequestReschedule();
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "시간표 저장 실패: " + exception.Message
            );

            return false;
        }
    }

    // 요일마다: 가장 이른 수업 시작 ~ 가장 늦은 수업 종료
    private SummaryData BuildSummary()
    {
        SummaryData summary = new SummaryData();

        for (int day = 0; day < 7; day++)
        {
            summary.days[day] = new DayRecord();
        }

        foreach (ClassEntry c in data.classes)
        {
            DayRecord record = summary.days[c.day];

            if (!record.registered)
            {
                record.registered = true;
                record.firstMinute = c.startMinute;
                record.lastMinute = c.endMinute;
            }
            else
            {
                record.firstMinute = Mathf.Min(record.firstMinute, c.startMinute);
                record.lastMinute = Mathf.Max(record.lastMinute, c.endMinute);
            }
        }

        return summary;
    }

    private void ReturnToMain()
    {
        if (!Application.CanStreamedLevelBeLoaded(mainSceneName))
        {
            messageText.text =
                "메인 씬 이름과 빌드 씬 목록을 확인해 주세요.";
            return;
        }

        SceneManager.LoadScene(mainSceneName);
    }

    // =========================
    // 화면 생성 도구
    // =========================

    private void EnsureEventSystem()
    {
        if (EventSystem.current != null)
        {
            return;
        }

        GameObject obj = new GameObject("TimetableEventSystem");
        obj.transform.SetParent(transform, false);
        obj.AddComponent<EventSystem>();

#if ENABLE_INPUT_SYSTEM
        obj.AddComponent<
            UnityEngine.InputSystem.UI.InputSystemUIInputModule
        >();
#else
        obj.AddComponent<StandaloneInputModule>();
#endif
    }

    private RectTransform MakeRect(
        string objectName,
        Transform parent,
        float left, float bottom,
        float right, float top
    )
    {
        GameObject obj = new GameObject(
            objectName,
            typeof(RectTransform)
        );

        RectTransform rect = obj.GetComponent<RectTransform>();

        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(left, bottom);
        rect.anchorMax = new Vector2(right, top);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        return rect;
    }

    private Text MakeText(
        string objectName,
        Transform parent,
        string content,
        int size,
        float left, float bottom,
        float right, float top
    )
    {
        RectTransform rect = MakeRect(
            objectName, parent,
            left, bottom, right, top
        );

        Text text = rect.gameObject.AddComponent<Text>();

        text.font = uiFont;
        text.text = content;
        text.fontSize = size;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = new Color32(45, 50, 65, 255);
        text.raycastTarget = false;
        text.supportRichText = false;

        return text;
    }

    private Button MakeButton(
        string objectName,
        Transform parent,
        string content,
        float left, float bottom,
        float right, float top,
        UnityEngine.Events.UnityAction action
    )
    {
        RectTransform rect = MakeRect(
            objectName, parent,
            left, bottom, right, top
        );

        Image image = rect.gameObject.AddComponent<Image>();
        image.color = Color.white;

        Button button = rect.gameObject.AddComponent<Button>();

        button.targetGraphic = image;
        button.transition = Selectable.Transition.None;
        button.onClick.AddListener(action);

        MakeText(
            "Label", rect, content, 30,
            0, 0, 1, 1
        );

        return button;
    }

    // timeFormat 이 true 면 시각(HH:mm) 입력칸, false 면 일반 글자 입력칸(과목명·강의실)
    private InputField MakeInput(
        string objectName,
        Transform parent,
        string hint,
        float left, float bottom,
        float right, float top,
        bool timeFormat = true,
        int characterLimit = 5
    )
    {
        RectTransform rect = MakeRect(
            objectName, parent,
            left, bottom, right, top
        );

        Image image = rect.gameObject.AddComponent<Image>();
        image.color = Color.white;

        InputField input = rect.gameObject.AddComponent<InputField>();

        input.targetGraphic = image;
        input.lineType = InputField.LineType.SingleLine;
        input.characterLimit = characterLimit;

        // 일반 키보드 사용 (숫자 키패드에는 ':' 가 없는 기기가 많음)
        input.keyboardType = TouchScreenKeyboardType.Default;

        if (timeFormat)
        {
            // 숫자와 ':' 만 입력되고, ':' 없이 숫자 3개째를 치면 자동으로 "09:3" 처럼 ':' 가 들어갑니다.
            input.onValueChanged.AddListener(delegate (string raw)
            {
                string cleaned = "";
                bool hasColon = false;
                foreach (char ch in raw)
                {
                    if (ch >= '0' && ch <= '9') cleaned += ch;
                    else if ((ch == ':' || ch == ';' || ch == '.') && !hasColon && cleaned.Length > 0)
                    {
                        cleaned += ':';
                        hasColon = true;
                    }
                }

                if (!hasColon && cleaned.Length >= 3)
                    cleaned = cleaned.Substring(0, 2) + ":" + cleaned.Substring(2);

                if (cleaned.Length > 5) cleaned = cleaned.Substring(0, 5);

                if (cleaned != raw)
                {
                    input.SetTextWithoutNotify(cleaned);
                    input.caretPosition = cleaned.Length;
                }
            });
        }

        Text text = MakeText(
            "InputText", rect, "", 34,
            0, 0, 1, 1
        );

        text.rectTransform.offsetMin = new Vector2(15, 5);
        text.rectTransform.offsetMax = new Vector2(-15, -5);

        Text placeholder = MakeText(
            "Placeholder", rect, hint, 29,
            0, 0, 1, 1
        );

        placeholder.color = new Color32(155, 160, 170, 255);

        input.textComponent = text;
        input.placeholder = placeholder;

        return input;
    }
}
