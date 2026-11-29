using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class BManager : MonoBehaviour

{
    public Button buttonB;
    // Start is called before the first frame update
    void Start()
    {
        buttonB.onClick.AddListener(ButtonB);
    }
    void ButtonB()
    {
        SceneManager.LoadScene("MainScene");
    }
    // Update is called once per frame
    void Update()
    {
        
    }
}
