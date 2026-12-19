using UnityEditor;
using UnityEngine;

namespace JunkLite.Rendering.Editor
{
    /// <summary>
    /// Inspector for JunkLite/Spine/Sprite Smear: the smear sliders first, then the copied Spine properties.
    /// Deliberately not Spine's SpineSpriteShaderGUI: that GUI decides the light mode from the shader name and can
    /// swap the material back to the stock Spine shader. Keywords stay as copied from Cas_R_Material.
    /// </summary>
    public sealed class SpineSpriteSmearShaderGUI : ShaderGUI
    {
        static readonly string[] k_Smear =
        {
            "_SmearStrength", "_SmearMaxLength", "_SmearFalloff", "_SmearSteps", "_SmearEdgeWidth", "_SmearMask", "_SmearMaskOnly",
            "_SmearNoiseScale", "_SmearNoiseAmount", "_SmearJitter",
            "_SmearTint", "_SmearTintAmount",
        };

        static bool s_ShowSpine;

        public override void OnGUI(MaterialEditor editor, MaterialProperty[] props)
        {
            EditorGUILayout.LabelField("Smear", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Motion comes from SpriteSmearDriver on the player. Tail Tint above 1 (HDR) glows through bloom.", MessageType.None);
            foreach (string name in k_Smear)
            {
                MaterialProperty p = FindProperty(name, props, false);
                if (p != null) editor.ShaderProperty(p, p.displayName);
            }

            EditorGUILayout.Space();
            s_ShowSpine = EditorGUILayout.Foldout(s_ShowSpine, "Spine Sprite properties (copied from Cas_R_Material)", true);
            if (!s_ShowSpine) return;

            EditorGUI.indentLevel++;
            foreach (MaterialProperty p in props)
            {
                if ((p.propertyFlags & UnityEngine.Rendering.ShaderPropertyFlags.HideInInspector) != 0) continue;
                if (System.Array.IndexOf(k_Smear, p.name) >= 0) continue;
                editor.ShaderProperty(p, p.displayName);
            }
            EditorGUI.indentLevel--;
            editor.RenderQueueField();
        }
    }
}
