using UnityEditor;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer.Editor
{
    // Two rows per point so a long list reads like a table: the position, then how its color and position are reached, and its time.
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
            float quarter = (second.width - Gap * 3f) / 4f;
            Rect Cell(int column) => new(second.x + (quarter + Gap) * column, second.y, quarter, lineHeight);
            EditorGUI.PropertyField(Cell(0), property.FindPropertyRelative("color"), GUIContent.none);
            EditorGUI.PropertyField(Cell(1), property.FindPropertyRelative("colorMode"), GUIContent.none);
            EditorGUI.PropertyField(Cell(2), property.FindPropertyRelative("positionMode"), GUIContent.none);
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = TimeLabelWidth;
            EditorGUI.PropertyField(Cell(3), property.FindPropertyRelative("time"));
            EditorGUIUtility.labelWidth = labelWidth;

            EditorGUI.indentLevel = indent;
            EditorGUI.EndProperty();
        }
    }
}
