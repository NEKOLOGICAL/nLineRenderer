using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer.Editor
{
    [CustomEditor(typeof(NLineRenderer)), CanEditMultipleObjects]
    class NLineRendererEditor : UnityEditor.Editor
    {
        static bool lineOpen = true;
        static bool pointsOpen = true;
        static bool facingOpen = true;
        static bool fadeOpen = true;

        ReorderableList points;

        // Drawn without the array's own foldout and header, so the section is the only title above the points.
        void OnEnable()
        {
            SerializedProperty property = serializedObject.FindProperty("m_Points");
            points = new ReorderableList(serializedObject, property, true, false, true, true)
            {
                elementHeightCallback = index => EditorGUI.GetPropertyHeight(property.GetArrayElementAtIndex(index)) + 4f,
                drawElementCallback = (rect, index, active, focused) =>
                {
                    rect.y += 2f;
                    rect.height -= 4f;
                    EditorGUI.PropertyField(rect, property.GetArrayElementAtIndex(index), new GUIContent($"Point {index}"));
                },
            };
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            if (Section("Line", ref lineOpen))
            {
                Field("m_Width");
                Field("m_LengthDivisions");
                Field("m_AngleDivisions");
            }

            if (Section("Points", ref pointsOpen))
            {
                points.DoLayoutList();
            }

            if (Section("Facing", ref facingOpen))
            {
                SerializedProperty facing = Field("m_Facing");
                if (facing.hasMultipleDifferentValues || facing.enumValueIndex == (int)LineFacing.Camera)
                {
                    Field("m_Camera");
                }
            }

            if (Section("Fade", ref fadeOpen))
            {
                Field("m_FadeMode");
                Field("m_VisibleStart");
                Field("m_VisibleEnd");
                Field("m_FadeIn");
                Field("m_FadeOut");
            }

            serializedObject.ApplyModifiedProperties();
        }

        static bool Section(string label, ref bool open)
        {
            open = EditorGUILayout.Foldout(open, label, true, EditorStyles.foldoutHeader);
            return open;
        }

        SerializedProperty Field(string name)
        {
            SerializedProperty property = serializedObject.FindProperty(name);
            EditorGUILayout.PropertyField(property);
            return property;
        }
    }
}
