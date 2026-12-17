using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRALAN.UI
{
    [HarmonyPatch(typeof(MainMenuAgony), "Start")]
    public static class MainMenuPatch
    {
        private static void Postfix()
        {
            TryInjectPlayLanButton();
        }

        public static void TryInjectPlayLanButton()
        {
            if (GameObject.Find("PlayLanButton") != null) return;

            var buttons = Object.FindObjectsOfType<Button>(true);
            Button playBtn = null;
            Button optionsBtn = null;

            foreach (var b in buttons)
            {
                if (b == null || b.gameObject == null) continue;
                string label = GetButtonText(b).Trim().ToUpperInvariant();
                if (label == "PLAY") playBtn = b;
                else if (label == "OPTIONS") optionsBtn = b;
            }

            if (playBtn == null)
            {
                Plugin.Log?.LogWarning("Could not find 'PLAY' button in Main Menu to clone for PLAY LAN.");
                return;
            }

            // Clone OPTIONS if available (so it starts unhighlighted with black fill + white border), else PLAY
            Button templateBtn = (optionsBtn != null && optionsBtn.transform.parent == playBtn.transform.parent)
                ? optionsBtn
                : playBtn;

            var parent = playBtn.transform.parent;
            var clone = Object.Instantiate(templateBtn.gameObject, parent);
            clone.name = "PlayLanButton";
            clone.SetActive(true);

            SetButtonText(clone, "PLAY LAN");

            var newBtn = clone.GetComponent<Button>();
            if (newBtn != null)
            {
                newBtn.onClick = new Button.ButtonClickedEvent();
                newBtn.onClick.AddListener(() =>
                {
                    LanMenuUI.Instance?.Open();
                });
            }

            var layout = parent.GetComponent<LayoutGroup>();
            if (layout != null)
            {
                clone.transform.SetSiblingIndex(playBtn.transform.GetSiblingIndex() + 1);
                if (parent is RectTransform prt)
                    LayoutRebuilder.ForceRebuildLayoutImmediate(prt);
            }
            else
            {
                var rtPlay = playBtn.GetComponent<RectTransform>();
                var rtClone = clone.GetComponent<RectTransform>();
                if (rtPlay != null && rtClone != null)
                {
                    // Gather only actual Button siblings in this container
                    var siblingBtns = new List<RectTransform>();
                    for (int i = 0; i < parent.childCount; i++)
                    {
                        var child = parent.GetChild(i);
                        if (child == clone.transform) continue;
                        if (child.GetComponent<Button>() == null) continue;
                        var rt = child.GetComponent<RectTransform>();
                        if (rt != null) siblingBtns.Add(rt);
                    }

                    // Compute exact vertical pitch between PLAY and the next button below it (e.g. OPTIONS)
                    float pitch = rtPlay.rect.height + 10f;
                    var belowPlay = siblingBtns
                        .Where(r => r != rtPlay && r.anchoredPosition.y < rtPlay.anchoredPosition.y - 5f)
                        .OrderByDescending(r => r.anchoredPosition.y)
                        .ToList();

                    if (belowPlay.Count > 0)
                    {
                        float measured = rtPlay.anchoredPosition.y - belowPlay[0].anchoredPosition.y;
                        if (measured >= rtPlay.rect.height * 0.9f)
                            pitch = measured;
                    }

                    // Shift all buttons below PLAY down by pitch
                    foreach (var rt in belowPlay)
                    {
                        rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, rt.anchoredPosition.y - pitch);
                    }

                    // Place PLAY LAN right below PLAY
                    rtClone.anchoredPosition = new Vector2(rtPlay.anchoredPosition.x, rtPlay.anchoredPosition.y - pitch);
                    clone.transform.SetSiblingIndex(playBtn.transform.GetSiblingIndex() + 1);
                }
            }

            Plugin.Log?.LogInfo("Injected 'PLAY LAN' button into Main Menu.");
        }

        private static string GetButtonText(Button b)
        {
            var tmp = b.GetComponentInChildren<TMP_Text>(true);
            if (tmp != null) return tmp.text ?? "";
            var txt = b.GetComponentInChildren<Text>(true);
            if (txt != null) return txt.text ?? "";
            return "";
        }

        private static void SetButtonText(GameObject go, string text)
        {
            foreach (var tmp in go.GetComponentsInChildren<TMP_Text>(true))
                tmp.text = text;
            foreach (var txt in go.GetComponentsInChildren<Text>(true))
                txt.text = text;
        }
    }
}