#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace junklite
{
    /// <summary>
    /// Editor-only Play Mode panel (F8) for tuning the player's <see cref="SpineAnimationController"/>
    /// live, saving named presets that survive Play Mode, A/B comparing them and writing the result
    /// into the player prefab. The look lives in the prefab at <see cref="PrefabPath"/>; this script
    /// only binds data to it and instantiates its row templates, one row per tunable value.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public sealed class AnimationTunerPanel : MonoBehaviour
    {
        public const string PrefabPath = "Assets/Game/Dev/Animation Tuner/Animation Tuner.prefab";
        private const string PrefabMenuHint = "Tools > JunkLite > Dev > Create Animation Tuner Prefab";

        [Header("Window")]
        [SerializeField] private GameObject window;
        [SerializeField] private TMP_Text targetText;
        [SerializeField] private TMP_Text fpsText;
        [SerializeField] private Button closeButton;

        [Header("Presets")]
        [SerializeField] private TMP_Dropdown presetDropdown;
        [SerializeField] private Button loadButton;
        [SerializeField] private Button saveButton;
        [SerializeField] private Button saveAsButton;
        [SerializeField] private Button deleteButton;
        [SerializeField] private GameObject saveAsGroup;
        [SerializeField] private TMP_InputField presetNameInput;
        [SerializeField] private Button saveAsConfirmButton;
        [SerializeField] private Button saveAsCancelButton;
        [SerializeField] private TMP_Text saveAsErrorText;
        [SerializeField] private GameObject deleteConfirmGroup;
        [SerializeField] private TMP_Text deleteConfirmText;
        [SerializeField] private Button deleteConfirmYes;
        [SerializeField] private Button deleteConfirmNo;
        [SerializeField] private TMP_Text statusText;
        [Tooltip("Shown while the live values differ from the loaded preset.")]
        [SerializeField] private GameObject unsavedMarker;

        [Header("Compare")]
        [SerializeField] private TMP_Dropdown compareADropdown;
        [SerializeField] private TMP_Dropdown compareBDropdown;
        [SerializeField] private Button swapButton;
        [SerializeField] private TMP_Text swapLabel;

        [Header("Values")]
        [SerializeField] private TMP_InputField searchInput;
        [SerializeField] private RectTransform rowContainer;
        [SerializeField] private AnimationTunerSectionHeader sectionHeaderTemplate;
        [SerializeField] private AnimationTunerSliderRow sliderRowTemplate;
        [SerializeField] private AnimationTunerToggleRow toggleRowTemplate;
        [SerializeField] private GameObject noMatchesLabel;
        [SerializeField] private GameObject noPlayerLabel;

        [Header("Help")]
        [SerializeField] private TMP_Text helpText;

        [Header("Footer")]
        [SerializeField] private Slider gameSpeedSlider;
        [SerializeField] private TMP_Text gameSpeedLabel;
        [SerializeField] private Button revertButton;
        [SerializeField] private Button undoButton;
        [SerializeField] private Button applyButton;
        [SerializeField] private GameObject applyConfirmGroup;
        [SerializeField] private TMP_Text applyConfirmText;
        [SerializeField] private Button applyConfirmYes;
        [SerializeField] private Button applyConfirmNo;
        [SerializeField] private TMP_Text feedbackText;

        [Header("Keys")]
        [SerializeField] private Key toggleKey = Key.F8;
        [SerializeField] private Key swapKey = Key.Tab;
        [SerializeField, Min(0.5f)] private float feedbackSeconds = 3.5f;

        private sealed class SectionView
        {
            public TuningSection Section;
            public AnimationTunerSectionHeader Header;
            public readonly List<AnimationTunerRow> Rows = new();
            public bool Expanded;
        }

        private static AnimationTunerPanel instance;
        private static bool missingPrefabLogged;

        private readonly List<SectionView> sections = new();
        private readonly Dictionary<TuningField, AnimationTunerRow> rowsByField = new();
        private readonly Dictionary<TuningField, SectionView> sectionByField = new();
        private readonly List<AnimationTuningPreset> presets = new();
        private readonly List<TMP_Dropdown.OptionData> presetOptions = new();

        private AnimationTunerSession session;
        private PlayerLifecycle subscribedLifecycle;
        private string loadedPresetName;
        private AnimationTuningPreset pendingDelete;
        private bool showingB;
        private bool rowsBuilt;
        private float feedbackUntil;
        private float fpsTime;
        private int fpsFrames;
        private bool ownsTimeScale;
        private float ownedTimeScale = 1f;
        private float baseFixedDeltaTime;
        private bool disabledPlayerMap;
        private bool savedCursorVisible;
        private CursorLockMode savedCursorLock;

        public static bool IsOpen => instance != null && instance.window != null && instance.window.activeSelf;

        /// <summary>True while the mouse is over the open panel. Gameplay clicks check it (see GameInputManager).</summary>
        public static bool ContainsPointer()
        {
            if (!IsOpen || Mouse.current == null) return false;
            return RectTransformUtility.RectangleContainsScreenPoint(
                (RectTransform)instance.window.transform, Mouse.current.position.ReadValue());
        }

        /// <summary>Dev console button. Returns the console's feedback line.</summary>
        public static string ToggleFromConsole()
        {
            AnimationTunerPanel panel = EnsureInstance();
            if (panel == null) return $"Create the tuner prefab first: {PrefabMenuHint}";
            panel.SetOpen(!IsOpen);
            return IsOpen ? $"Animation tuner opened ({panel.toggleKey})" : "Animation tuner closed";
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap() => EnsureInstance();

        private static AnimationTunerPanel EnsureInstance()
        {
            if (instance != null) return instance;

            AnimationTunerPanel prefab = AssetDatabase.LoadAssetAtPath<AnimationTunerPanel>(PrefabPath);
            if (prefab == null)
            {
                if (!missingPrefabLogged)
                    Debug.Log($"[AnimationTuner] No panel prefab yet, so F8 is off. Create it with {PrefabMenuHint}.");
                missingPrefabLogged = true;
                return null;
            }

            AnimationTunerPanel created = Instantiate(prefab);
            created.name = prefab.name;
            DontDestroyOnLoad(created.gameObject);
            return created;
        }

        #region Unity lifecycle

        private void Awake()
        {
            // The panel is its own dedicated object, so a duplicate removes itself entirely.
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;

            HideTemplate(sectionHeaderTemplate);
            HideTemplate(sliderRowTemplate);
            HideTemplate(toggleRowTemplate);
            SetActive(saveAsGroup, false);
            SetActive(deleteConfirmGroup, false);
            SetActive(applyConfirmGroup, false);
            SetActive(noMatchesLabel, false);
            SetText(feedbackText, string.Empty);
            SetText(helpText, "Hover a value to see what it does.");
            if (window != null) window.SetActive(false);

            Wire(closeButton, () => SetOpen(false));
            Wire(loadButton, LoadSelected);
            Wire(saveButton, SaveSelected);
            Wire(saveAsButton, BeginSaveAs);
            Wire(saveAsConfirmButton, ConfirmSaveAs);
            Wire(saveAsCancelButton, () => SetActive(saveAsGroup, false));
            Wire(deleteButton, BeginDelete);
            Wire(deleteConfirmYes, ConfirmDelete);
            Wire(deleteConfirmNo, () => SetActive(deleteConfirmGroup, false));
            Wire(swapButton, SwapCompare);
            Wire(revertButton, RevertToStart);
            Wire(undoButton, UndoLast);
            Wire(applyButton, BeginApply);
            Wire(applyConfirmYes, ConfirmApply);
            Wire(applyConfirmNo, () => SetActive(applyConfirmGroup, false));

            if (presetNameInput != null)
                presetNameInput.onValueChanged.AddListener(_ => SetText(saveAsErrorText, string.Empty));
            if (searchInput != null)
                searchInput.onValueChanged.AddListener(_ => ApplyVisibility());
            if (compareADropdown != null)
                compareADropdown.onValueChanged.AddListener(_ => RefreshSwapLabel());
            if (compareBDropdown != null)
                compareBDropdown.onValueChanged.AddListener(_ => RefreshSwapLabel());
            if (gameSpeedSlider != null)
            {
                gameSpeedSlider.SetValueWithoutNotify(1f);
                gameSpeedSlider.onValueChanged.AddListener(_ => RefreshSpeedLabel());
            }
            RefreshSpeedLabel();
        }

        private void OnDestroy()
        {
            if (instance != this) return;
            instance = null;
            ReleaseTimeScale();
            RestoreGameplayInput();
            if (subscribedLifecycle != null) subscribedLifecycle.PlayerSpawned -= HandlePlayerSpawned;
        }

        private void Update()
        {
            TrackLifecycle();

            bool typing = IsTyping();
            UpdateInputCapture(typing);

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && !typing)
            {
                if (keyboard[toggleKey].wasPressedThisFrame) SetOpen(!IsOpen);
                else if (IsOpen && keyboard[swapKey].wasPressedThisFrame) SwapCompare();
            }

            if (!IsOpen) return;

            ReleaseStaleSelection(typing);
            UpdateFps();
            UpdateTimeScale();
            if (feedbackUntil > 0f && Time.unscaledTime > feedbackUntil)
            {
                feedbackUntil = 0f;
                SetText(feedbackText, string.Empty);
            }
        }

        #endregion

        #region Open / close and player binding

        private void SetOpen(bool open)
        {
            if (window == null || window.activeSelf == open) return;
            window.SetActive(open);

            if (open)
            {
                savedCursorVisible = Cursor.visible;
                savedCursorLock = Cursor.lockState;
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;

                TryBindCurrentPlayer();
                session?.Pull(); // picks up Inspector edits made while the panel was closed
                RefreshPresets();
                RefreshAll();
                return;
            }

            SetActive(saveAsGroup, false);
            SetActive(deleteConfirmGroup, false);
            SetActive(applyConfirmGroup, false);
            if (gameSpeedSlider != null) gameSpeedSlider.SetValueWithoutNotify(1f);
            RefreshSpeedLabel();
            ReleaseTimeScale();
            Cursor.visible = savedCursorVisible;
            Cursor.lockState = savedCursorLock;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        private void TrackLifecycle()
        {
            PlayerLifecycle lifecycle = PlayerLifecycle.Instance;
            if (lifecycle == subscribedLifecycle) return;

            if (subscribedLifecycle != null) subscribedLifecycle.PlayerSpawned -= HandlePlayerSpawned;
            subscribedLifecycle = lifecycle;
            if (lifecycle == null) return;

            lifecycle.PlayerSpawned += HandlePlayerSpawned;
            if (lifecycle.Player != null) HandlePlayerSpawned(lifecycle.Player);
        }

        private void TryBindCurrentPlayer()
        {
            if (session != null && session.IsValid) return;
            PlayerCharacter player = PlayerLifecycle.Instance != null ? PlayerLifecycle.Instance.Player : null;
            if (player == null) player = FindFirstObjectByType<PlayerCharacter>();
            if (player != null) HandlePlayerSpawned(player);
        }

        private void HandlePlayerSpawned(PlayerCharacter player)
        {
            SpineAnimationController controller =
                player != null ? player.GetComponentInChildren<SpineAnimationController>(true) : null;
            if (controller == null)
            {
                session = null;
                if (IsOpen) RefreshAll();
                return;
            }
            if (session != null && session.Target == controller) return;

            GameObject prefab = ResolveSourcePrefab(player);
            var next = new AnimationTunerSession(controller, prefab);

            // A respawn (or a new scene with the same player) keeps the tuning and the start values.
            if (session != null && session.SourcePrefab == prefab)
            {
                next.AdoptStartValues(session.StartSnapshot);
                next.Apply(session.Capture());
                next.ClearUndo();
            }
            else
            {
                loadedPresetName = null;
            }

            session = next;
            BuildRowsOnce();
            if (!IsOpen) return;
            RefreshPresets();
            RefreshAll();
        }

        private static GameObject ResolveSourcePrefab(PlayerCharacter player)
        {
            PlayerLifecycle lifecycle = PlayerLifecycle.Instance;
            GameObject prefab = lifecycle != null ? lifecycle.LevelPlayerPrefab : null;
            if (prefab != null && EditorUtility.IsPersistent(prefab)) return prefab;

            // Player placed in the scene instead of spawned.
            return PrefabUtility.GetCorrespondingObjectFromSource(player.gameObject);
        }

        #endregion

        #region Rows

        private void BuildRowsOnce()
        {
            if (rowsBuilt || rowContainer == null || sliderRowTemplate == null || toggleRowTemplate == null ||
                sectionHeaderTemplate == null)
                return;
            rowsBuilt = true;

            foreach (TuningSection section in session != null ? session.Sections : SpineTuningFields.Sections)
            {
                var view = new SectionView { Section = section, Expanded = sections.Count == 0 };
                view.Header = Instantiate(sectionHeaderTemplate, rowContainer);
                view.Header.gameObject.SetActive(true);
                view.Header.Bind(section.Title, () =>
                {
                    view.Expanded = !view.Expanded;
                    ApplyVisibility();
                });

                foreach (TuningField field in section.Fields)
                {
                    AnimationTunerRow row = field.Kind == TuningFieldKind.Bool
                        ? Instantiate(toggleRowTemplate, rowContainer)
                        : Instantiate(sliderRowTemplate, rowContainer);
                    row.gameObject.SetActive(true);
                    row.Bind(field, OnRowChanged, OnRowReset, ShowHelp);
                    view.Rows.Add(row);
                    rowsByField[field] = row;
                    sectionByField[field] = view;
                }
                sections.Add(view);
            }
        }

        private void OnRowChanged(TuningField field, float value)
        {
            if (session == null) return;
            session.Set(field, value);
            RefreshRow(field);
            RefreshStatus();
        }

        private void OnRowReset(TuningField field)
        {
            if (session == null) return;
            session.Set(field, session.StartValue(field));
            RefreshRow(field);
            RefreshStatus();
            ShowHelp(field);
        }

        private void ShowHelp(TuningField field)
        {
            if (helpText == null || field == null) return;
            string start = session != null ? FormatValue(field, session.StartValue(field)) : "?";
            helpText.text = $"<b>{field.Label}</b>: {field.Help} Start value: {start}.";
        }

        private void RefreshAll()
        {
            SetActive(noPlayerLabel, session == null);
            if (targetText != null)
                targetText.text = session == null ? "No player yet"
                    : session.SourcePrefab != null ? session.SourcePrefab.name
                    : session.Target != null ? session.Target.name : "Player";

            if (session != null)
                foreach (AnimationTunerRow row in rowsByField.Values)
                    row.Show(session.Get(row.Field), session.IsChangedFromStart(row.Field));

            ApplyVisibility();
            RefreshStatus();
            RefreshSwapLabel();
        }

        private void RefreshRow(TuningField field)
        {
            if (rowsByField.TryGetValue(field, out AnimationTunerRow row))
                row.Show(session.Get(field), session.IsChangedFromStart(field));
            if (sectionByField.TryGetValue(field, out SectionView view))
                view.Header.Show(view.Expanded || IsSearching, ChangedCount(view), view.Rows.Count);
        }

        private bool IsSearching => searchInput != null && !string.IsNullOrWhiteSpace(searchInput.text);

        private void ApplyVisibility()
        {
            string query = IsSearching ? searchInput.text.Trim() : null;
            int visibleRows = 0;

            foreach (SectionView view in sections)
            {
                int matches = 0;
                foreach (AnimationTunerRow row in view.Rows)
                {
                    bool match = query == null ||
                                 row.Field.Label.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool show = session != null && session.Has(row.Field) && match &&
                                (query != null || view.Expanded);
                    if (match) matches++;
                    if (show) visibleRows++;
                    SetActive(row.gameObject, show);
                }

                SetActive(view.Header.gameObject, session != null && (query == null || matches > 0));
                view.Header.Show(view.Expanded || query != null, ChangedCount(view), view.Rows.Count);
            }

            SetActive(noMatchesLabel, session != null && query != null && visibleRows == 0);
        }

        private int ChangedCount(SectionView view)
        {
            if (session == null) return 0;
            int changed = 0;
            foreach (AnimationTunerRow row in view.Rows)
                if (session.IsChangedFromStart(row.Field)) changed++;
            return changed;
        }

        #endregion

        #region Presets

        private AnimationTuningPreset LoadedPreset => FindPreset(loadedPresetName);

        private AnimationTuningPreset FindPreset(string presetName) =>
            presetName == null ? null : presets.Find(p => p.Name == presetName);

        private void RefreshPresets(string select = null)
        {
            string selected = select ?? NameAt(presetDropdown);
            string a = NameAt(compareADropdown);
            string b = NameAt(compareBDropdown);

            presets.Clear();
            if (session != null && session.SourcePrefab != null)
            {
                Dictionary<string, float> prefabValues = session.ReadPrefabValues();
                if (prefabValues != null)
                    presets.Add(new AnimationTuningPreset { Name = $"{session.SourcePrefab.name} (prefab)", Values = prefabValues });
            }
            presets.AddRange(AnimationTuningPresetStore.LoadAll());

            // The first open in a session: the live values usually match the prefab, so call that loaded.
            if (loadedPresetName == null && session != null && presets.Count > 0 && !presets[0].IsFile &&
                session.Matches(presets[0].Values))
                loadedPresetName = presets[0].Name;

            presetOptions.Clear();
            foreach (AnimationTuningPreset preset in presets)
                presetOptions.Add(new TMP_Dropdown.OptionData(preset.Name));

            FillDropdown(presetDropdown, selected ?? loadedPresetName);
            FillDropdown(compareADropdown, a ?? (presets.Count > 0 ? presets[0].Name : null));
            FillDropdown(compareBDropdown, b ?? (presets.Count > 1 ? presets[1].Name : null));
            RefreshStatus();
            RefreshSwapLabel();
        }

        private void FillDropdown(TMP_Dropdown dropdown, string select)
        {
            if (dropdown == null) return;
            dropdown.ClearOptions();
            dropdown.AddOptions(presetOptions);
            int index = select == null ? -1 : presets.FindIndex(p => p.Name == select);
            dropdown.SetValueWithoutNotify(Mathf.Max(0, index));
            dropdown.RefreshShownValue();
        }

        private string NameAt(TMP_Dropdown dropdown) => PresetAt(dropdown)?.Name;

        private AnimationTuningPreset PresetAt(TMP_Dropdown dropdown) =>
            dropdown != null && dropdown.value >= 0 && dropdown.value < presets.Count ? presets[dropdown.value] : null;

        private bool RequireSession()
        {
            if (session != null && session.IsValid) return true;
            Feedback("No player to tune yet. Start a level with Cass first.");
            return false;
        }

        private void LoadSelected()
        {
            AnimationTuningPreset preset = PresetAt(presetDropdown);
            if (preset == null || !RequireSession()) return;
            ApplyPreset(preset);
            Feedback($"Loaded \"{preset.Name}\".");
        }

        private void ApplyPreset(AnimationTuningPreset preset)
        {
            session.Apply(preset.Values);
            loadedPresetName = preset.Name;
            FillDropdown(presetDropdown, preset.Name);
            RefreshAll();
        }

        private void SaveSelected()
        {
            AnimationTuningPreset preset = PresetAt(presetDropdown);
            if (!RequireSession()) return;
            if (preset == null || !preset.IsFile)
            {
                // The prefab entry is not a file; saving means making a new preset.
                BeginSaveAs();
                return;
            }

            AnimationTuningPresetStore.Save(preset.Name, session.Capture());
            loadedPresetName = preset.Name;
            RefreshPresets(preset.Name);
            Feedback($"Saved over \"{preset.Name}\".");
        }

        private void BeginSaveAs()
        {
            if (!RequireSession()) return;
            SetActive(deleteConfirmGroup, false);
            SetActive(saveAsGroup, true);
            SetText(saveAsErrorText, string.Empty);
            if (presetNameInput == null) return;
            presetNameInput.SetTextWithoutNotify(string.Empty);
            // Text boxes only take keys while they hold UI focus.
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(presetNameInput.gameObject);
            presetNameInput.ActivateInputField();
        }

        private void ConfirmSaveAs()
        {
            if (!RequireSession() || presetNameInput == null) return;
            string presetName = presetNameInput.text.Trim();
            if (!AnimationTuningPresetStore.IsValidName(presetName, out string error))
            {
                SetText(saveAsErrorText, error);
                return;
            }
            if (AnimationTuningPresetStore.Exists(presetName) || FindPreset(presetName) != null)
            {
                SetText(saveAsErrorText, "That name's taken. Pick it in the list and press Save to overwrite it.");
                return;
            }

            AnimationTuningPresetStore.Save(presetName, session.Capture());
            loadedPresetName = presetName;
            SetActive(saveAsGroup, false);
            RefreshPresets(presetName);
            Feedback($"Saved \"{presetName}\". It stays after you exit Play Mode.");
        }

        private void BeginDelete()
        {
            AnimationTuningPreset preset = PresetAt(presetDropdown);
            if (preset == null) return;
            if (!preset.IsFile)
            {
                Feedback("The prefab entry can't be deleted.");
                return;
            }

            pendingDelete = preset;
            SetActive(saveAsGroup, false);
            SetActive(deleteConfirmGroup, true);
            SetText(deleteConfirmText, $"Delete \"{preset.Name}\"? It goes to the Recycle Bin.");
        }

        private void ConfirmDelete()
        {
            SetActive(deleteConfirmGroup, false);
            if (pendingDelete == null) return;

            string deleted = pendingDelete.Name;
            bool ok = AnimationTuningPresetStore.Delete(pendingDelete);
            pendingDelete = null;
            if (loadedPresetName == deleted) loadedPresetName = null;
            RefreshPresets(presets.Count > 0 ? presets[0].Name : null);
            Feedback(ok ? $"Deleted \"{deleted}\"." : $"Couldn't delete \"{deleted}\".");
        }

        private void SwapCompare()
        {
            if (!RequireSession()) return;
            showingB = !showingB;
            AnimationTuningPreset preset = PresetAt(showingB ? compareBDropdown : compareADropdown);
            if (preset == null) return;
            ApplyPreset(preset);
            Feedback($"Showing {(showingB ? "B" : "A")}: \"{preset.Name}\".");
        }

        private void RefreshSwapLabel()
        {
            if (swapLabel == null) return;
            AnimationTuningPreset showing = PresetAt(showingB ? compareBDropdown : compareADropdown);
            swapLabel.text = $"Swap A / B ({swapKey})  ·  showing {(showingB ? "B" : "A")}" +
                             (showing != null ? $": {showing.Name}" : string.Empty);
        }

        private void RefreshStatus()
        {
            bool unsaved;
            string text;
            AnimationTuningPreset loaded = LoadedPreset;
            if (session == null)
            {
                text = "Waiting for the player to spawn.";
                unsaved = false;
            }
            else if (loaded == null)
            {
                text = "These values aren't saved as a preset yet.";
                unsaved = true;
            }
            else if (session.Matches(loaded.Values))
            {
                text = $"Matches \"{loaded.Name}\".";
                unsaved = false;
            }
            else
            {
                text = $"Unsaved changes since \"{loaded.Name}\".";
                unsaved = true;
            }

            SetText(statusText, text);
            SetActive(unsavedMarker, unsaved);
        }

        #endregion

        #region Footer actions

        private void RevertToStart()
        {
            if (!RequireSession()) return;
            session.RevertToStart();
            RefreshAll();
            Feedback("Back to the values Cass had when Play started.");
        }

        private void UndoLast()
        {
            if (!RequireSession()) return;
            if (!session.Undo())
            {
                Feedback("Nothing to undo.");
                return;
            }
            RefreshAll();
        }

        private void BeginApply()
        {
            if (!RequireSession()) return;
            if (session.SourcePrefab == null)
            {
                Feedback("Couldn't find which prefab this player came from.");
                return;
            }
            SetActive(applyConfirmGroup, true);
            SetText(applyConfirmText,
                $"Write these values into {session.SourcePrefab.name}? Every scene will use them. " +
                "The old values are kept as a preset.");
        }

        private void ConfirmApply()
        {
            SetActive(applyConfirmGroup, false);
            if (!RequireSession() || session.SourcePrefab == null) return;

            Dictionary<string, float> previous = session.ReadPrefabValues();
            if (previous != null)
                AnimationTuningPresetStore.Save(AnimationTuningPresetStore.BackupName, previous);

            bool ok = session.ApplyToPrefab(out string message);
            if (ok) loadedPresetName = $"{session.SourcePrefab.name} (prefab)";
            RefreshPresets(loadedPresetName);
            RefreshAll();
            Feedback(ok ? $"{message} Old values: \"{AnimationTuningPresetStore.BackupName}\"." : message);
        }

        private void Feedback(string message)
        {
            SetText(feedbackText, message);
            feedbackUntil = Time.unscaledTime + feedbackSeconds;
        }

        #endregion

        #region Game speed, FPS

        private void RefreshSpeedLabel()
        {
            if (gameSpeedLabel != null && gameSpeedSlider != null)
                gameSpeedLabel.text = gameSpeedSlider.value.ToString("0.00", CultureInfo.InvariantCulture) + "x";
        }

        // Hit-stop, pause and result screens also set Time.timeScale. The tuner only takes over
        // normal speed (1) and hands it back, so those keep working while it's slowed down.
        private void UpdateTimeScale()
        {
            float desired = gameSpeedSlider != null ? gameSpeedSlider.value : 1f;
            if (desired >= 0.999f)
            {
                ReleaseTimeScale();
                return;
            }

            if (GameManager.Instance != null && GameManager.Instance.CurrentState == GameManager.GameState.Paused)
                return;

            bool atNormal = Mathf.Approximately(Time.timeScale, 1f);
            bool atOurs = ownsTimeScale && Mathf.Approximately(Time.timeScale, ownedTimeScale);
            if (!atNormal && !atOurs) return;

            if (!ownsTimeScale || atNormal) baseFixedDeltaTime = Time.fixedDeltaTime;
            ownsTimeScale = true;
            ownedTimeScale = desired;
            Time.timeScale = desired;
            Time.fixedDeltaTime = baseFixedDeltaTime * desired;
        }

        private void ReleaseTimeScale()
        {
            if (!ownsTimeScale) return;
            ownsTimeScale = false;
            if (Mathf.Approximately(Time.timeScale, ownedTimeScale)) Time.timeScale = 1f;
            if (Mathf.Approximately(Time.fixedDeltaTime, baseFixedDeltaTime * ownedTimeScale))
                Time.fixedDeltaTime = baseFixedDeltaTime;
        }

        private void UpdateFps()
        {
            fpsFrames++;
            fpsTime += Time.unscaledDeltaTime;
            if (fpsTime < 0.5f) return;

            if (fpsText != null)
            {
                float fps = fpsFrames / fpsTime;
                fpsText.text = $"{fps:0} fps  ·  {1000f / Mathf.Max(fps, 0.01f):0.0} ms";
            }
            fpsFrames = 0;
            fpsTime = 0f;
        }

        #endregion

        #region Input

        private bool IsTyping()
        {
            if (!IsOpen || EventSystem.current == null) return false;
            GameObject selected = EventSystem.current.currentSelectedGameObject;
            return selected != null && selected.transform.IsChildOf(window.transform) &&
                   selected.TryGetComponent(out TMP_InputField field) && field.isFocused;
        }

        // While a text box is focused, the Player action map is off so typing a preset name
        // doesn't move, jump or attack. Only re-enabled if this panel turned it off.
        private void UpdateInputCapture(bool typing)
        {
            if (typing == disabledPlayerMap) return;
            GameInputManager input = GameInputManager.Instance;
            if (typing)
            {
                if (input != null && input.controls != null && input.controls.Player.enabled)
                {
                    input.controls.Player.Disable();
                    disabledPlayerMap = true;
                }
                return;
            }
            RestoreGameplayInput();
        }

        private void RestoreGameplayInput()
        {
            if (!disabledPlayerMap) return;
            disabledPlayerMap = false;
            GameInputManager input = GameInputManager.Instance;
            if (input != null && input.controls != null && !input.controls.UI.enabled)
                input.controls.Player.Enable();
        }

        // A clicked slider or button keeps UI focus, and the UI module would then move it with
        // WASD/arrows while the player walks. Drop that focus once the click is over.
        private void ReleaseStaleSelection(bool typing)
        {
            if (typing || EventSystem.current == null) return;
            GameObject selected = EventSystem.current.currentSelectedGameObject;
            if (selected == null || !selected.transform.IsChildOf(window.transform)) return;
            if (Mouse.current != null && Mouse.current.leftButton.isPressed) return;
            // Text boxes ignore WASD unless focused, and a box that's just been clicked focuses a frame later.
            if (selected.TryGetComponent(out TMP_InputField _)) return;
            if (selected.TryGetComponent(out TMP_Dropdown dropdown) && dropdown.IsExpanded) return;
            EventSystem.current.SetSelectedGameObject(null);
        }

        #endregion

        #region Helpers

        private static string FormatValue(TuningField field, float value) =>
            field.Kind == TuningFieldKind.Bool
                ? (value >= 0.5f ? "on" : "off")
                : value.ToString("0.###", CultureInfo.InvariantCulture);

        private static void Wire(Button button, UnityAction action)
        {
            if (button != null) button.onClick.AddListener(action);
        }

        private static void HideTemplate(Component template)
        {
            if (template != null) template.gameObject.SetActive(false);
        }

        private static void SetActive(GameObject target, bool active)
        {
            if (target != null && target.activeSelf != active) target.SetActive(active);
        }

        private static void SetText(TMP_Text text, string value)
        {
            if (text != null) text.text = value;
        }

        #endregion
    }
}
#endif
