// The mod's section in the vanilla Environment settings panel, and the browser it opens.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.Components;
using CustomEnvironments.Core;
using CustomEnvironments.Game;
using HarmonyLib;
using HMUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zenject;

namespace CustomEnvironments.UI
{
    internal sealed class EnvironmentMenu : IInitializable, ITickable, IDisposable, INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        readonly GameplaySetupViewController gameplaySetup;
        readonly StandardLevelDetailViewController levelDetail;

        GameObject panel;
        bool parsed, failed;
        string statusKey;
        float nextCheck;
        int selectedRow = -1;
        string note;
        string currentLevelId;

        [UIComponent("status")] TextMeshProUGUI status;
        [UIComponent("detail")] TextMeshProUGUI detail;
        [UIComponent("env-list")] CustomListTableData list;
        [UIComponent("browser")] ModalView browser;
        [UIComponent("use-button")] Button useButton;
        [UIComponent("enable-button")] Button enableButton;
        [UIComponent("preview-button")] Button previewButton;

        static Library Library => Session.Library;

        public EnvironmentMenu(GameplaySetupViewController gameplaySetup, StandardLevelDetailViewController levelDetail)
        {
            this.gameplaySetup = gameplaySetup;
            this.levelDetail = levelDetail;
        }

        public void Initialize()
        {
            var controller = AccessTools.Field(typeof(GameplaySetupViewController), "_environmentOverrideSettingsPanelController")
                ?.GetValue(gameplaySetup) as UnityEngine.Component;
            if (controller == null) Plugin.Log.Error("The Environment settings panel was not found; the mod's menu is unavailable.");
            else panel = controller.gameObject;
        }

        public void Dispose() => EnvironmentPreview.Stop();

        public void Tick()
        {
            if (panel == null || failed || !panel.activeInHierarchy) return;
            if (!parsed) Build();
            if (!parsed || Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 0.5f;
            UpdateStatus();
        }

        void Build()
        {
            try
            {
                BSMLParser.Instance.Parse(
                    Utilities.GetResourceContent(Assembly.GetExecutingAssembly(), "CustomEnvironments.section.bsml"), panel, this);
                parsed = true;
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Log.Error("Could not build the Custom Environments menu: " + e);
            }
        }

        // ---- status line ----

        bool TryGetLevel(out BeatmapLevel level, out BeatmapKey key)
        {
            level = levelDetail != null ? levelDetail.beatmapLevel : null;
            key = default;
            if (level == null) return false;
            key = levelDetail.beatmapKey;
            return Compat.CharacteristicName(key) != null;
        }

        void UpdateStatus()
        {
            try
            {
                var hasLevel = TryGetLevel(out var level, out var key);
                currentLevelId = hasLevel ? level.levelID : null;
                var newKey = hasLevel ? level.levelID + "|" + Compat.CharacteristicName(key) + "|" + key.difficulty : "";
                if (newKey == statusKey) return;
                statusKey = newKey;

                if (!Library.Settings.Enabled) { status.text = "Turned off"; return; }
                if (!hasLevel)
                {
                    ShowSkip = false;
                    NotifyToggles();
                    status.text = Library.Installed.Count(e => e.Error == null) + " environments installed";
                    return;
                }
                var selection = Session.Resolve(level, Compat.CharacteristicName(key), key.difficulty.ToString());
                ShowSkip = Library.Settings.AllowMapEnvironments && (Library.IsMapDisabled(level.levelID)
                           || Session.AsksForEnvironment(level, Compat.CharacteristicName(key), key.difficulty.ToString()));
                NotifyToggles();
                status.text = selection.Message != null
                    ? "<color=#ffbf4d>" + Clean(selection.Message) + "</color>"
                    : "This level: " + Clean(selection.Status);
            }
            catch (Exception e)
            {
                Plugin.Log.Warn("Could not work out the level's environment: " + e);
                status.text = "See the log for an environment problem";
            }
        }

        // Names come from downloaded files: keep them from being read as rich-text tags.
        static string Clean(string text) => (text ?? "").Replace("<", "‹").Replace(">", "›");

        void Changed()
        {
            statusKey = null;
            nextCheck = 0;
        }

        // ---- browser ----

        [UIAction("browse")]
        void Browse()
        {
            note = Library.ConfigWarning;
            Fill();
            browser.Show(true, true, null);
            NotifyToggles();
        }

        [UIAction("close")]
        void Close() => browser.Hide(true, null);

        InstalledEnvironment Selected =>
            selectedRow >= 0 && selectedRow < Library.Installed.Count ? Library.Installed[selectedRow] : null;

        void Fill()
        {
            var rows = new List<CustomListTableData.CustomCellInfo>();
            foreach (var e in Library.Installed)
            {
                var state = e.Error != null ? "broken" : !Library.IsEnabled(e.Id) ? "disabled"
                    : Library.Settings.SelectedEnvironment == e.Id ? "your pick" : e.Author;
                rows.Add(new CustomListTableData.CustomCellInfo(Clean(e.Name), Clean(state), null));
            }
            list.Data = rows;
            list.TableView.ReloadData();
            if (selectedRow >= rows.Count) selectedRow = -1;
            if (selectedRow < 0 && rows.Count > 0)
            {
                var pick = Library.Installed.FindIndex(e => e.Id == Library.Settings.SelectedEnvironment);
                selectedRow = Math.Max(0, pick);
            }
            if (selectedRow >= 0) list.TableView.SelectCellWithIdx(selectedRow, false);
            ShowDetail();
        }

        [UIAction("env-selected")]
        void EnvironmentSelected(TableView table, int row)
        {
            selectedRow = row;
            note = null;
            ShowDetail();
        }

        void ShowDetail()
        {
            // A toggle in the markup reports its starting value while the page is still being built.
            if (detail == null || useButton == null || enableButton == null || previewButton == null) return;
            var e = Selected;
            var text = e == null
                ? "Nothing installed yet.\nPut .bsenv files in\nBeat Saber/CustomEnvironments/Environments\nand press Reload files."
                : "<b>" + Clean(e.Name) + "</b>  " + Clean(e.Version) + "\n" + (e.Author.Length > 0 ? "by " + Clean(e.Author) + "\n" : "")
                  + (e.Error != null ? "<color=#ffbf4d>" + Clean(e.Error) + "</color>" : Clean(e.Description));
            if (!string.IsNullOrEmpty(note)) text += "\n<color=#ffbf4d>" + Clean(note) + "</color>";
            detail.text = text;

            var usable = e != null && e.Error == null;
            useButton.interactable = usable && Library.IsEnabled(e.Id);
            enableButton.interactable = usable;
            previewButton.interactable = usable || EnvironmentPreview.Running;
            SetText(useButton, usable && Library.Settings.SelectedEnvironment == e.Id && Library.Settings.UseSelectedEnvironment ? "In use" : "Use");
            SetText(enableButton, !usable || Library.IsEnabled(e.Id) ? "Disable" : "Enable");
            SetText(previewButton, EnvironmentPreview.Running ? "Stop preview" : "Preview");
        }

        static void SetText(Button button, string text)
        {
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            if (label != null) label.text = text;
        }

        void Guard(Action action)
        {
            note = null;
            try { action(); }
            catch (Exception e)
            {
                note = e.Message;
                Plugin.Log.Warn(e.ToString());
            }
        }

        [UIAction("use")]
        void Use()
        {
            Guard(() =>
            {
                if (Selected == null) return;
                Library.Settings.SelectedEnvironment = Selected.Id;
                Library.Settings.UseSelectedEnvironment = true;
                Library.Save();
                Changed();
            });
            Fill();
            NotifyToggles();
        }

        [UIAction("toggle-enabled")]
        void ToggleEnabled()
        {
            Guard(() =>
            {
                if (Selected == null) return;
                Library.SetEnabled(Selected.Id, !Library.IsEnabled(Selected.Id));
                Changed();
            });
            Fill();
        }

        [UIAction("preview")]
        void Preview()
        {
            Guard(() =>
            {
                if (EnvironmentPreview.Running) { EnvironmentPreview.Stop(); return; }
                if (Selected == null) return;
                // Read from disk every time so creators see their latest edits.
                var loaded = EnvironmentLoader.Load(Selected.Path, Library.AssetsFolder);
                foreach (var p in loaded.Problems.All) Plugin.Log.Warn(Selected.Name + ": " + p);
                if (!loaded.Ok) { note = loaded.Problems.FirstError; return; }
                EnvironmentPreview.Show(loaded);
                note = loaded.Problems.All.Count > 0 ? loaded.Problems.All[0].ToString() : null;
            });
            ShowDetail();
        }

        [UIAction("preview-level")]
        void PreviewLevel()
        {
            Guard(() =>
            {
                EnvironmentPreview.Stop();
                if (!TryGetLevel(out var level, out var key)) { note = "Select a level first."; return; }
                var selection = Session.Resolve(level, Compat.CharacteristicName(key), key.difficulty.ToString());
                if (selection.Environment == null) { note = selection.Message ?? "This level uses a vanilla environment."; return; }
                EnvironmentPreview.Show(selection.Environment, selection.MapEvents, level.beatsPerMinute);
                note = selection.Message;
            });
            ShowDetail();
        }

        [UIAction("page-up")]
        void PageUp() => Scroll(-1);

        [UIAction("page-down")]
        void PageDown() => Scroll(1);

        void Scroll(int direction)
        {
            var count = Library.Installed.Count;
            if (count == 0) return;
            selectedRow = Math.Max(0, Math.Min(count - 1, selectedRow + direction * 4));
            list.TableView.SelectCellWithIdx(selectedRow, false);
            list.TableView.ScrollToCellWithIdx(selectedRow, TableView.ScrollPositionType.Center, true);
            ShowDetail();
        }

        [UIAction("reload")]
        void Reload()
        {
            Guard(() =>
            {
                EnvironmentPreview.Stop();
                Library.Refresh();
                note = Library.ConfigWarning ?? "Reloaded: " + Library.Installed.Count + " found.";
                Changed();
            });
            Fill();
            NotifyToggles();
        }

        // ---- toggles ----

        [UIValue("map-environments")]
        bool MapEnvironments => Library.Settings.AllowMapEnvironments;

        [UIValue("use-selected")]
        bool UseSelected => Library.Settings.UseSelectedEnvironment;

        [UIValue("show-skip")]
        bool ShowSkip { get; set; }

        [UIValue("skip-map")]
        bool SkipMap => currentLevelId != null && Library.IsMapDisabled(currentLevelId);

        [UIAction("set-skip-map")]
        void SetSkipMap(bool value) => Store(() => Library.SetMapDisabled(currentLevelId, value));

        [UIValue("mod-enabled")]
        bool ModEnabled => Library.Settings.Enabled;

        [UIAction("set-map-environments")]
        void SetMapEnvironments(bool value) => Store(() => Library.Settings.AllowMapEnvironments = value);

        [UIAction("set-use-selected")]
        void SetUseSelected(bool value) => Store(() => Library.Settings.UseSelectedEnvironment = value);

        [UIAction("set-mod-enabled")]
        void SetModEnabled(bool value) => Store(() => Library.Settings.Enabled = value);

        void Store(Action change)
        {
            Guard(() =>
            {
                change();
                Library.Save();
                Changed();
            });
            ShowDetail();
        }

        void NotifyToggles()
        {
            foreach (var name in new[] { nameof(MapEnvironments), nameof(UseSelected), nameof(ModEnabled), nameof(ShowSkip), nameof(SkipMap) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
