using UnityEngine;
using UnityEditor;
using Unity.Scripting.LifecycleManagement;
using System.IO;


namespace Cayaware.MixamoImporter.EditorTools
{
    [AutoStaticsCleanup]
    public partial class MixamoImporter : AssetPostprocessor
    {
        private static MixamoImporterSettings _settings;

        // Minimum delay between failed settings lookups. A full import can call
        // LoadSettings thousands of times; without this the AssetDatabase would
        // be searched once per texture.
        private const double SettingsLookupRetrySeconds = 2.0;
        private static double _nextSettingsLookupTime;
        private static bool _missingSettingsWarningScheduled;
        private static bool _missingSettingsWarningLogged;

        private static bool Verbose
        {
            get {
                LoadSettings();
                return _settings ? _settings.verboseDebug : false;
            }
        }


        private static void Log(string msg)
        {
            if (Verbose)
                Debug.Log($"[MixamoImporter] {msg}");
        }

        // Resolves the settings asset through the AssetDatabase.
        //
        // Important: after deleting Library, or during "Reimport All", asset
        // import callbacks can run before the AssetDatabase search index is
        // fully populated. A lookup that fails in that window is TRANSIENT, so
        // it must never be cached — otherwise the importer stays disabled for
        // the rest of the editor session while the (already correct) .meta
        // files make everything look fine.
        private static void LoadSettings()
        {
            // Unity's null check also catches a destroyed/fake-null asset, so
            // the reference is re-resolved after a domain reload if needed.
            if (_settings != null)
                return;

            double now = EditorApplication.timeSinceStartup;
            if (now < _nextSettingsLookupTime)
                return;
            _nextSettingsLookupTime = now + SettingsLookupRetrySeconds;

            if (TryFindSettings())
                return;

            // Not found yet. Defer the warning until the current import batch
            // has finished so a cold start / reimport-all does not log a
            // misleading warning while the database is still being built.
            if (!_missingSettingsWarningScheduled && !_missingSettingsWarningLogged) {
                _missingSettingsWarningScheduled = true;
                EditorApplication.delayCall += VerifySettingsAfterImport;
            }
        }

        private static bool TryFindSettings()
        {
            string[] guids = AssetDatabase.FindAssets("t:MixamoImporterSettings");
            if (guids == null)
                return false;

            foreach (string guid in guids) {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path))
                    continue;

                var settings = AssetDatabase.LoadAssetAtPath<MixamoImporterSettings>(path);
                if (settings != null) {
                    _settings = settings;
                    return true;
                }
            }

            return false;
        }

        // Runs after the current import batch. If the settings asset still
        // cannot be found once the AssetDatabase is idle, it really is missing.
        private static void VerifySettingsAfterImport()
        {
            _missingSettingsWarningScheduled = false;
            _nextSettingsLookupTime = 0.0;

            if (TryFindSettings() || _missingSettingsWarningLogged)
                return;

            _missingSettingsWarningLogged = true;
            Log("No MixamoImporterSettings asset found. Create one via Assets > Create > Cayaware > Settings > Sprite Normal Map Settings.");
        }

        // Converts an OS path (or already-asset path) into a project-relative
        // "Assets/..." path. Returns null if it's not under the project.
        // internal: the settings inspector reuses this to validate the folder
        // picked in the browse dialog against the same rules the importer uses.
        internal static string ToAssetPath(string path)
        {
            string p = path.Replace('\\', '/');
            string dataPath = Application.dataPath.Replace('\\', '/');

            if (p.StartsWith(dataPath + "/", System.StringComparison.OrdinalIgnoreCase))
                return "Assets" + p.Substring(dataPath.Length);
            if (p.StartsWith("Assets/", System.StringComparison.OrdinalIgnoreCase) ||
                p == "Assets")
                return p;
            return null;
        }

        // Maps a project-relative "Assets/..." folder to its OS path. Handles the
        // project root folder "Assets" itself (used by whole-project entries).
        // internal: shared with the settings inspector for folder validation.
        internal static string ToFileSystemPath(string assetFolderPath)
        {
            string dataPath = Application.dataPath;
            if (assetFolderPath.Equals("Assets", System.StringComparison.OrdinalIgnoreCase))
                return dataPath;
            if (assetFolderPath.StartsWith("Assets/", System.StringComparison.OrdinalIgnoreCase))
                return dataPath + assetFolderPath.Substring("Assets".Length);
            return assetFolderPath;
        }

        // True if the project-relative directory exists on disk.
        private static bool AssetDirExists(string assetFolderPath)
        {
            if (string.IsNullOrEmpty(assetFolderPath))
                return false;
            return Directory.Exists(ToFileSystemPath(assetFolderPath));
        }

        // Directory.GetFiles that never throws; takes an "Assets/..." folder.
        private static string[] SafeGetFiles(string assetFolder)
        {
            try { return Directory.GetFiles(ToFileSystemPath(assetFolder)); }
            catch (System.Exception) { return System.Array.Empty<string>(); }
        }

        // Normalizes a configured folder to "Assets/..." with forward slashes and
        // no trailing slash. Returns null for blank input.
        // internal: shared with the settings inspector so what the user sees in
        // the UI always matches what the importer will do at import time.
        internal static string NormalizeFolderPath(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                return null;

            string normalized = folder.Replace('\\', '/').Trim().TrimEnd('/');
            if (normalized.Length == 0)
                return null;

            if (normalized.Equals("Assets", System.StringComparison.OrdinalIgnoreCase))
                return "Assets";

            if (normalized.StartsWith("Assets/", System.StringComparison.OrdinalIgnoreCase))
                return normalized;

            return "Assets/" + normalized.TrimStart('/');
        }

        // Finds the folder entry that governs an asset (project-relative, e.g.
        // Assets/Animation/foo.fbx). Entries match by path prefix; when several
        // match, the DEEPEST (longest path) entry wins, so
        // "Assets/Characters/Props" overrides "Assets/Characters".
        // Returns null when the asset is outside every configured folder.
        private static ClipFolderSettings FindFolderSettings(string assetPath)
        {
            LoadSettings();
            var entries = _settings?.folders;
            if (entries == null || entries.Count == 0) {
                Log("FindFolderSettings: no folders configured.");
                return null;
            }

            string path = assetPath.Replace('\\', '/');
            ClipFolderSettings best = null;
            int bestLength = -1;

            foreach (ClipFolderSettings entry in entries) {
                if (entry == null)
                    continue;

                string normalized = NormalizeFolderPath(entry.folderPath);
                if (normalized == null) {
                    Log("FindFolderSettings: skipping entry with an empty folder path.");
                    continue;
                }

                // Skip folders that don't exist on disk entirely.
                if (!AssetDirExists(normalized)) {
                    Log($"FindFolderSettings: folder '{normalized}' does not exist on disk, skipping.");
                    continue;
                }

                if (normalized != "Assets" &&
                    !path.StartsWith(normalized + "/", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                // Longest matching path wins (nested folders override parents).
                if (normalized.Length <= bestLength)
                    continue;

                best = entry;
                bestLength = normalized.Length;
            }

            if (best != null)
                Log($"FindFolderSettings: '{path}' governed by '{best.folderPath}'.");
            else
                Log($"FindFolderSettings: '{path}' matched none of the configured folders.");

            return best;
        }


        // Returns true if the asset lives under one of the configured folders.
        private static bool IsInConfiguredFolder(string assetPath)
        {
            return FindFolderSettings(assetPath) != null;
        }

        // ----------------------------------------------------------------
        // Model import
        // ----------------------------------------------------------------

        // Take/clip name Mixamo puts on every downloaded animation. The clip
        // is renamed to the FBX file name so the imported clip is identifiable
        // in the Animation window and in animator controllers.
        private const string DefaultMixamoClipName = "mixamo.com";

        // Bumped whenever this importer's behaviour changes. Unity stores the
        // version with each imported asset and reimports everything whose
        // stored version differs, so already imported FBX files get the new
        // settings without a manual "Reimport All".
        private const uint ImporterVersion = 1;

        public override uint GetVersion()
        {
            return ImporterVersion;
        }

        // Mixamo delivers animation as .fbx. Restricting to that extension
        // keeps the importer from touching other model formats.
        private static bool IsMixamoModelPath(string assetPath)
        {
            return string.Equals(Path.GetExtension(assetPath), ".fbx",
                System.StringComparison.OrdinalIgnoreCase);
        }

        // Runs before a model is imported. Applies the humanoid rig and the
        // folder avatar (task 2) so clips land on the right avatar.
        private void OnPreprocessModel()
        {
            var importer = assetImporter as ModelImporter;
            if (importer == null)
                return;

            string path = assetPath.Replace('\\', '/');
            if (!IsMixamoModelPath(path))
                return;

            Log($"OnPreprocessModel: '{path}'");

            ClipFolderSettings folder = FindFolderSettings(path);
            if (folder == null) {
                Log($"'{path}': not in a configured folder, skipping.");
                return;
            }

            // Guard: a static prop dropped into an animation folder must not be
            // forced onto the Humanoid rig.
            //
            // Take info cannot be used for this: importedTakeInfos and
            // defaultClipAnimations both report 0 inside OnPreprocessModel even
            // for a brand-new animated file -- takes are only parsed by the
            // time OnPreprocessAnimation runs, and that callback does not fire
            // at all for a model without animation. The rig nevertheless has to
            // be set HERE, because changing it in OnPreprocessAnimation is too
            // late for the clip built during the current pass (the clip comes
            // out non-humanoid and only self-corrects on a second import).
            // So the file contents are probed instead.
            if (!FbxContainsAnimation(path)) {
                Log($"'{path}': no animation data in file, leaving rig untouched.");
                return;
            }

            ApplyHumanoidRig(path, importer, folder);
        }

        // Markers present in every FBX that carries animation.
        //
        // FBX stores object type names as plain ASCII even in binary files, so
        // these are matchable in both ASCII and binary FBX. A static mesh has
        // none of them, which makes this the usable "is this a clip file?"
        // test inside OnPreprocessModel.
        private static readonly string[] AnimationMarkers =
        {
            "AnimationStack", "AnimStack", "AnimCurveNode", "AnimationCurve"
        };

        private static bool FbxContainsAnimation(string assetPath)
        {
            string filePath = ToFileSystemPath(assetPath);
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return false;

            int overlap = 0;
            foreach (string marker in AnimationMarkers)
                overlap = System.Math.Max(overlap, marker.Length - 1);

            try {
                using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                    // Chunked scan with a carried-over tail so a marker spanning
                    // two chunks is still found. Keeps a large FBX off the heap.
                    const int ChunkSize = 64 * 1024;
                    var buffer = new byte[ChunkSize + overlap];
                    int carry = 0;

                    while (true) {
                        int read = stream.Read(buffer, carry, ChunkSize);
                        if (read <= 0)
                            return false;

                        int available = carry + read;
                        string text = System.Text.Encoding.ASCII.GetString(buffer, 0, available);

                        foreach (string marker in AnimationMarkers) {
                            if (text.IndexOf(marker, System.StringComparison.Ordinal) >= 0)
                                return true;
                        }

                        carry = System.Math.Min(overlap, available);
                        System.Array.Copy(buffer, available - carry, buffer, 0, carry);
                    }
                }
            }
            catch (System.Exception e) {
                // Unreadable file: skip rather than risk breaking its rig.
                Log($"'{assetPath}': could not probe for animation data ({e.Message}).");
                return false;
            }
        }

        // Forces the Humanoid rig and retargets the model onto the avatar
        // configured for the folder. Without CopyFromOther + sourceAvatar,
        // Unity would generate a new avatar per FBX and each clip would end up
        // bound to a different (and incompatible) avatar.
        private static void ApplyHumanoidRig(string assetPath, ModelImporter importer, ClipFolderSettings folder)
        {
            Avatar avatar = folder.avatar;
            if (avatar == null) {
                // Two cases land here and both are correct to skip:
                //  - the folder entry has no avatar configured, or
                //  - the avatar is extracted from THIS model, which reads back
                //    as a fake-null while its own FBX is being reimported. It
                //    could not be used as its own source anyway.
                Log($"'{assetPath}': no usable avatar for folder '{folder.folderPath}', rig left untouched.");
                return;
            }

            // An avatar extracted from the model being imported cannot be used
            // as its own source: CopyFromOther would be circular. This keeps a
            // character FBX that shares a folder entry with its clips intact.
            string avatarPath = AssetDatabase.GetAssetPath(avatar);
            if (!string.IsNullOrEmpty(avatarPath) &&
                string.Equals(avatarPath, assetPath, System.StringComparison.OrdinalIgnoreCase)) {
                Log($"'{assetPath}': avatar is extracted from this model, keeping its own avatar.");
                return;
            }

            if (!avatar.isHuman || !avatar.isValid) {
                Debug.LogWarning($"[MixamoImporter] Avatar '{avatar.name}' configured for folder " +
                                 $"'{folder.folderPath}' is not a valid humanoid avatar; '{assetPath}' left untouched.");
                return;
            }

            bool changed = false;

            if (importer.animationType != ModelImporterAnimationType.Human) {
                importer.animationType = ModelImporterAnimationType.Human;
                changed = true;
            }

            if (importer.avatarSetup != ModelImporterAvatarSetup.CopyFromOther) {
                importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                changed = true;
            }

            if (importer.sourceAvatar != avatar) {
                importer.sourceAvatar = avatar;
                changed = true;
            }

            if (changed) {
                Debug.Log($"[MixamoImporter] '{assetPath}': rig set to Humanoid with avatar " +
                          $"'{avatar.name}' (folder='{folder.folderPath}').");
            }
            else {
                Log($"'{assetPath}': rig already Humanoid with avatar '{avatar.name}'.");
            }
        }

        // Runs before animation from a model is imported, where the take list is
        // available. Renames the default 'mixamo.com' clip to the FBX file name
        // (task 1). A model with no takes is left alone, so non-animated FBX
        // files in a configured folder are never modified.
        private void OnPreprocessAnimation()
        {
            var importer = assetImporter as ModelImporter;
            if (importer == null)
                return;

            string path = assetPath.Replace('\\', '/');
            if (!IsMixamoModelPath(path))
                return;

            Log($"OnPreprocessAnimation: '{path}'");

            ClipFolderSettings folder = FindFolderSettings(path);
            if (folder == null) {
                Log($"'{path}': not in a configured folder, skipping.");
                return;
            }

            // Once a clip list is written it becomes the authoritative one, so
            // it is read back first: that preserves manual edits (loop time,
            // events, frame ranges) made in the Model Import Inspector. Only a
            // model that has no explicit clips falls back to the takes found in
            // the file.
            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0)
                clips = importer.defaultClipAnimations;

            if (clips == null || clips.Length == 0) {
                Log($"'{path}': no animation clips found, leaving clip names alone.");
                return;
            }

            RenameDefaultClips(path, importer, clips);
        }

        // Replaces any clip still named after Mixamo's default take with the
        // model file name. Several takes in one file are suffixed with their
        // index so clip names stay unique inside the asset.
        private static void RenameDefaultClips(string assetPath, ModelImporter importer, ModelImporterClipAnimation[] clips)
        {
            string modelName = Path.GetFileNameWithoutExtension(assetPath);
            bool changed = false;

            for (int i = 0; i < clips.Length; i++) {
                ModelImporterClipAnimation clip = clips[i];
                if (clip == null || !IsDefaultMixamoClipName(clip.name))
                    continue;

                string previous = clip.name;
                clip.name = clips.Length == 1 ? modelName : modelName + "_" + (i + 1);
                changed = true;
                Log($"'{assetPath}': renamed clip '{previous}' -> '{clip.name}'.");
            }

            if (!changed)
                return;

            importer.clipAnimations = clips;
            Debug.Log($"[MixamoImporter] Renamed default Mixamo clip(s) in '{assetPath}' to '{modelName}'.");
        }

        // True for Mixamo's default take name. Some exporters prefix the take
        // with the armature name ("Armature|mixamo.com|Layer0"), so the check
        // looks for the name anywhere in the string.
        private static bool IsDefaultMixamoClipName(string clipName)
        {
            if (string.IsNullOrWhiteSpace(clipName))
                return false;

            return clipName.IndexOf(DefaultMixamoClipName,
                System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

    }
}
