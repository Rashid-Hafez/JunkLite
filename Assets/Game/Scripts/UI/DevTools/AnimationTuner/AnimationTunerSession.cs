#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace junklite
{
    /// <summary>
    /// Reads and writes the tunable values of one live <see cref="SpineAnimationController"/>
    /// through a SerializedObject, so the controller's fields keep their layout and prefab data.
    /// Owns the Play-start snapshot, the undo stack and writing values back into the source prefab.
    /// No UI: <see cref="AnimationTunerPanel"/> binds to it.
    /// </summary>
    public sealed class AnimationTunerSession
    {
        private const int MaxUndoSteps = 200;
        private const float UndoMergeSeconds = 0.6f;

        private readonly SerializedObject serialized;
        private readonly Dictionary<string, SerializedProperty> properties = new();
        // Mirror of the live values, so they stay readable after the player is destroyed (respawn).
        private readonly Dictionary<string, float> current = new();
        private readonly List<List<KeyValuePair<string, float>>> undoSteps = new();
        private Dictionary<string, float> startValues;
        private string lastUndoPath;
        private float lastUndoTime;

        public SpineAnimationController Target { get; }
        public GameObject SourcePrefab { get; }
        public IReadOnlyList<TuningSection> Sections { get; }
        public bool CanUndo => undoSteps.Count > 0;

        public AnimationTunerSession(SpineAnimationController target, GameObject sourcePrefab)
        {
            Target = target;
            SourcePrefab = sourcePrefab;
            Sections = SpineTuningFields.SectionsFor(target);
            serialized = new SerializedObject(target);
            foreach (TuningSection section in Sections)
            foreach (TuningField field in section.Fields)
            {
                SerializedProperty property = serialized.FindProperty(field.Path);
                if (property != null) properties[field.Path] = property;
            }
            Pull();
            startValues = Capture();
        }

        public IReadOnlyDictionary<string, float> StartSnapshot => startValues;

        /// <summary>Keeps the first player's start values when a respawned player takes over.</summary>
        public void AdoptStartValues(IReadOnlyDictionary<string, float> values)
        {
            if (values == null) return;
            startValues = new Dictionary<string, float>(current);
            foreach (KeyValuePair<string, float> pair in values)
                if (startValues.ContainsKey(pair.Key)) startValues[pair.Key] = pair.Value;
        }

        public void ClearUndo()
        {
            undoSteps.Clear();
            lastUndoPath = null;
        }

        public bool IsValid => Target != null;

        public bool Has(TuningField field) => current.ContainsKey(field.Path);

        public float Get(TuningField field) =>
            current.TryGetValue(field.Path, out float value) ? value : 0f;

        public float StartValue(TuningField field) =>
            startValues.TryGetValue(field.Path, out float value) ? value : Get(field);

        public bool IsChangedFromStart(TuningField field) => !Approximately(Get(field), StartValue(field));

        /// <summary>Re-reads the component, picking up edits made in the Inspector meanwhile.</summary>
        public void Pull()
        {
            if (Target == null) return;
            serialized.Update();
            foreach (KeyValuePair<string, SerializedProperty> pair in properties)
                current[pair.Key] = Read(pair.Value);
        }

        public void Set(TuningField field, float value)
        {
            if (!properties.TryGetValue(field.Path, out SerializedProperty property)) return;
            float old = current[field.Path];
            if (Approximately(old, value)) return;

            // A slider drag sends many changes; merge them into one undo step.
            bool merge = lastUndoPath == field.Path && Time.unscaledTime - lastUndoTime < UndoMergeSeconds &&
                         undoSteps.Count > 0;
            if (!merge)
                PushUndo(new List<KeyValuePair<string, float>> { new(field.Path, old) });
            lastUndoPath = field.Path;
            lastUndoTime = Time.unscaledTime;

            WriteLive(field.Path, property, value);
            Commit();
        }

        /// <summary>Applies a whole preset as one undo step. Keys the controller no longer has are skipped.</summary>
        public void Apply(IReadOnlyDictionary<string, float> values)
        {
            var step = new List<KeyValuePair<string, float>>();
            foreach (KeyValuePair<string, float> pair in values)
            {
                if (!properties.TryGetValue(pair.Key, out SerializedProperty property)) continue;
                float old = current[pair.Key];
                if (Approximately(old, pair.Value)) continue;
                step.Add(new KeyValuePair<string, float>(pair.Key, old));
                WriteLive(pair.Key, property, pair.Value);
            }

            if (step.Count == 0) return;
            PushUndo(step);
            lastUndoPath = null;
            Commit();
        }

        public bool Undo()
        {
            if (undoSteps.Count == 0) return false;
            List<KeyValuePair<string, float>> step = undoSteps[^1];
            undoSteps.RemoveAt(undoSteps.Count - 1);
            foreach (KeyValuePair<string, float> pair in step)
                if (properties.TryGetValue(pair.Key, out SerializedProperty property))
                    WriteLive(pair.Key, property, pair.Value);
            lastUndoPath = null;
            Commit();
            return true;
        }

        public void RevertToStart() => Apply(startValues);

        public Dictionary<string, float> Capture()
        {
            return new Dictionary<string, float>(current);
        }

        /// <summary>True when every value this controller has matches the given set.</summary>
        public bool Matches(IReadOnlyDictionary<string, float> values)
        {
            if (values == null) return false;
            foreach (KeyValuePair<string, float> pair in current)
            {
                if (!values.TryGetValue(pair.Key, out float value)) continue;
                if (!Approximately(pair.Value, value)) return false;
            }
            return true;
        }

        /// <summary>The values saved in the source prefab asset (the "prefab" preset).</summary>
        public Dictionary<string, float> ReadPrefabValues()
        {
            SpineAnimationController prefabController = PrefabController();
            if (prefabController == null) return null;

            var prefabObject = new SerializedObject(prefabController);
            var values = new Dictionary<string, float>(properties.Count);
            foreach (string path in properties.Keys)
            {
                SerializedProperty property = prefabObject.FindProperty(path);
                if (property != null) values[path] = Read(property);
            }
            return values;
        }

        /// <summary>
        /// Writes the current values into the source prefab asset, so every scene spawns with them.
        /// The values become the new start values (nothing shows as changed afterwards).
        /// </summary>
        public bool ApplyToPrefab(out string message)
        {
            SpineAnimationController prefabController = PrefabController();
            if (prefabController == null)
            {
                message = "Couldn't find the player prefab to write to.";
                return false;
            }

            var prefabObject = new SerializedObject(prefabController);
            foreach (KeyValuePair<string, float> pair in current)
            {
                SerializedProperty property = prefabObject.FindProperty(pair.Key);
                if (property != null) Write(property, pair.Value);
            }

            prefabObject.ApplyModifiedProperties();
            AssetDatabase.SaveAssetIfDirty(SourcePrefab);
            startValues = Capture();
            message = $"Applied to {SourcePrefab.name}. Every scene now spawns with these values.";
            return true;
        }

        private SpineAnimationController PrefabController() =>
            SourcePrefab != null ? SourcePrefab.GetComponentInChildren<SpineAnimationController>(true) : null;

        private void PushUndo(List<KeyValuePair<string, float>> step)
        {
            undoSteps.Add(step);
            if (undoSteps.Count > MaxUndoSteps) undoSteps.RemoveAt(0);
        }

        private void WriteLive(string path, SerializedProperty property, float value)
        {
            current[path] = value;
            Write(property, value);
        }

        // Live edits skip the Editor's undo stack: a slider drag would flood it.
        private void Commit()
        {
            if (Target == null) return;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Target.RefreshTuning();
        }

        private static float Read(SerializedProperty property) =>
            property.propertyType == SerializedPropertyType.Boolean
                ? (property.boolValue ? 1f : 0f)
                : property.floatValue;

        private static void Write(SerializedProperty property, float value)
        {
            if (property.propertyType == SerializedPropertyType.Boolean)
                property.boolValue = value >= 0.5f;
            else
                property.floatValue = value;
        }

        private static bool Approximately(float a, float b) => Mathf.Abs(a - b) < 0.0005f;
    }
}
#endif
