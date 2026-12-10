using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace AdofaiLANOnline
{
    internal sealed class UiTour : MonoBehaviour
    {
        internal static bool Enabled
        {
            get { return Environment.GetEnvironmentVariable("LAN_UI_TOUR") == "1"; }
        }

        private static string Dir
        {
            get
            {
                string dir = Environment.GetEnvironmentVariable("LAN_UI_TOUR_DIR");
                if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Application.persistentDataPath, "ui-tour");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        private void Start()
        {
            StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            Directory.CreateDirectory(Dir);
            yield return new WaitForSecondsRealtime(6f);
            try
            {
                LobbyUI.Instance.OpenFromMenu();
            }
            catch (Exception e)
            {
                Plugin.Log("巡览打开大厅失败: " + e);
            }
            yield return new WaitForSecondsRealtime(1.6f);
            yield return Shot("01-main");
            if (!Click("创建房间")) Plugin.Log("巡览: 未找到「创建房间」");
            yield return new WaitForSecondsRealtime(1.2f);
            yield return Shot("02-create");
            if (!Click("取消")) Plugin.Log("巡览: 未找到「取消」");
            yield return new WaitForSecondsRealtime(0.8f);
            if (!Click("创建房间")) Plugin.Log("巡览: 未找到「创建房间」(2)");
            yield return new WaitForSecondsRealtime(1.0f);
            yield return Shot("03-create-again");
            yield return new WaitForSecondsRealtime(0.4f);
            Application.Quit();
        }

        private IEnumerator Shot(string name)
        {
            string path = Path.Combine(Dir, name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            yield return null;
            yield return null;
            yield return new WaitForSecondsRealtime(0.45f);
            Plugin.Log("巡览截图: " + path);
        }

        private static bool Click(string label)
        {
            var buttons = Resources.FindObjectsOfTypeAll<Button>();
            foreach (var button in buttons)
            {
                if (button == null || !button.isActiveAndEnabled) continue;
                var text = button.GetComponentInChildren<Text>();
                if (text == null) continue;
                if (text.text == null || text.text.IndexOf(label, StringComparison.Ordinal) < 0) continue;
                button.onClick.Invoke();
                return true;
            }
            return false;
        }
    }
}
