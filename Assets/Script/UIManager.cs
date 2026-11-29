using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
public class UIManager : MonoBehaviour
{
    public Button buttonCal;
    public Button buttonWeather;
    public Button buttonTT;
    public Button buttonTR;
    

    void Start() {
        buttonCal.onClick.AddListener(ButtonCal);
        buttonWeather.onClick.AddListener(ButtonWeather);
        buttonTT.onClick.AddListener(ButtonTT);
        buttonTR.onClick.AddListener(ButtonTR);
        
    }
    void ButtonCal() {
        SceneManager.LoadScene("Calender Scene");
    }
    void ButtonWeather() {
        SceneManager.LoadScene("Weather Scene");
    }
    void ButtonTT() {
        SceneManager.LoadScene("time Table Scene");
    }
    void ButtonTR() {
        SceneManager.LoadScene("Traffic Scene");
    }
    
}
