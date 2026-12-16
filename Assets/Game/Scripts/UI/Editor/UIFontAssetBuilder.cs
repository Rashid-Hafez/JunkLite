#if UNITY_EDITOR
using TMPro;
using UnityEditor;
using UnityEngine;

namespace junklite
{
    public static class UIFontAssetBuilder
    {
        private const string FontsFolder = "Assets/Game/New UI/Fonts";
        private const string OverlayShaderName = "TextMeshPro/Mobile/Distance Field Overlay";

        [MenuItem("JunkLite/UI/Rebuild New UI Font Assets")]
        public static void Rebuild()
        {
            Build("Play-Regular.ttf", "Play-Regular SDF.asset");
            Build("ZuumeEdge-Regular.ttf", "ZuumeEdge-Regular SDF.asset");
            Build("Satoshi-Variable.ttf", "Satoshi-Variable SDF TMP.asset");
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("Rebuilt JunkLite New UI TMP font assets.");
        }

        private static void Build(string ttfName, string sdfName)
        {
            Font source = AssetDatabase.LoadAssetAtPath<Font>($"{FontsFolder}/{ttfName}");
            if (source == null)
            {
                Debug.LogWarning($"Missing source font {FontsFolder}/{ttfName}");
                return;
            }

            string sdfPath = $"{FontsFolder}/{sdfName}";
            TMP_FontAsset existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(sdfPath);
            if (existing != null)
            {
                // Rebuild in place. Deleting and re-creating the asset gave it a new GUID, which
                // broke every prefab, scene and UIFontCatalog reference to it (2026-12-14).
                RebuildInPlace(existing, source);
                return;
            }

            TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(source);

            AssetDatabase.CreateAsset(fontAsset, sdfPath);
            if (fontAsset.atlasTexture != null)
                AssetDatabase.AddObjectToAsset(fontAsset.atlasTexture, fontAsset);
            if (fontAsset.material != null)
            {
                Shader overlay = Shader.Find(OverlayShaderName);
                if (overlay != null)
                    fontAsset.material.shader = overlay;
                AssetDatabase.AddObjectToAsset(fontAsset.material, fontAsset);
            }

            EditorUtility.SetDirty(fontAsset);
        }

        /// <summary>Clears the glyph cache and re-adds printable ASCII, keeping the asset, its GUID and its sub-assets.</summary>
        private static void RebuildInPlace(TMP_FontAsset fontAsset, Font source)
        {
            var serialized = new SerializedObject(fontAsset);
            SerializedProperty sourceFont = serialized.FindProperty("m_SourceFontFile");
            if (sourceFont != null && sourceFont.objectReferenceValue != source)
            {
                sourceFont.objectReferenceValue = source;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            fontAsset.atlasPopulationMode = AtlasPopulationMode.Dynamic;
            fontAsset.ClearFontAssetData(true);
            if (!fontAsset.TryAddCharacters(PrintableAscii, out string missing) && !string.IsNullOrEmpty(missing))
                Debug.LogWarning($"{fontAsset.name}: the source font has no glyphs for \"{missing}\".");

            if (fontAsset.material != null)
            {
                Shader overlay = Shader.Find(OverlayShaderName);
                if (overlay != null)
                    fontAsset.material.shader = overlay;
            }

            EditorUtility.SetDirty(fontAsset);
        }

        private static readonly string PrintableAscii = BuildPrintableAscii();

        private static string BuildPrintableAscii()
        {
            var chars = new char[126 - 32 + 1];
            for (int i = 0; i < chars.Length; i++)
                chars[i] = (char)(32 + i);
            return new string(chars);
        }
    }
}
#endif
