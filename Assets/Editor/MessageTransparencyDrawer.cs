using LLMUnitySamples;
using UnityEditor;
using UnityEngine;

[CustomPropertyDrawer(typeof(ChatBot.MessageTransparencyAttribute))]
public sealed class MessageTransparencyDrawer : PropertyDrawer
{
    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        return EditorGUIUtility.singleLineHeight + 92f;
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        var row = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
        EditorGUI.Slider(row, property, 0f, 100f, label);
        var chat = (ChatBot)property.serializedObject.targetObject;
        float opacity = 1f - property.floatValue / 100f;
        row.y += row.height + 4f;
        row.height = 36f;
        row.width = (row.width - 4f) / 2f;
        Preview(row, "Player", chat.playerMaterial, chat.playerColor, opacity);
        row.x += row.width + 4f;
        Preview(row, "AI", chat.aiMaterial, chat.aiColor, opacity);
        var button = new Rect(position.x, row.yMax + 4f, position.width, 20f);
        using (new EditorGUI.DisabledScope(!Application.IsPlaying(chat)))
        {
            if (GUI.Button(button, "Preview in Game (Play Mode)"))
                chat.PreviewMessages();
            var camera = Application.IsPlaying(chat) ? Camera.main : null;
            if (camera != null)
            {
                button.y += 24f;
                button.width = (button.width - 8f) / 3f;
                if (GUI.Button(button, "Light")) camera.backgroundColor = new Color(0.90f, 0.92f, 0.95f);
                button.x += button.width + 4f;
                if (GUI.Button(button, "Dark")) camera.backgroundColor = new Color(0.16f, 0.18f, 0.22f);
                button.x += button.width + 4f;
                EditorGUI.BeginChangeCheck();
                var tint = EditorGUI.ColorField(button, camera.backgroundColor);
                if (EditorGUI.EndChangeCheck()) camera.backgroundColor = tint;
            }
        }
    }

    // A checkerboard makes the background opacity visible even without a running chat.
    private static void Preview(Rect area, string text, Material material, Color color, float opacity)
    {
        for (int x = 0; x * 12 < area.width; x++)
        {
            for (int y = 0; y < 3; y++)
            {
                float shade = (x + y) % 2 == 0 ? 0.38f : 0.62f;
                EditorGUI.DrawRect(new Rect(area.x + x * 12, area.y + y * 12,
                    Mathf.Min(12, area.width - x * 12), 12), new Color(shade, shade, shade));
            }
        }
        if (material != null && material.HasProperty("_MainColor"))
        {
            opacity *= color.a;
            color = material.GetColor("_MainColor");
        }
        color.a *= opacity;
        EditorGUI.DrawRect(area, color);
        EditorGUI.DropShadowLabel(area, text);
    }
}
