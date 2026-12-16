// A short notice in front of the player, used to explain why an environment did not load.
using System;
using TMPro;
using UnityEngine;

namespace CustomEnvironments.UI
{
    internal sealed class FloatingMessage : IDisposable
    {
        GameObject root;
        float remaining;

        public FloatingMessage(string text, bool problem, float seconds)
        {
            remaining = seconds;
            try
            {
                root = new GameObject("CustomEnvironmentsMessage");
                var canvas = root.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                var rect = (RectTransform)root.transform;
                rect.sizeDelta = new Vector2(200, 60);
                rect.position = new Vector3(0, 2.7f, 6f);
                rect.localScale = Vector3.one * 0.02f;

                var holder = new GameObject("Text", typeof(RectTransform));
                holder.transform.SetParent(rect, false);
                var label = holder.AddComponent<TextMeshProUGUI>();
                label.font = BeatSaberMarkupLanguage.BeatSaberUI.MainTextFont;
                label.text = text;
                label.richText = false;   // the text can contain names from downloaded files
                label.rectTransform.sizeDelta = new Vector2(200, 60);
                label.alignment = TextAlignmentOptions.Center;
#pragma warning disable CS0618 // the replacement does not exist on 1.40.8
                label.enableWordWrapping = true;
#pragma warning restore CS0618
                label.fontSize = 8;
                label.color = problem ? new Color(1f, 0.75f, 0.3f) : Color.white;
            }
            catch (Exception e)
            {
                Plugin.Log.Warn("Could not show a message (" + text + "): " + e.Message);
                Dispose();
            }
        }

        public void Tick()
        {
            if (root == null) return;
            remaining -= Time.deltaTime;
            if (remaining <= 0) Dispose();
        }

        public void Dispose()
        {
            if (root != null) UnityEngine.Object.Destroy(root);
            root = null;
        }
    }
}
