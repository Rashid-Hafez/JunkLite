#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace junklite
{
    /// <summary>A named set of Animation Tuner values (field path to value, bools as 0/1).</summary>
    public sealed class AnimationTuningPreset
    {
        public string Name;
        public string AssetPath; // null for the built-in "prefab" entry, which has no file
        public Dictionary<string, float> Values;

        public bool IsFile => !string.IsNullOrEmpty(AssetPath);
    }

    /// <summary>
    /// Saves Animation Tuner presets as small JSON files in the project, so they survive Play Mode
    /// and reach teammates through git. Field names are the keys, so a renamed or removed field is
    /// skipped instead of breaking old presets.
    /// </summary>
    public static class AnimationTuningPresetStore
    {
        public const string Folder = "Assets/Game/Dev/Animation Tuner/Presets";
        public const string BackupName = "Backup before last apply";
        private const int MaxNameLength = 40;

        [Serializable]
        private sealed class PresetFile
        {
            public int version = 1;
            public string name;
            public string savedAt;
            public List<Entry> values = new();
        }

        [Serializable]
        private struct Entry
        {
            public string key;
            public float value;
        }

        public static List<AnimationTuningPreset> LoadAll()
        {
            var presets = new List<AnimationTuningPreset>();
            if (!Directory.Exists(Folder))
                return presets;

            foreach (string path in Directory.GetFiles(Folder, "*.json"))
            {
                try
                {
                    PresetFile file = JsonUtility.FromJson<PresetFile>(File.ReadAllText(path));
                    if (file == null || file.values == null) continue;

                    var values = new Dictionary<string, float>(file.values.Count);
                    foreach (Entry entry in file.values)
                        if (!string.IsNullOrEmpty(entry.key)) values[entry.key] = entry.value;

                    presets.Add(new AnimationTuningPreset
                    {
                        Name = string.IsNullOrWhiteSpace(file.name) ? Path.GetFileNameWithoutExtension(path) : file.name,
                        AssetPath = path.Replace('\\', '/'),
                        Values = values
                    });
                }
                catch (Exception exception)
                {
                    Debug.LogWarning($"[AnimationTuner] Skipped unreadable preset '{path}': {exception.Message}");
                }
            }

            return presets.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Writes the preset, replacing a preset with the same name.</summary>
        public static AnimationTuningPreset Save(string name, IReadOnlyDictionary<string, float> values)
        {
            name = name.Trim();
            Directory.CreateDirectory(Folder);

            var file = new PresetFile
            {
                name = name,
                savedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
            };
            foreach (KeyValuePair<string, float> pair in values.OrderBy(p => p.Key, StringComparer.Ordinal))
                file.values.Add(new Entry { key = pair.Key, value = pair.Value });

            string path = $"{Folder}/{FileNameFor(name)}.json";
            File.WriteAllText(path, JsonUtility.ToJson(file, true));
            AssetDatabase.ImportAsset(path); // creates the .meta so the file can be committed

            return new AnimationTuningPreset
            {
                Name = name,
                AssetPath = path,
                Values = values.ToDictionary(p => p.Key, p => p.Value)
            };
        }

        /// <summary>Moves the preset file to the OS trash, so a mistaken delete can be recovered.</summary>
        public static bool Delete(AnimationTuningPreset preset)
        {
            if (preset == null || !preset.IsFile) return false;
            return AssetDatabase.MoveAssetToTrash(preset.AssetPath);
        }

        public static bool Exists(string name) =>
            File.Exists($"{Folder}/{FileNameFor(name.Trim())}.json");

        public static bool IsValidName(string name, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(name))
                error = "Enter a preset name first.";
            else if (name.Trim().Length > MaxNameLength)
                error = $"Keep the name under {MaxNameLength} characters.";
            else if (FileNameFor(name.Trim()).Trim('_').Length == 0)
                error = "Use letters or numbers in the name.";
            return error == null;
        }

        private static string FileNameFor(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            var chars = name.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
            return new string(chars);
        }
    }
}
#endif
