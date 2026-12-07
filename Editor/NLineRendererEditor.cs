using UnityEditor;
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
                Field("m_Positions");
                Field("m_Colors");
                Field("m_Times");
                Field("m_Modes");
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

        // A plain foldout in the header style, since foldout header groups cannot hold the arrays' own foldouts.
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
