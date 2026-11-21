using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Cayaware.MixamoImporter
{
    /// <summary>
    /// One configured asset folder plus the import overrides that apply to it.
    /// Entries can be nested: when several match an asset, the deepest (longest)
    /// folder path wins, so "Assets/Characters/Props" can override its parent.
    /// </summary>
    [Serializable]
    public sealed class ClipFolderSettings
    {
        [Tooltip("Project-relative folder, e.g. Assets/_PROJ/Characters. Subfolders inherit this entry unless a more specific entry also matches.")]
        public string folderPath = "Assets/_PROJ/Characters";

        [Tooltip("Humanoid avatar assigned to every FBX in this folder (and its subfolders). Imported clips are switched to the Humanoid rig and retargeted onto this avatar. Leave empty to leave the rig settings untouched.")]
        public Avatar avatar;
    }

    /// <summary>
    /// Configuration for the mixamo clip importer.
    /// Create one via Assets > Create > Cayaware > Settings > Mixamo Importer Settings
    /// and place it anywhere in the project (one instance is used).
    /// </summary>
    [CreateAssetMenu(fileName = "MixamoImporterSettings", menuName = "Cayaware/Settings/Mixamo Importer Settings")]
    [NoAutoStaticsCleanup]
    public sealed class MixamoImporterSettings : ScriptableObject
    {
        [Tooltip("Asset folders the importer scans for animation clips. Leave empty to disable the importer.")]
        public List<ClipFolderSettings> folders = new();

        [Tooltip("Verbose Debug on/off")]
        public bool verboseDebug = false;
    }
}
