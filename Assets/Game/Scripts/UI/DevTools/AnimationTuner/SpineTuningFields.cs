#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace junklite
{
    public enum TuningFieldKind
    {
        Float,
        Bool
    }

    /// <summary>One tunable value: a float, a bool, or one axis of a Vector2 field.</summary>
    public sealed class TuningField
    {
        public string Path;      // SerializedProperty path, e.g. "runTimeScale" or "holdSquashScale.x"
        public string Label;
        public string Help;
        public TuningFieldKind Kind;
        public float Min;
        public float Max;
    }

    public sealed class TuningSection
    {
        public string Title;
        public readonly List<TuningField> Fields = new();
    }

    /// <summary>
    /// Finds the tunable values of <see cref="SpineAnimationController"/>: every float, bool and
    /// Vector2 field under the headers listed in <see cref="SectionHeaders"/>, in declaration order.
    /// Fields added under those headers later show up in the Animation Tuner with no extra work.
    /// </summary>
    public static class SpineTuningFields
    {
        /// <summary>Header prefixes, matched with StartsWith ("Animation Timing (TimeScale)").</summary>
        public static readonly string[] SectionHeaders =
        {
            "Animation Timing",
            "Locomotion Settings",
            "Attack Animation Settings",
            "Wind-up Squash & Stretch"
            // "Attack Clip Timing" is a per-clip table: SectionsFor builds its rows from the live controller.
        };

        private static List<TuningSection> cached;

        public static IReadOnlyList<TuningSection> Sections => cached ??= Discover();

        private static List<TuningSection> Discover()
        {
            var sections = new List<TuningSection>();
            TuningSection current = null;
            FieldInfo[] fields = typeof(SpineAnimationController).GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

            // Reflection returns fields in declaration order, the same order Unity serializes them in.
            foreach (FieldInfo field in fields)
            {
                foreach (HeaderAttribute header in field.GetCustomAttributes<HeaderAttribute>())
                    current = StartSection(header.header, sections);

                if (current == null || !IsSerialized(field))
                    continue;

                string label = field.GetCustomAttribute<InspectorNameAttribute>()?.displayName
                               ?? ObjectNames.NicifyVariableName(field.Name);
                string help = field.GetCustomAttribute<TooltipAttribute>()?.tooltip;

                if (field.FieldType == typeof(float))
                {
                    var tuning = new TuningField
                    {
                        Path = field.Name,
                        Label = label,
                        Help = string.IsNullOrEmpty(help) ? DefaultHelp(field.Name, label) : help,
                        Kind = TuningFieldKind.Float
                    };
                    ResolveRange(field, tuning);
                    current.Fields.Add(tuning);
                }
                else if (field.FieldType == typeof(bool))
                {
                    current.Fields.Add(new TuningField
                    {
                        Path = field.Name,
                        Label = label,
                        Help = string.IsNullOrEmpty(help) ? $"Turns {label} on or off." : help,
                        Kind = TuningFieldKind.Bool
                    });
                }
                else if (field.FieldType == typeof(Vector2))
                {
                    AddAxis(current, field, label, help, "x", "X");
                    AddAxis(current, field, label, help, "y", "Y");
                }
            }

            sections.RemoveAll(s => s.Fields.Count == 0);
            return sections;
        }

        /// <summary>
        /// The fixed sections plus one "Attack Clip Timing" section built from this controller's per-clip
        /// table: each clip's hold, and the hitbox open/close times for clips without HitboxOn events.
        /// Rows are keyed by SerializedProperty path, so a respawned player maps onto the same rows.
        /// </summary>
        public static IReadOnlyList<TuningSection> SectionsFor(SpineAnimationController target)
        {
            if (target == null) return Sections;
            var list = new List<TuningSection>(Sections);
            TuningSection clips = BuildClipSection(target);
            if (clips.Fields.Count == 0) return list;

            int attackIndex = list.FindIndex(s => s.Title == "Attack Animation Settings");
            list.Insert(attackIndex >= 0 ? attackIndex + 1 : list.Count, clips);
            return list;
        }

        private static TuningSection BuildClipSection(SpineAnimationController target)
        {
            var section = new TuningSection { Title = "Attack Clip Timing" };
            var serialized = new SerializedObject(target);
            SerializedProperty table = serialized.FindProperty("attackClipTimings");
            if (table == null || !table.isArray) return section;

            for (int i = 0; i < table.arraySize; i++)
            {
                SerializedProperty row = table.GetArrayElementAtIndex(i);
                string clip = row.FindPropertyRelative("clip").stringValue;
                if (string.IsNullOrEmpty(clip)) continue;
                string prefix = $"{table.propertyPath}.Array.data[{i}].";

                section.Fields.Add(new TuningField
                {
                    Path = prefix + "holdSeconds",
                    Label = $"{clip} Hold",
                    Help = $"Seconds {clip} plays slowed (Hold Slow Speed) from each of its Hold events (Spine), planted. 0 = no slow-down.",
                    Kind = TuningFieldKind.Float,
                    Min = 0f,
                    Max = 1f
                });
                AddClipRow(section, prefix + "windupSpeed", $"{clip} Windup Speed",
                    $"Playback speed of {clip} before Speed Split (times the attack speed). Below 1 = slower wind-up, with a squash. 0 or 1 = normal.", 0f, 2f);
                AddClipRow(section, prefix + "strikeSpeed", $"{clip} Strike Speed",
                    $"Playback speed of {clip} from Speed Split on. Above 1 = it snaps forward, with a stretch. 0 or 1 = normal.", 0f, 3f);
                AddClipRow(section, prefix + "speedSplit", $"{clip} Speed Split",
                    $"Where {clip} switches from Windup Speed to Strike Speed, as a fraction of its length (0.5 = halfway).", 0f, 1f);
                AddClipRow(section, prefix + "squashStrength", $"{clip} Squash Strength",
                    $"Times the Wind-up Squash & Stretch amount on {clip}. 0 or 1 = as set there.", 0f, 8f);
                AddClipRow(section, prefix + "nextHitDelay", $"{clip} Next Hit Delay",
                    $"Ground string only: extra seconds after {clip} before the next hit can start. The input buffer and string window grow by the same amount. 0 = none.", 0f, 0.5f);

                if (target.ClipHasHitboxEvents(clip)) continue;
                section.Fields.Add(new TuningField
                {
                    Path = prefix + "hitboxOnAt",
                    Label = $"{clip} Hitbox On At",
                    Help = $"{clip} has no HitboxOn event: clip seconds where its hitbox opens. 0 = at the start.",
                    Kind = TuningFieldKind.Float,
                    Min = 0f,
                    Max = 1.5f
                });
                section.Fields.Add(new TuningField
                {
                    Path = prefix + "hitboxOffAt",
                    Label = $"{clip} Hitbox Off At",
                    Help = $"{clip} has no HitboxOff event: clip seconds where its hitbox closes. 0 = at the clip's end.",
                    Kind = TuningFieldKind.Float,
                    Min = 0f,
                    Max = 1.5f
                });
            }
            return section;
        }

        private static void AddClipRow(TuningSection section, string path, string label, string help, float min, float max) =>
            section.Fields.Add(new TuningField { Path = path, Label = label, Help = help, Kind = TuningFieldKind.Float, Min = min, Max = max });

        private static TuningSection StartSection(string header, List<TuningSection> sections)
        {
            foreach (string wanted in SectionHeaders)
            {
                if (!header.StartsWith(wanted, StringComparison.OrdinalIgnoreCase))
                    continue;
                var section = new TuningSection { Title = wanted };
                sections.Add(section);
                return section;
            }
            return null;
        }

        private static bool IsSerialized(FieldInfo field)
        {
            if (field.IsDefined(typeof(NonSerializedAttribute)) || field.IsDefined(typeof(HideInInspector)))
                return false;
            return field.IsPublic || field.IsDefined(typeof(SerializeField));
        }

        private static void AddAxis(TuningSection section, FieldInfo field, string label, string help,
            string axis, string axisLabel)
        {
            string axisHelp = axisLabel == "X" ? "width" : "height";
            section.Fields.Add(new TuningField
            {
                Path = $"{field.Name}.{axis}",
                Label = $"{label} {axisLabel}",
                Help = string.IsNullOrEmpty(help)
                    ? $"{label}, {axisHelp}. 1 = normal size."
                    : $"{help} ({axisLabel} = {axisHelp}.)",
                Kind = TuningFieldKind.Float,
                Min = 0.5f,
                Max = 1.5f
            });
        }

        // Slider range: the field's [Range] if it has one, otherwise a sensible guess from its name.
        // The number box still accepts values outside the slider.
        private static void ResolveRange(FieldInfo field, TuningField tuning)
        {
            RangeAttribute range = field.GetCustomAttribute<RangeAttribute>();
            if (range != null)
            {
                tuning.Min = range.min;
                tuning.Max = range.max;
                return;
            }

            string name = field.Name.ToLowerInvariant();
            float min = 0f, max;
            if (name.Contains("threshold") || name.Contains("ratio") || name.Contains("portion")) max = 1f;
            else if (name.Contains("apexspeed")) max = 5f;
            else if (name.Contains("timescale") || name.Contains("speed")) { min = 0.1f; max = 3f; }
            else if (name.Contains("cooldown") || name.Contains("runtime")) max = 2f;
            else if (name.Contains("blend") || name.Contains("mix") || name.Contains("delay") ||
                     name.Contains("duration") || name.Contains("time")) max = 1f;
            else max = 2f;

            MinAttribute minAttribute = field.GetCustomAttribute<MinAttribute>();
            if (minAttribute != null) min = Mathf.Max(min, minAttribute.min);
            tuning.Min = min;
            tuning.Max = max;
        }

        private static string DefaultHelp(string fieldName, string label)
        {
            if (fieldName.EndsWith("TimeScale", StringComparison.Ordinal))
            {
                string clip = label.Replace(" Time Scale", string.Empty);
                return $"Playback speed of the {clip} clip. 1 = normal, 2 = twice as fast, 0.5 = half speed.";
            }
            return $"{label}.";
        }
    }
}
#endif
