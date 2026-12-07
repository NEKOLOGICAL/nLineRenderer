using UnityEditor;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer.Editor
{
    // Two rows per point so a long list reads like a table: the position, then its color, time and mode.
    [CustomPropertyDrawer(typeof(LinePoint))]
    class LinePointDrawer : PropertyDrawer
    {
        const float Gap = 4f;
        const float TimeLabelWidth = 34f;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return EditorGUIUtility.singleLineHeight * 2f + EditorGUIUtility.standardVerticalSpacing;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            float lineHeight = EditorGUIUtility.singleLineHeight;
            Rect first = EditorGUI.PrefixLabel(new Rect(position.x, position.y, position.width, lineHeight), label);
            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            EditorGUI.PropertyField(first, property.FindPropertyRelative("position"), GUIContent.none);

            Rect second = new(first.x, first.y + lineHeight + EditorGUIUtility.standardVerticalSpacing, first.width, lineHeight);
            float third = (second.width - Gap * 2f) / 3f;
            EditorGUI.PropertyField(new Rect(second.x, second.y, third, lineHeight), property.FindPropertyRelative("color"), GUIContent.none);
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = TimeLabelWidth;
            EditorGUI.PropertyField(new Rect(second.x + third + Gap, second.y, third, lineHeight), property.FindPropertyRelative("time"));
            EditorGUIUtility.labelWidth = labelWidth;
            EditorGUI.PropertyField(new Rect(second.x + (third + Gap) * 2f, second.y, third, lineHeight), property.FindPropertyRelative("mode"), GUIContent.none);

            EditorGUI.indentLevel = indent;
            EditorGUI.EndProperty();
        }
    }
}
