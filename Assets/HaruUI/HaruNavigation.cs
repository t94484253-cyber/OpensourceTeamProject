using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

// 화면 전환 시제품. 시간표 저장, 날씨 요청, 실제 기기 알림 기능은 포함하지 않습니다.
public class HaruNavigation : MonoBehaviour
{
   
    public GameObject[] pages;
    public Image[] tabIcons;
    public Text[] tabLabels;
    public Text notificationLabel;
    private bool notificationPreview = true;
    public void OpenPage(int index)
    {
        if (pages.Length == 0)
        {
            SceneManager.LoadScene("MainScene");
        }
        else if (pages.Length == 1)
        {
            SceneManager.LoadScene("time Table Scene");
        }

            for (int i = 0; i < pages.Length; i++)
            {
                if (pages[i]) pages[i].SetActive(i == index);
                Color color = i == index ? new Color32(40, 118, 95, 255) : new Color32(117, 129, 127, 255);
                if (i < tabIcons.Length && tabIcons[i]) tabIcons[i].color = color;
                if (i < tabLabels.Length && tabLabels[i]) tabLabels[i].color = color;
            }
    }
    public void ToggleNotificationPreview()
    {
        notificationPreview=!notificationPreview;
        if(notificationLabel) notificationLabel.text=notificationPreview ? "출발 알림 켜짐 · 시제품" : "출발 알림 꺼짐 · 시제품";
    }
}
