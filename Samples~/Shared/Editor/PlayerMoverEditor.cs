using UnityEditor;

namespace Fishworks.NET.Samples.Editor
{
    /// <summary>
    /// Inspector for <see cref="PlayerMover"/>: the move speed, the height above the ground, and when and where a fallen object is put back.
    /// </summary>
    [CustomEditor(typeof(PlayerMover))]
    public class PlayerMoverEditor : UnityEditor.Editor
    {
        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            EditorGUILayout.PropertyField(serializedObject.FindProperty("_moveSpeed"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_groundOffset"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_respawnHeight"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_respawnPosition"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
