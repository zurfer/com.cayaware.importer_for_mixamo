using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Cayaware.MixamoImporter.EditorTools
{
    /// <summary>
    /// Inspector for <see cref="MixamoImporterSettings"/>. Draws the folder list
    /// as a reorderable list with a validated folder picker per entry and inline
    /// help boxes that surface configuration problems before any import runs.
    /// </summary>
    [CustomEditor(typeof(MixamoImporterSettings))]
    public sealed class MixamoImporterSettingsEditor : UnityEditor.Editor
    {
        // ------------------------------------------------------------------
        // Row layout constants
        // ------------------------------------------------------------------

        // Width of the "Browse..." button at the end of each row.
        private const float BrowseButtonWidth = 70f;
        // Gap between the folder field and the browse button.
        private const float BrowseButtonGap = 4f;
        // Indentation of the help boxes under the row they belong to.
        private const float HelpBoxIndent = 16f;
        // Vertical padding between the visual blocks of one row.
        private const float RowSpacing = 2f;

        // ------------------------------------------------------------------
        // Validation model
        // ------------------------------------------------------------------

        private enum FolderIssue
        {
            None,
            Empty,
            OutsideProject,
            Missing,
        }

        private struct FolderValidation
        {
            public FolderIssue issue;
            // Normalized "Assets/..." form of the path, or null when the raw
            // input cannot be normalized (empty / outside the project).
            public string normalized;
            // True when another entry normalizes to the same folder.
            public bool duplicate;
        }

        private ReorderableList _list;
        // Cached per-row validation, rebuilt whenever the list changes.
        private readonly List<FolderValidation> _validation = new List<FolderValidation>();
        private bool _validationDirty = true;

        // ------------------------------------------------------------------
        // Unity callbacks
        // ------------------------------------------------------------------

        private void OnEnable()
        {
            _list = new ReorderableList(serializedObject, serializedObject.FindProperty("folders"),
                draggable: true, displayHeader: true, displayAddButton: true, displayRemoveButton: true) {
                drawHeaderCallback = DrawListHeader,
                drawElementCallback = DrawElement,
                elementHeightCallback = GetElementHeight,
                onAddCallback = OnAddElement,
                onRemoveCallback = OnRemoveElement,
            };
            _validationDirty = true;
        }

        private void OnDisable()
        {
            // Drop the callbacks so a stale list cannot draw after the editor
            // is destroyed.
            if (_list != null) {
                _list.drawElementCallback = null;
                _list.elementHeightCallback = null;
                _list.drawHeaderCallback = null;
                _list.onAddCallback = null;
                _list.onRemoveCallback = null;
            }
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("verboseDebug"));
            EditorGUILayout.Space(4f);

            if (_validationDirty)
                RebuildValidation();

            _list.DoLayoutList();
            EditorGUILayout.Space(4f);

            DrawSummary();

            serializedObject.ApplyModifiedProperties();
        }

        // ------------------------------------------------------------------
        // List drawing
        // ------------------------------------------------------------------

        private void DrawListHeader(Rect rect)
        {
            EditorGUI.LabelField(rect, "Configured Folders");
        }

        private void DrawElement(Rect rect, int index, bool isActive, bool isFocused)
        {
            var element = _list.serializedProperty.GetArrayElementAtIndex(index);
            var folderPath = element.FindPropertyRelative("folderPath");
            var avatar = element.FindPropertyRelative("avatar");

            float rowHeight = EditorGUIUtility.singleLineHeight;
            float y = rect.y + RowSpacing;

            // --- Row: folder path + Browse button -------------------------
            var fieldRect = new Rect(rect.x, y, rect.width - BrowseButtonWidth - BrowseButtonGap, rowHeight);
            var buttonRect = new Rect(rect.x + rect.width - BrowseButtonWidth, y, BrowseButtonWidth, rowHeight);

            FolderValidation validation = GetValidation(index);
            bool hasIssue = validation.issue != FolderIssue.None || validation.duplicate;

            // Tint the folder field while the path is invalid so the problem is
            // visible even when the help box is scrolled out of view.
            Color previousBackground = GUI.backgroundColor;
            if (hasIssue)
                GUI.backgroundColor = new Color(1f, 0.55f, 0.55f);

            EditorGUI.BeginChangeCheck();
            string newValue = EditorGUI.TextField(fieldRect, folderPath.stringValue);
            if (EditorGUI.EndChangeCheck()) {
                folderPath.stringValue = newValue;
                _validationDirty = true;
            }
            GUI.backgroundColor = previousBackground;

            if (GUI.Button(buttonRect, "Browse..."))
                BrowseForFolder(element);

            y += rowHeight + RowSpacing;

            // --- Help boxes ----------------------------------------------
            DrawElementHelpBoxes(rect, index, ref y);

            // --- Avatar ---------------------------------------------------
            var avatarRect = new Rect(rect.x, y, rect.width, rowHeight);
            EditorGUI.PropertyField(avatarRect, avatar);
        }

        private void DrawElementHelpBoxes(Rect rect, int index, ref float y)
        {
            FolderValidation validation = GetValidation(index);

            switch (validation.issue) {
                case FolderIssue.Empty:
                    DrawHelpBox(ref y, rect.width,
                        "Folder path is empty. This entry is ignored by the importer.",
                        MessageType.Warning);
                    return;
                case FolderIssue.OutsideProject:
                    DrawHelpBox(ref y, rect.width,
                        "Path is outside this project. The importer only scans folders under the project's Assets folder.",
                        MessageType.Error);
                    return;
                case FolderIssue.Missing:
                    DrawMissingFolderBox(ref y, rect.width, validation.normalized);
                    return;
            }

            if (validation.duplicate) {
                DrawHelpBox(ref y, rect.width,
                    "Duplicate entry: another row already configures this exact folder.",
                    MessageType.Warning);
            }
        }

        private void DrawHelpBox(ref float y, float width, string message, MessageType type)
        {
            float boxWidth = Mathf.Max(20f, width - HelpBoxIndent);
            var boxRect = new Rect(HelpBoxIndent, y, boxWidth, GetHelpBoxHeight(message, boxWidth));
            EditorGUI.HelpBox(boxRect, message, type);
            y += boxRect.height + RowSpacing;
        }

        // Missing-folder box carries a "Create" button that makes the folder on
        // disk, so a typo can be fixed without leaving the inspector.
        private void DrawMissingFolderBox(ref float y, float width, string normalizedPath)
        {
            string message = "Folder does not exist on disk. The importer will skip this entry until it is created.";
            float boxWidth = Mathf.Max(20f, width - HelpBoxIndent);
            var boxRect = new Rect(HelpBoxIndent, y, boxWidth, GetHelpBoxHeight(message, boxWidth));

            EditorGUI.HelpBox(boxRect, message, MessageType.Warning);

            var buttonRect = new Rect(boxRect.xMax - 56f, boxRect.y + 2f, 52f, boxRect.height - 4f);
            if (GUI.Button(buttonRect, "Create"))
                CreateMissingFolder(normalizedPath);

            y += boxRect.height + RowSpacing;
        }

        private float GetHelpBoxHeight(string message, float boxWidth)
        {
            var content = new GUIContent(message);
            float height = EditorStyles.helpBox.CalcHeight(content, boxWidth);
            return Mathf.Max(EditorGUIUtility.singleLineHeight, height);
        }

        private float GetElementHeight(int index)
        {
            FolderValidation validation = GetValidation(index);

            // Folder row + avatar row.
            float height = EditorGUIUtility.singleLineHeight * 2f + RowSpacing * 2f;

            if (validation.issue == FolderIssue.Empty) {
                height += GetHelpBoxHeight("Folder path is empty. This entry is ignored by the importer.",
                    EditorGUIUtility.currentViewWidth - HelpBoxIndent) + RowSpacing;
            }
            else if (validation.issue == FolderIssue.OutsideProject) {
                height += GetHelpBoxHeight(
                    "Path is outside this project. The importer only scans folders under the project's Assets folder.",
                    EditorGUIUtility.currentViewWidth - HelpBoxIndent) + RowSpacing;
            }
            else if (validation.issue == FolderIssue.Missing) {
                height += GetHelpBoxHeight(
                    "Folder does not exist on disk. The importer will skip this entry until it is created.",
                    EditorGUIUtility.currentViewWidth - HelpBoxIndent) + RowSpacing;
            }
            else if (validation.duplicate) {
                height += GetHelpBoxHeight(
                    "Duplicate entry: another row already configures this exact folder.",
                    EditorGUIUtility.currentViewWidth - HelpBoxIndent) + RowSpacing;
            }

            return height;
        }

        // ------------------------------------------------------------------
        // Validation
        // ------------------------------------------------------------------

        private void RebuildValidation()
        {
            _validation.Clear();

            var folders = serializedObject.FindProperty("folders");
            int count = folders.arraySize;

            // First pass: normalize every path once.
            var normalizedPaths = new string[count];
            for (int i = 0; i < count; i++) {
                string raw = folders.GetArrayElementAtIndex(i).FindPropertyRelative("folderPath").stringValue;
                normalizedPaths[i] = MixamoImporter.NormalizeFolderPath(raw);
            }

            // Second pass: classify each entry.
            for (int i = 0; i < count; i++) {
                var v = new FolderValidation { issue = FolderIssue.None, normalized = normalizedPaths[i] };

                string raw = folders.GetArrayElementAtIndex(i).FindPropertyRelative("folderPath").stringValue;
                if (string.IsNullOrWhiteSpace(raw)) {
                    v.issue = FolderIssue.Empty;
                }
                else if (normalizedPaths[i] == null) {
                    // NormalizeFolderPath only returns null for blank input, so
                    // a non-blank path that fails normalization is outside the
                    // project (e.g. "C:/SomeWhere" or "../OtherProject").
                    v.issue = FolderIssue.OutsideProject;
                }
                else if (!Directory.Exists(MixamoImporter.ToFileSystemPath(normalizedPaths[i]))) {
                    v.issue = FolderIssue.Missing;
                }

                // Duplicates: same normalized folder in more than one row.
                for (int j = 0; j < count; j++) {
                    if (j == i || normalizedPaths[i] == null)
                        continue;
                    if (string.Equals(normalizedPaths[i], normalizedPaths[j], System.StringComparison.OrdinalIgnoreCase)) {
                        v.duplicate = true;
                        break;
                    }
                }

                _validation.Add(v);
            }

            _validationDirty = false;
        }

        private FolderValidation GetValidation(int index)
        {
            if (_validationDirty)
                RebuildValidation();
            return index >= 0 && index < _validation.Count
                ? _validation[index]
                : default;
        }

        // ------------------------------------------------------------------
        // Actions
        // ------------------------------------------------------------------

        private void BrowseForFolder(SerializedProperty element)
        {
            string startFolder = ToSystemPath(element.FindPropertyRelative("folderPath").stringValue);
            if (string.IsNullOrEmpty(startFolder) || !Directory.Exists(startFolder))
                startFolder = Application.dataPath;

            string picked = EditorUtility.OpenFolderPanel("Select folder for Mixamo clips", startFolder, "");
            if (string.IsNullOrEmpty(picked))
                return; // user cancelled

            // The dialog can return any folder on disk; only folders inside the
            // project are usable by the importer, so everything else is
            // rejected with an explanation instead of being written silently.
            string assetPath = MixamoImporter.ToAssetPath(picked);
            if (assetPath == null) {
                EditorUtility.DisplayDialog(
                    "Folder outside project",
                    "The selected folder is not inside this project's Assets folder:\n\n" +
                    picked +
                    "\n\nPick a folder under Assets (for example Assets/_PROJ/Characters).",
                    "OK");
                return;
            }

            element.FindPropertyRelative("folderPath").stringValue = assetPath;
            _validationDirty = true;
        }

        private string ToSystemPath(string assetFolderPath)
        {
            if (string.IsNullOrWhiteSpace(assetFolderPath))
                return null;

            string normalized = MixamoImporter.NormalizeFolderPath(assetFolderPath);
            if (normalized == null)
                return null;

            return MixamoImporter.ToFileSystemPath(normalized);
        }

        private void CreateMissingFolder(string normalizedAssetPath)
        {
            if (string.IsNullOrEmpty(normalizedAssetPath))
                return;

            string systemPath = MixamoImporter.ToFileSystemPath(normalizedAssetPath);
            try {
                Directory.CreateDirectory(systemPath);
            }
            catch (System.Exception e) {
                EditorUtility.DisplayDialog("Create folder failed",
                    $"Could not create '{normalizedAssetPath}':\n{e.Message}", "OK");
                return;
            }

            AssetDatabase.Refresh();
            _validationDirty = true;
        }

        // ------------------------------------------------------------------
        // List add / remove
        // ------------------------------------------------------------------

        private void OnAddElement(ReorderableList list)
        {
            var folders = list.serializedProperty;
            folders.InsertArrayElementAtIndex(folders.arraySize);
            var element = folders.GetArrayElementAtIndex(folders.arraySize - 1);

            // Give the new row a sensible starting point instead of an empty
            // string, matching the defaults on ClipFolderSettings.
            element.FindPropertyRelative("folderPath").stringValue = "Assets/_PROJ/Characters";
            element.FindPropertyRelative("avatar").objectReferenceValue = null;

            _validationDirty = true;
        }

        private void OnRemoveElement(ReorderableList list)
        {
            var folders = list.serializedProperty;
            int index = list.index;
            if (index < 0 || index >= folders.arraySize)
                return;

            folders.DeleteArrayElementAtIndex(index);
            _validationDirty = true;
        }

        // ------------------------------------------------------------------
        // Summary footer
        // ------------------------------------------------------------------

        private void DrawSummary()
        {
            var folders = serializedObject.FindProperty("folders");
            int total = folders.arraySize;

            int valid = 0, missing = 0, invalid = 0, duplicates = 0;
            for (int i = 0; i < total; i++) {
                FolderValidation v = GetValidation(i);
                switch (v.issue) {
                    case FolderIssue.None: valid++; break;
                    case FolderIssue.Missing: missing++; break;
                    case FolderIssue.OutsideProject:
                    case FolderIssue.Empty: invalid++; break;
                }
                if (v.duplicate)
                    duplicates++;
            }

            if (total == 0) {
                EditorGUILayout.HelpBox(
                    "No folders configured. The importer is disabled until at least one folder is added.",
                    MessageType.Info);
                return;
            }

            var parts = new List<string>();
            if (valid > 0) parts.Add($"{valid} valid");
            if (missing > 0) parts.Add($"{missing} missing");
            if (invalid > 0) parts.Add($"{invalid} invalid");
            if (duplicates > 0) parts.Add($"{duplicates} duplicate(s)");

            EditorGUILayout.LabelField("Folders: " + string.Join(", ", parts), EditorStyles.miniLabel);
        }
    }
}
