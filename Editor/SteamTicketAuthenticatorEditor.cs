using System;
using UnityEditor;

namespace Fishworks.NET.Editing
{
    /// <summary>
    /// The inspector of <see cref="SteamTicketAuthenticator"/>: the script row and the authentication timeout with its unit.
    /// </summary>
    [CustomEditor(typeof(SteamTicketAuthenticator))]
    internal sealed class SteamTicketAuthenticatorEditor : UnityEditor.Editor
    {
        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            using (new EditorGUI.DisabledScope(disabled: true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

            SerializedProperty authenticationTimeoutSecondsSerializedProperty = serializedObject.FindProperty("_authenticationTimeoutSeconds");

            FishworksEditorGUI.DrawPropertyFieldWithUnit(authenticationTimeoutSecondsSerializedProperty, "Authentication Timeout", "s");

            // Corrected only while the selection agrees, so one object's value is never written over the others.
            if (!authenticationTimeoutSecondsSerializedProperty.hasMultipleDifferentValues)
                authenticationTimeoutSecondsSerializedProperty.intValue = Math.Max(1, authenticationTimeoutSecondsSerializedProperty.intValue);

            serializedObject.ApplyModifiedProperties();
        }
    }
}
