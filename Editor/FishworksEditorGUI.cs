using System;
using UnityEditor;
using UnityEngine;

namespace Fishworks.NET.Editing
{
    /// <summary>
    /// The drawing helpers the Fishworks.NET inspectors share: collapsible sections, and fields that carry their unit.
    /// </summary>
    internal static class FishworksEditorGUI
    {
        /// <summary>
        /// The session key prefix that records whether each section is expanded, followed by the section's title.
        /// </summary>
        private const string SectionExpandedSessionKeyPrefix = "Fishworks.NET.Section.";
        /// <summary>
        /// The bytes in one kibibyte, the unit byte counts are entered in.
        /// </summary>
        private const long KibibyteBytes = 1024L;
        /// <summary>
        /// The gap between a unit and the right edge of its field.
        /// </summary>
        private const float UnitPadding = 4f;
        /// <summary>
        /// The width of the foldout arrow, where a section's title starts.
        /// </summary>
        private const float FoldoutArrowWidth = 15f;

        /// <summary>
        /// Draws a section's title as a bold foldout, with its summary in the value column while it is collapsed.
        /// </summary>
        /// <param name="title">The section's name, which also keys its stored state.</param>
        /// <param name="summary">A one-line reading of the section's values.</param>
        /// <param name="isExpandedByDefault">Whether the section starts expanded before anyone has toggled it.</param>
        /// <returns><see langword="true"/> when the section is expanded and its contents should be drawn.</returns>
        /// <remarks>Expansion is kept for the editor session, shared by every inspector, as Unity keeps its own foldouts.</remarks>
        public static bool DrawSection(string title, string summary, bool isExpandedByDefault = true)
        {
            string sessionKey = $"{SectionExpandedSessionKeyPrefix}{title}";
            bool isExpanded = SessionState.GetBool(sessionKey, isExpandedByDefault);
            Rect rowRect = EditorGUILayout.GetControlRect();

            // The foldout spans the row with no text, so the whole row toggles, and the title is drawn bold over it.
            bool isNowExpanded = EditorGUI.Foldout(rowRect, isExpanded, GUIContent.none, toggleOnLabelClick: true);
            Rect titleRect = new(rowRect.x + FoldoutArrowWidth, rowRect.y, EditorGUIUtility.labelWidth - FoldoutArrowWidth, rowRect.height);

            EditorGUI.LabelField(titleRect, title, EditorStyles.boldLabel);

            if (!isNowExpanded)
            {
                Rect summaryRect = new(rowRect.x + EditorGUIUtility.labelWidth + 2f, rowRect.y, rowRect.width - EditorGUIUtility.labelWidth - 2f, rowRect.height);

                EditorGUI.LabelField(summaryRect, summary, EditorStyles.miniLabel);
            }

            if (isNowExpanded != isExpanded)
                SessionState.SetBool(sessionKey, isNowExpanded);

            return isNowExpanded;
        }

        /// <summary>
        /// Draws a property under its own label, with its unit at the right of the field.
        /// </summary>
        /// <param name="serializedProperty">The property to draw.</param>
        /// <param name="label">The label, used in place of the property's name, which already carries the unit.</param>
        /// <param name="unit">The unit, such as "s".</param>
        public static void DrawPropertyFieldWithUnit(SerializedProperty serializedProperty, string label, string unit)
        {
            Rect rowRect = EditorGUILayout.GetControlRect();

            EditorGUI.PropertyField(rowRect, serializedProperty, new GUIContent(label, serializedProperty.tooltip));
            DrawUnit(rowRect, unit);
        }

        /// <summary>
        /// Draws an unsigned integer property through a long field, with its unit at the right of the field.
        /// </summary>
        /// <param name="unsignedSerializedProperty">The <see cref="uint"/> or <see cref="ulong"/> property to draw.</param>
        /// <param name="label">The label, used in place of the property's name.</param>
        /// <param name="unit">The unit, such as "ms", or an empty string for none.</param>
        /// <param name="maximumValue">The largest value the property can hold and a long can carry.</param>
        /// <remarks>Unity's <c>uintValue</c> and <c>ulongValue</c> are not available in every supported editor, so the value is written through <c>longValue</c>.</remarks>
        public static void DrawUnsignedFieldWithUnit(SerializedProperty unsignedSerializedProperty, string label, string unit, long maximumValue)
        {
            Rect rowRect = EditorGUILayout.GetControlRect();

            using (EditorGUI.PropertyScope propertyScope = new(rowRect, new GUIContent(label, unsignedSerializedProperty.tooltip), unsignedSerializedProperty))
            {
                EditorGUI.BeginChangeCheck();
                EditorGUI.showMixedValue = unsignedSerializedProperty.hasMultipleDifferentValues;

                long value = EditorGUI.LongField(rowRect, propertyScope.content, unsignedSerializedProperty.longValue);

                EditorGUI.showMixedValue = false;

                if (EditorGUI.EndChangeCheck())
                    unsignedSerializedProperty.longValue = Math.Clamp(value, 0L, maximumValue);
            }

            if (unit.Length > 0)
                DrawUnit(rowRect, unit);
        }

        /// <summary>
        /// Draws a link-styled button that opens a web page.
        /// </summary>
        /// <param name="text">The link's text.</param>
        /// <param name="url">The page the link opens.</param>
        public static void DrawLinkButton(string text, string url)
        {
            bool isClicked = GUILayout.Button(text, EditorStyles.linkLabel, GUILayout.ExpandWidth(false));

            EditorGUIUtility.AddCursorRect(GUILayoutUtility.GetLastRect(), MouseCursor.Link);

            if (isClicked)
                Application.OpenURL(url);
        }

        /// <summary>
        /// Draws a unit at the right of a field already drawn in a row.
        /// </summary>
        /// <param name="rowRect">The row the field was drawn in.</param>
        /// <param name="unit">The unit.</param>
        /// <remarks>The unit is measured and placed against the field's right edge, since the shared mini label style aligns left.</remarks>
        public static void DrawUnit(Rect rowRect, string unit)
        {
            GUIContent unitGuiContent = new(unit);
            float unitWidth = EditorStyles.miniLabel.CalcSize(unitGuiContent).x;

            GUI.Label(new Rect(rowRect.xMax - unitWidth - UnitPadding, rowRect.y, unitWidth, rowRect.height), unitGuiContent, EditorStyles.miniLabel);
        }

        /// <summary>
        /// Draws a byte count entered in kibibytes, with its unit at the right of the field.
        /// </summary>
        /// <param name="bytesSerializedProperty">The <see cref="uint"/> property holding the count in bytes.</param>
        /// <param name="label">The label, used in place of the property's name, which says bytes.</param>
        /// <param name="unit">The unit, such as "KiB/s".</param>
        /// <remarks>
        /// The property stays in bytes, so the API and saved values are unchanged. A count set from code that is not a whole number of
        /// kibibytes reads rounded down here, and is only rewritten once it is edited.
        /// </remarks>
        public static void DrawKibibyteField(SerializedProperty bytesSerializedProperty, string label, string unit)
        {
            Rect rowRect = EditorGUILayout.GetControlRect();

            using (EditorGUI.PropertyScope propertyScope = new(rowRect, new GUIContent(label, bytesSerializedProperty.tooltip), bytesSerializedProperty))
            {
                EditorGUI.BeginChangeCheck();
                EditorGUI.showMixedValue = bytesSerializedProperty.hasMultipleDifferentValues;

                long kibibytes = EditorGUI.LongField(rowRect, propertyScope.content, bytesSerializedProperty.longValue / KibibyteBytes);

                EditorGUI.showMixedValue = false;

                if (EditorGUI.EndChangeCheck())
                    bytesSerializedProperty.longValue = Math.Clamp(kibibytes, 0L, uint.MaxValue / KibibyteBytes) * KibibyteBytes;
            }

            DrawUnit(rowRect, unit);
        }
    }
}
