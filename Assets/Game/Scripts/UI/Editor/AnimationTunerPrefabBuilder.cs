using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace junklite.EditorTools
{
    /// <summary>
    /// One-time authoring step: builds the Animation Tuner panel prefab (panel shell plus slider,
    /// checkbox and section-header row templates) so its look can then be edited in the Inspector.
    /// The runtime script only binds data to this prefab; nothing is laid out in code at runtime.
    /// </summary>
    public static class AnimationTunerPrefabBuilder
    {
        private const string MenuPath = "Tools/JunkLite/Dev/Create Animation Tuner Prefab";

        private static readonly Color PanelColor = new(0.035f, 0.045f, 0.085f, 0.95f);
        private static readonly Color CardColor = new(0.075f, 0.1f, 0.16f, 1f);
        private static readonly Color FieldColor = new(0.12f, 0.16f, 0.24f, 1f);
        private static readonly Color Accent = new(0.24f, 0.91f, 0.98f, 1f);
        private static readonly Color AccentSoft = new(0.24f, 0.91f, 0.98f, 0.14f);
        private static readonly Color Paper = new(0.9f, 0.94f, 1f, 1f);
        private static readonly Color Muted = new(0.56f, 0.64f, 0.76f, 1f);
        private static readonly Color Warning = new(1f, 0.76f, 0.28f, 1f);
        private static readonly Color Danger = new(1f, 0.47f, 0.47f, 1f);
        private static readonly Color Ink = new(0.03f, 0.05f, 0.09f, 1f);

        private const float TitleSize = 30f;
        private const float BodySize = 15f;
        private const float SmallSize = 13f;
        private const float ControlHeight = 30f;

        private static DefaultControls.Resources uiResources;
        private static TMP_DefaultControls.Resources tmpResources;

        [MenuItem(MenuPath, true)]
        private static bool CanCreate() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem(MenuPath)]
        private static void Create()
        {
            string path = AnimationTunerPanel.PrefabPath;
            if (File.Exists(path) && !EditorUtility.DisplayDialog("Animation Tuner",
                    $"{path} already exists. Rebuild it? Any style edits made to it will be lost.",
                    "Rebuild", "Cancel"))
                return;

            LoadResources();
            Scene preview = EditorSceneManager.NewPreviewScene();
            try
            {
                GameObject root = Build(preview);
                EnsureFolder(Path.GetDirectoryName(path)?.Replace('\\', '/'));
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
                if (!success)
                {
                    Debug.LogError($"[AnimationTuner] Couldn't save {path}.");
                    return;
                }
                EditorGUIUtility.PingObject(saved);
                Debug.Log($"[AnimationTuner] Built {path}. Press F8 in Play Mode to open it.");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        private static GameObject Build(Scene scene)
        {
            var root = new GameObject("Animation Tuner", typeof(RectTransform));
            SceneManager.MoveGameObjectToScene(root, scene);
            root.layer = LayerMask.NameToLayer("UI");

            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 8900; // under the F10 dev console (9000)
            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();
            AnimationTunerPanel panel = root.AddComponent<AnimationTunerPanel>();

            // Window: docked to the right edge, full height.
            RectTransform window = Rect("Window", root.transform);
            window.anchorMin = new Vector2(1f, 0f);
            window.anchorMax = new Vector2(1f, 1f);
            window.pivot = new Vector2(1f, 0.5f);
            window.sizeDelta = new Vector2(450f, -24f);
            window.anchoredPosition = new Vector2(-12f, 0f);
            AddImage(window.gameObject, PanelColor);
            VLayout(window.gameObject, new RectOffset(0, 0, 0, 0), 0f);

            // Header
            RectTransform header = Row("Header", window, 64f, new RectOffset(16, 12, 8, 8), 8f);
            AddImage(header.gameObject, CardColor);
            RectTransform titleColumn = Rect("Title", header);
            VLayout(titleColumn.gameObject, new RectOffset(0, 0, 0, 0), 0f);
            Size(titleColumn.gameObject, flexW: 1f);
            TMP_Text title = Text("Title Text", titleColumn, "ANIMATION TUNER", TitleSize, Paper);
            UIFonts.ApplyHudTitle(title);
            TMP_Text target = Text("Target Text", titleColumn, "Player_Cass", SmallSize, Muted);
            TMP_Text fps = Text("FPS Text", header, "60 fps  ·  16.6 ms", SmallSize, Muted, TextAlignmentOptions.MidlineRight);
            Size(fps.gameObject, prefW: 120f);
            Button close = MakeButton("Close Button", header, "X", 34f);

            // Presets
            RectTransform presetBlock = Block("Presets", window);
            RectTransform presetRow = Row("Preset Row", presetBlock, ControlHeight, null, 8f);
            TMP_Text presetLabel = Text("Label", presetRow, "Preset", BodySize, Muted);
            Size(presetLabel.gameObject, prefW: 60f);
            TMP_Dropdown presetDropdown = MakeDropdown("Preset Dropdown", presetRow);
            Size(presetDropdown.gameObject, flexW: 1f);

            RectTransform presetButtons = Row("Preset Buttons", presetBlock, ControlHeight, null, 6f);
            Button load = MakeButton("Load Button", presetButtons, "Load");
            Button save = MakeButton("Save Button", presetButtons, "Save");
            Button saveAs = MakeButton("Save As Button", presetButtons, "Save as new");
            Button delete = MakeButton("Delete Button", presetButtons, "Delete");

            RectTransform saveAsGroup = Rect("Save As Group", presetBlock);
            VLayout(saveAsGroup.gameObject, new RectOffset(0, 0, 0, 0), 4f);
            RectTransform saveAsRow = Row("Save As Row", saveAsGroup, ControlHeight, null, 6f);
            TMP_InputField nameInput = MakeInput("Preset Name Input", saveAsRow, "Snappy combat v2");
            Size(nameInput.gameObject, flexW: 1f);
            Button saveAsConfirm = MakeButton("Save As Confirm", saveAsRow, "Save", 64f);
            Button saveAsCancel = MakeButton("Save As Cancel", saveAsRow, "Cancel", 70f);
            TMP_Text saveAsError = Text("Save As Error", saveAsGroup, "", SmallSize, Danger);
            Wrap(saveAsError);

            RectTransform deleteGroup = Rect("Delete Confirm Group", presetBlock);
            VLayout(deleteGroup.gameObject, new RectOffset(0, 0, 0, 0), 4f);
            TMP_Text deleteText = Text("Delete Confirm Text", deleteGroup, "Delete this preset?", SmallSize, Warning);
            Wrap(deleteText);
            RectTransform deleteRow = Row("Delete Confirm Row", deleteGroup, ControlHeight, null, 6f);
            Button deleteYes = MakeButton("Delete Yes", deleteRow, "Yes, delete");
            Button deleteNo = MakeButton("Delete No", deleteRow, "Cancel");

            RectTransform statusRow = Row("Status Row", presetBlock, 22f, null, 8f);
            RectTransform marker = Rect("Unsaved Marker", statusRow);
            AddImage(marker.gameObject, Warning, uiResources.knob);
            Size(marker.gameObject, prefW: 10f, prefH: 10f);
            TMP_Text status = Text("Status Text", statusRow, "Matches \"Player_Cass (prefab)\".", SmallSize, Muted);
            Size(status.gameObject, flexW: 1f);

            // Compare
            RectTransform compareBlock = Block("Compare", window);
            Text("Compare Label", compareBlock, "Compare two presets", SmallSize, Muted);
            RectTransform compareRow = Row("Compare Row", compareBlock, ControlHeight, null, 6f);
            Size(Text("A", compareRow, "A", BodySize, Paper).gameObject, prefW: 14f);
            TMP_Dropdown compareA = MakeDropdown("Compare A Dropdown", compareRow);
            Size(compareA.gameObject, flexW: 1f);
            Size(Text("B", compareRow, "B", BodySize, Paper).gameObject, prefW: 14f);
            TMP_Dropdown compareB = MakeDropdown("Compare B Dropdown", compareRow);
            Size(compareB.gameObject, flexW: 1f);
            Button swap = MakeButton("Swap Button", compareBlock, "Swap A / B (Tab)  ·  showing A");
            Size(swap.gameObject, prefH: ControlHeight + 4f);
            TMP_Text swapLabel = swap.GetComponentInChildren<TMP_Text>();

            // Search
            RectTransform searchBlock = Block("Search", window);
            TMP_InputField search = MakeInput("Search Input", searchBlock, "Search values, e.g. blend");
            Size(search.gameObject, prefH: ControlHeight);

            // Values (scroll list)
            ScrollRect scroll = MakeScroll(window, out RectTransform content);
            TMP_Text noPlayer = Text("No Player Label", content, "Waiting for the player. Start a level with Cass.", BodySize, Muted);
            Wrap(noPlayer);
            Size(noPlayer.gameObject, prefH: 48f);
            noPlayer.margin = new Vector4(16f, 8f, 16f, 8f);
            TMP_Text noMatches = Text("No Matches Label", content, "No values match your search.", BodySize, Muted);
            Size(noMatches.gameObject, prefH: 40f);
            noMatches.margin = new Vector4(16f, 0f, 16f, 0f);
            AnimationTunerSectionHeader sectionTemplate = MakeSectionHeader(content);
            AnimationTunerSliderRow sliderTemplate = MakeSliderRow(content);
            AnimationTunerToggleRow toggleTemplate = MakeToggleRow(content);

            // Help
            RectTransform helpBlock = Block("Help", window);
            AddImage(helpBlock.gameObject, CardColor);
            Text("Help Label", helpBlock, "HELP", SmallSize, Muted);
            TMP_Text help = Text("Help Text", helpBlock, "Hover a value to see what it does.", SmallSize, Paper);
            Wrap(help);
            Size(help.gameObject, minH: 52f);

            // Footer
            RectTransform footer = Block("Footer", window);
            RectTransform speedRow = Row("Game Speed Row", footer, 26f, null, 8f);
            Size(Text("Label", speedRow, "Game speed", BodySize, Muted).gameObject, prefW: 96f);
            Slider speed = MakeSlider("Game Speed Slider", speedRow);
            speed.minValue = 0.1f;
            speed.maxValue = 1f;
            speed.value = 1f;
            Size(speed.gameObject, flexW: 1f);
            TMP_Text speedLabel = Text("Game Speed Value", speedRow, "1.00x", BodySize, Paper, TextAlignmentOptions.MidlineRight);
            Size(speedLabel.gameObject, prefW: 52f);

            RectTransform footerButtons = Row("Footer Buttons", footer, ControlHeight, null, 6f);
            Button revert = MakeButton("Revert Button", footerButtons, "Revert to start");
            Button undo = MakeButton("Undo Button", footerButtons, "Undo");

            Button apply = MakeButton("Apply Button", footer, "APPLY TO PLAYER PREFAB (ALL SCENES)");
            Size(apply.gameObject, prefH: 40f);
            apply.GetComponent<Image>().color = Accent;
            TMP_Text applyText = apply.GetComponentInChildren<TMP_Text>();
            applyText.color = Ink;
            UIFonts.ApplyHudTitle(applyText);
            applyText.fontSize = 20f;

            RectTransform applyGroup = Rect("Apply Confirm Group", footer);
            VLayout(applyGroup.gameObject, new RectOffset(0, 0, 0, 0), 4f);
            TMP_Text applyConfirm = Text("Apply Confirm Text", applyGroup, "Write these values into the prefab?", SmallSize, Warning);
            Wrap(applyConfirm);
            RectTransform applyRow = Row("Apply Confirm Row", applyGroup, ControlHeight, null, 6f);
            Button applyYes = MakeButton("Apply Yes", applyRow, "Yes, apply");
            Button applyNo = MakeButton("Apply No", applyRow, "Cancel");

            TMP_Text feedback = Text("Feedback Text", footer, "", SmallSize, Accent);
            Wrap(feedback);
            Size(feedback.gameObject, minH: 18f);

            FinishStyling(root);

            var so = new SerializedObject(panel);
            Set(so, "window", window.gameObject);
            Set(so, "targetText", target);
            Set(so, "fpsText", fps);
            Set(so, "closeButton", close);
            Set(so, "presetDropdown", presetDropdown);
            Set(so, "loadButton", load);
            Set(so, "saveButton", save);
            Set(so, "saveAsButton", saveAs);
            Set(so, "deleteButton", delete);
            Set(so, "saveAsGroup", saveAsGroup.gameObject);
            Set(so, "presetNameInput", nameInput);
            Set(so, "saveAsConfirmButton", saveAsConfirm);
            Set(so, "saveAsCancelButton", saveAsCancel);
            Set(so, "saveAsErrorText", saveAsError);
            Set(so, "deleteConfirmGroup", deleteGroup.gameObject);
            Set(so, "deleteConfirmText", deleteText);
            Set(so, "deleteConfirmYes", deleteYes);
            Set(so, "deleteConfirmNo", deleteNo);
            Set(so, "statusText", status);
            Set(so, "unsavedMarker", marker.gameObject);
            Set(so, "compareADropdown", compareA);
            Set(so, "compareBDropdown", compareB);
            Set(so, "swapButton", swap);
            Set(so, "swapLabel", swapLabel);
            Set(so, "searchInput", search);
            Set(so, "rowContainer", content);
            Set(so, "sectionHeaderTemplate", sectionTemplate);
            Set(so, "sliderRowTemplate", sliderTemplate);
            Set(so, "toggleRowTemplate", toggleTemplate);
            Set(so, "noMatchesLabel", noMatches.gameObject);
            Set(so, "noPlayerLabel", noPlayer.gameObject);
            Set(so, "helpText", help);
            Set(so, "gameSpeedSlider", speed);
            Set(so, "gameSpeedLabel", speedLabel);
            Set(so, "revertButton", revert);
            Set(so, "undoButton", undo);
            Set(so, "applyButton", apply);
            Set(so, "applyConfirmGroup", applyGroup.gameObject);
            Set(so, "applyConfirmText", applyConfirm);
            Set(so, "applyConfirmYes", applyYes);
            Set(so, "applyConfirmNo", applyNo);
            Set(so, "feedbackText", feedback);
            so.ApplyModifiedPropertiesWithoutUndo();

            // The panel starts hidden; the prefab is saved open so it's easy to edit.
            scroll.verticalNormalizedPosition = 1f;
            return root;
        }

        #region Row templates

        private static AnimationTunerSectionHeader MakeSectionHeader(Transform parent)
        {
            RectTransform header = Row("Section Header Template", parent, 34f, new RectOffset(12, 12, 4, 4), 8f);
            Image background = AddImage(header.gameObject, CardColor);
            Button button = header.gameObject.AddComponent<Button>();
            button.targetGraphic = background;

            RectTransform chevron = Rect("Chevron", header);
            AddImage(chevron.gameObject, Accent, uiResources.dropdown);
            Size(chevron.gameObject, prefW: 14f, prefH: 14f);
            TMP_Text title = Text("Title", header, "SECTION", 20f, Paper);
            UIFonts.ApplyHudTitle(title);
            title.fontStyle = FontStyles.UpperCase;
            Size(title.gameObject, flexW: 1f);
            TMP_Text count = Text("Count", header, "0", SmallSize, Muted, TextAlignmentOptions.MidlineRight);
            Size(count.gameObject, prefW: 130f);

            AnimationTunerSectionHeader view = header.gameObject.AddComponent<AnimationTunerSectionHeader>();
            var so = new SerializedObject(view);
            Set(so, "button", button);
            Set(so, "title", title);
            Set(so, "count", count);
            Set(so, "chevron", chevron);
            so.ApplyModifiedPropertiesWithoutUndo();
            return view;
        }

        private static AnimationTunerSliderRow MakeSliderRow(Transform parent)
        {
            RectTransform row = Row("Slider Row Template", parent, 32f, new RectOffset(14, 10, 2, 2), 8f);
            GameObject highlight = MakeHighlight(row);
            TMP_Text label = RowLabel(row);

            Slider slider = MakeSlider("Slider", row);
            Size(slider.gameObject, flexW: 1f);
            TMP_InputField input = MakeInput("Value Input", row, "0");
            input.contentType = TMP_InputField.ContentType.DecimalNumber;
            input.textComponent.alignment = TextAlignmentOptions.MidlineRight;
            Size(input.gameObject, prefW: 60f, prefH: 26f);
            Button reset = ResetSlot(row);

            AnimationTunerSliderRow view = row.gameObject.AddComponent<AnimationTunerSliderRow>();
            var so = new SerializedObject(view);
            SetRowBase(so, label, reset, highlight);
            Set(so, "slider", slider);
            Set(so, "valueInput", input);
            so.ApplyModifiedPropertiesWithoutUndo();
            return view;
        }

        private static AnimationTunerToggleRow MakeToggleRow(Transform parent)
        {
            RectTransform row = Row("Toggle Row Template", parent, 32f, new RectOffset(14, 10, 2, 2), 8f);
            GameObject highlight = MakeHighlight(row);
            TMP_Text label = RowLabel(row);

            GameObject toggleObject = DefaultControls.CreateToggle(uiResources);
            toggleObject.name = "Toggle";
            toggleObject.transform.SetParent(row, false);
            Transform legacyLabel = toggleObject.transform.Find("Label");
            if (legacyLabel != null) Object.DestroyImmediate(legacyLabel.gameObject); // legacy UI.Text
            Toggle toggle = toggleObject.GetComponent<Toggle>();
            Image box = Tint(toggleObject.transform, "Background", FieldColor);
            RectTransform boxRect = box.rectTransform;
            boxRect.anchorMin = boxRect.anchorMax = new Vector2(0f, 0.5f);
            boxRect.pivot = new Vector2(0f, 0.5f);
            boxRect.anchoredPosition = Vector2.zero;
            boxRect.sizeDelta = new Vector2(22f, 22f);
            Tint(box.transform, "Checkmark", Accent);
            Size(toggleObject, prefH: 24f, flexW: 1f);

            Button reset = ResetSlot(row);

            AnimationTunerToggleRow view = row.gameObject.AddComponent<AnimationTunerToggleRow>();
            var so = new SerializedObject(view);
            SetRowBase(so, label, reset, highlight);
            Set(so, "toggle", toggle);
            so.ApplyModifiedPropertiesWithoutUndo();
            return view;
        }

        private static GameObject MakeHighlight(RectTransform row)
        {
            RectTransform highlight = Rect("Changed Highlight", row);
            highlight.anchorMin = Vector2.zero;
            highlight.anchorMax = Vector2.one;
            highlight.offsetMin = highlight.offsetMax = Vector2.zero;
            AddImage(highlight.gameObject, AccentSoft).raycastTarget = false;
            highlight.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            RectTransform bar = Rect("Accent Bar", highlight);
            bar.anchorMin = Vector2.zero;
            bar.anchorMax = new Vector2(0f, 1f);
            bar.pivot = new Vector2(0f, 0.5f);
            bar.sizeDelta = new Vector2(3f, 0f);
            AddImage(bar.gameObject, Accent).raycastTarget = false;
            highlight.gameObject.SetActive(false);
            return highlight.gameObject;
        }

        private static TMP_Text RowLabel(RectTransform row)
        {
            TMP_Text label = Text("Label", row, "Value name", BodySize - 1f, Paper);
            label.overflowMode = TextOverflowModes.Ellipsis;
            Size(label.gameObject, prefW: 168f);
            // Raycastable so hovering the label shows its help.
            label.raycastTarget = true;
            return label;
        }

        // Fixed-width slot: the reset button hides without shifting the row.
        private static Button ResetSlot(RectTransform row)
        {
            RectTransform slot = Rect("Reset Slot", row);
            Size(slot.gameObject, prefW: 52f, prefH: 24f);
            Button reset = MakeButton("Reset Button", slot, "Reset");
            RectTransform rect = (RectTransform)reset.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            Object.DestroyImmediate(reset.GetComponent<LayoutElement>());
            reset.GetComponentInChildren<TMP_Text>().fontSize = SmallSize - 1f;
            reset.gameObject.SetActive(false);
            return reset;
        }

        private static void SetRowBase(SerializedObject so, TMP_Text label, Button reset, GameObject highlight)
        {
            Set(so, "label", label);
            Set(so, "resetButton", reset);
            Set(so, "changedHighlight", highlight);
        }

        #endregion

        #region Controls

        private static ScrollRect MakeScroll(Transform parent, out RectTransform content)
        {
            RectTransform values = Rect("Values", parent);
            Size(values.gameObject, flexH: 1f, minH: 160f);
            AddImage(values.gameObject, new Color(0f, 0f, 0f, 0.001f)); // catches drags on gaps
            ScrollRect scroll = values.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;

            RectTransform viewport = Rect("Viewport", values);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = Vector2.zero;
            viewport.offsetMax = new Vector2(-10f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();

            content = Rect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            VLayout(content.gameObject, new RectOffset(0, 0, 0, 8), 1f);
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            GameObject scrollbarObject = DefaultControls.CreateScrollbar(uiResources);
            scrollbarObject.name = "Scrollbar";
            scrollbarObject.transform.SetParent(values, false);
            Scrollbar scrollbar = scrollbarObject.GetComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            RectTransform barRect = (RectTransform)scrollbarObject.transform;
            barRect.anchorMin = new Vector2(1f, 0f);
            barRect.anchorMax = Vector2.one;
            barRect.pivot = new Vector2(1f, 0.5f);
            barRect.sizeDelta = new Vector2(8f, 0f);
            barRect.anchoredPosition = Vector2.zero;
            scrollbarObject.GetComponent<Image>().color = FieldColor;
            scrollbar.handleRect.GetComponent<Image>().color = Muted;

            scroll.viewport = viewport;
            scroll.content = content;
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            return scroll;
        }

        private static Button MakeButton(string name, Transform parent, string label, float width = -1f)
        {
            GameObject go = TMP_DefaultControls.CreateButton(tmpResources);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = FieldColor;
            TMP_Text text = go.GetComponentInChildren<TMP_Text>();
            text.text = label;
            text.fontSize = BodySize - 1f;
            text.color = Paper;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            if (width > 0f) Size(go, prefW: width, prefH: ControlHeight);
            else Size(go, prefH: ControlHeight, flexW: 1f);
            return go.GetComponent<Button>();
        }

        private static TMP_Dropdown MakeDropdown(string name, Transform parent)
        {
            GameObject go = TMP_DefaultControls.CreateDropdown(tmpResources);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = FieldColor;
            TMP_Dropdown dropdown = go.GetComponent<TMP_Dropdown>();
            dropdown.ClearOptions();
            dropdown.captionText.fontSize = BodySize - 1f;
            dropdown.captionText.color = Paper;
            dropdown.itemText.fontSize = BodySize - 1f;
            dropdown.itemText.color = Paper;
            Tint(go.transform, "Arrow", Accent);
            Image template = Tint(go.transform, "Template", CardColor);
            if (template != null) template.rectTransform.sizeDelta = new Vector2(0f, 240f);
            Tint(go.transform, "Template/Viewport/Content/Item/Item Background", FieldColor);
            Tint(go.transform, "Template/Viewport/Content/Item/Item Checkmark", Accent);
            Size(go, prefH: ControlHeight);
            return dropdown;
        }

        private static TMP_InputField MakeInput(string name, Transform parent, string placeholder)
        {
            GameObject go = TMP_DefaultControls.CreateInputField(tmpResources);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = FieldColor;
            TMP_InputField input = go.GetComponent<TMP_InputField>();
            input.textComponent.fontSize = BodySize - 1f;
            input.textComponent.color = Paper;
            if (input.placeholder is TMP_Text hint)
            {
                hint.text = placeholder;
                hint.fontSize = BodySize - 1f;
                hint.color = Muted;
            }
            input.caretColor = Accent;
            input.customCaretColor = true;
            input.selectionColor = AccentSoft;
            Size(go, prefH: ControlHeight);
            return input;
        }

        private static Slider MakeSlider(string name, Transform parent)
        {
            GameObject go = DefaultControls.CreateSlider(uiResources);
            go.name = name;
            go.transform.SetParent(parent, false);
            Tint(go.transform, "Background", FieldColor);
            Tint(go.transform, "Fill Area/Fill", Accent);
            Tint(go.transform, "Handle Slide Area/Handle", Paper);
            Size(go, prefH: 20f);
            return go.GetComponent<Slider>();
        }

        #endregion

        #region Layout helpers

        private static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = LayerMask.NameToLayer("UI");
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static RectTransform Block(string name, Transform parent)
        {
            RectTransform block = Rect(name, parent);
            VLayout(block.gameObject, new RectOffset(16, 16, 10, 10), 6f);
            return block;
        }

        private static RectTransform Row(string name, Transform parent, float height, RectOffset padding, float spacing)
        {
            RectTransform row = Rect(name, parent);
            HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = padding ?? new RectOffset(0, 0, 0, 0);
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            Size(row.gameObject, prefH: height);
            return row;
        }

        private static void VLayout(GameObject go, RectOffset padding, float spacing)
        {
            VerticalLayoutGroup layout = go.AddComponent<VerticalLayoutGroup>();
            layout.padding = padding;
            layout.spacing = spacing;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
        }

        private static void Size(GameObject go, float prefW = -1f, float prefH = -1f, float flexW = -1f,
            float flexH = -1f, float minH = -1f)
        {
            if (!go.TryGetComponent(out LayoutElement element)) element = go.AddComponent<LayoutElement>();
            if (prefW >= 0f) element.preferredWidth = prefW;
            if (prefH >= 0f) element.preferredHeight = prefH;
            if (flexW >= 0f) element.flexibleWidth = flexW;
            if (flexH >= 0f) element.flexibleHeight = flexH;
            if (minH >= 0f) element.minHeight = minH;
        }

        private static Image AddImage(GameObject go, Color color, Sprite sprite = null)
        {
            Image image = go.AddComponent<Image>();
            image.color = color;
            if (sprite != null) image.sprite = sprite;
            return image;
        }

        private static Image Tint(Transform root, string path, Color color)
        {
            Transform child = root.Find(path);
            Image image = child != null ? child.GetComponent<Image>() : null;
            if (image != null) image.color = color;
            else Debug.LogWarning($"[AnimationTuner] Prefab builder: no Image at '{root.name}/{path}'.");
            return image;
        }

        private static TMP_Text Text(string name, Transform parent, string value, float size, Color color,
            TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
        {
            RectTransform rect = Rect(name, parent);
            TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            UIFonts.ApplyHudBody(text);
            text.text = value;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            return text;
        }

        private static void Wrap(TMP_Text text)
        {
            text.textWrappingMode = TextWrappingModes.Normal;
            text.overflowMode = TextOverflowModes.Overflow;
        }

        // Fonts per the UI rules: Satoshi everywhere except the ZuumeEdge titles already set.
        // Navigation is off so WASD/arrows never move UI focus while the player walks.
        private static void FinishStyling(GameObject root)
        {
            TMP_FontAsset title = UIFonts.HudTitle;
            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
                if (text.font != title) UIFonts.ApplyHudBody(text);

            foreach (Selectable selectable in root.GetComponentsInChildren<Selectable>(true))
                selectable.navigation = new Navigation { mode = Navigation.Mode.None };

            if (UIFonts.HudBody != null && !EditorUtility.IsPersistent(UIFonts.HudBody))
                Debug.LogWarning("[AnimationTuner] Satoshi TMP font asset is missing; run JunkLite > UI > Rebuild New UI Font Assets, then rebuild the prefab.");
        }

        private static void Set(SerializedObject so, string property, Object value)
        {
            SerializedProperty prop = so.FindProperty(property);
            if (prop == null)
            {
                Debug.LogError($"[AnimationTuner] Prefab builder: no field '{property}' on {so.targetObject.GetType().Name}.");
                return;
            }
            prop.objectReferenceValue = value;
        }

        private static void LoadResources()
        {
            Sprite Builtin(string path) => AssetDatabase.GetBuiltinExtraResource<Sprite>(path);
            uiResources = new DefaultControls.Resources
            {
                standard = Builtin("UI/Skin/UISprite.psd"),
                background = Builtin("UI/Skin/Background.psd"),
                inputField = Builtin("UI/Skin/InputFieldBackground.psd"),
                knob = Builtin("UI/Skin/Knob.psd"),
                checkmark = Builtin("UI/Skin/Checkmark.psd"),
                dropdown = Builtin("UI/Skin/DropdownArrow.psd"),
                mask = Builtin("UI/Skin/UIMask.psd")
            };
            tmpResources = new TMP_DefaultControls.Resources
            {
                standard = uiResources.standard,
                background = uiResources.background,
                inputField = uiResources.inputField,
                knob = uiResources.knob,
                checkmark = uiResources.checkmark,
                dropdown = uiResources.dropdown,
                mask = uiResources.mask
            };
        }

        private static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        #endregion
    }
}
