#if UNITY_ANDROID
using System.IO;
using System.Xml;
using UnityEditor.Android;
using UnityEngine;

/// <summary>
/// 안드로이드 빌드 때 알람(Assets/Plugins/Android/HaruAlarm*.java)에 필요한 항목을
/// 생성된 gradle 프로젝트(unityLibrary)의 AndroidManifest.xml 에 추가합니다.
/// 프로젝트의 기존 매니페스트 파일은 만들거나 바꾸지 않습니다.
/// </summary>
public class HaruAlarmManifestInjector : IPostGenerateGradleAndroidProject
{
    const string AndroidNs = "http://schemas.android.com/apk/res/android";

    // 알림 패키지(callbackOrder 0) 다음에 실행
    public int callbackOrder { get { return 100; } }

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        string manifestPath = Path.Combine(path, "src", "main", "AndroidManifest.xml");
        if (!File.Exists(manifestPath))
        {
            Debug.LogError("[HaruAlarm] AndroidManifest.xml 을 찾지 못했어요: " + manifestPath);
            return;
        }

        var doc = new XmlDocument();
        doc.Load(manifestPath);
        XmlElement manifest = doc.DocumentElement;
        XmlElement app = manifest["application"];
        if (app == null)
        {
            app = doc.CreateElement("application");
            manifest.AppendChild(app);
        }

        // 권한 (이미 있으면 건너뜀)
        Permission(doc, manifest, "android.permission.POST_NOTIFICATIONS");
        Permission(doc, manifest, "android.permission.RECEIVE_BOOT_COMPLETED");
        Permission(doc, manifest, "android.permission.USE_EXACT_ALARM");          // Android 13+ 정확한 알람 (사용자 허락 불필요)
        Permission(doc, manifest, "android.permission.USE_FULL_SCREEN_INTENT");   // 잠금 화면 위 알람 화면
        Permission(doc, manifest, "android.permission.VIBRATE");
        Permission(doc, manifest, "android.permission.WAKE_LOCK");

        // 알람 수신기
        if (!HasComponent(app, "receiver", "com.haru.alarm.HaruAlarmReceiver"))
        {
            XmlElement r = doc.CreateElement("receiver");
            r.SetAttribute("name", AndroidNs, "com.haru.alarm.HaruAlarmReceiver");
            r.SetAttribute("exported", AndroidNs, "false");
            XmlElement filter = doc.CreateElement("intent-filter");
            foreach (string a in new[]
            {
                "android.intent.action.BOOT_COMPLETED",
                "android.intent.action.QUICKBOOT_POWERON",
                "android.intent.action.MY_PACKAGE_REPLACED",
                "android.intent.action.TIME_SET",
                "android.intent.action.TIMEZONE_CHANGED",
                "android.app.action.SCHEDULE_EXACT_ALARM_PERMISSION_STATE_CHANGED"
            })
            {
                XmlElement action = doc.CreateElement("action");
                action.SetAttribute("name", AndroidNs, a);
                filter.AppendChild(action);
            }
            r.AppendChild(filter);
            app.AppendChild(r);
        }

        // 잠금 화면 위 알람 화면 (Unity 화면과 다른 작업으로 열림)
        if (!HasComponent(app, "activity", "com.haru.alarm.HaruAlarmActivity"))
        {
            XmlElement act = doc.CreateElement("activity");
            act.SetAttribute("name", AndroidNs, "com.haru.alarm.HaruAlarmActivity");
            act.SetAttribute("exported", AndroidNs, "false");
            act.SetAttribute("theme", AndroidNs, "@android:style/Theme.DeviceDefault.NoActionBar");
            act.SetAttribute("showWhenLocked", AndroidNs, "true");
            act.SetAttribute("turnScreenOn", AndroidNs, "true");
            act.SetAttribute("excludeFromRecents", AndroidNs, "true");
            act.SetAttribute("taskAffinity", AndroidNs, "");
            act.SetAttribute("launchMode", AndroidNs, "singleInstance");
            app.AppendChild(act);
        }

        doc.Save(manifestPath);
        Debug.Log("[HaruAlarm] AndroidManifest 에 알람 항목을 추가했어요.");
    }

    static void Permission(XmlDocument doc, XmlElement manifest, string name)
    {
        foreach (XmlNode n in manifest.ChildNodes)
        {
            var e = n as XmlElement;
            if (e != null && e.Name == "uses-permission" && e.GetAttribute("name", AndroidNs) == name) return;
        }
        XmlElement p = doc.CreateElement("uses-permission");
        p.SetAttribute("name", AndroidNs, name);
        // <application> 보다 앞에 두는 것이 관례
        XmlElement app = manifest["application"];
        if (app != null) manifest.InsertBefore(p, app);
        else manifest.AppendChild(p);
    }

    static bool HasComponent(XmlElement app, string tag, string name)
    {
        foreach (XmlNode n in app.ChildNodes)
        {
            var e = n as XmlElement;
            if (e != null && e.Name == tag && e.GetAttribute("name", AndroidNs) == name) return true;
        }
        return false;
    }
}
#endif
