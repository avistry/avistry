using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchCheckpoints
    {
        const string CheckpointFolder = "Assets/Avistry/Checkpoints";
        const string RestoredFolder = "Assets/Avistry/Restored checkpoints";
        const string PinPrefix = "Avistry.Workbench.Pin.";
        const string RecordName = "Checkpoint.asset";

        internal static int Version { get; private set; }

        internal static IReadOnlyList<GameObject> List(Transform root)
        {
            string id = AvatarId(root);
            return id == null ? Array.Empty<GameObject>() : Records(id).Select(record => record.prefab).ToArray();
        }

        internal static string Title(GameObject prefab) => Record(prefab)?.title ?? (prefab == null ? "" : prefab.name);

        internal static GameObject GetPinned(Transform root)
        {
            string id = AvatarId(root);
            if (id == null) return null;
            string guid = EditorUserSettings.GetConfigValue(PinPrefix + id);
            if (string.IsNullOrEmpty(guid)) return null;
            var record = AssetDatabase.LoadAssetAtPath<WorkbenchCheckpointData>(AssetDatabase.GUIDToAssetPath(guid));
            return record != null && record.avatarId == id ? record.prefab : null;
        }

        internal static void Pin(Transform root, GameObject prefab)
        {
            string id = AvatarId(root);
            if (id == null) return;
            var record = prefab == null ? null : RequireRecord(root, prefab);
            string guid = record == null ? "" : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(record));
            EditorUserSettings.SetConfigValue(PinPrefix + id, guid);
            Version++;
        }

        /// <summary>Saves standalone avatar hierarchy and independent editable assets for a saved scene object.</summary>
        internal static GameObject Capture(Transform root, string name)
        {
            RequireEditMode();
            string id = AvatarId(root);
            if (id == null) throw new InvalidOperationException(Loc.T("Save the avatar in a scene before making a checkpoint."));
            string title = name?.Trim();
            if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException(Loc.T("Give the checkpoint a name."), nameof(name));
            title = title.Substring(0, Math.Min(title.Length, 80));
            var names = new HashSet<string>(Records(id).Select(record => record.title), StringComparer.OrdinalIgnoreCase);
            string requested = title;
            for (int copy = 2; names.Contains(title); copy++) title = requested + " (" + copy + ")";

            var sceneLinks = CaptureSceneLinks(root);
            string parent = AvatarFolder(id);
            EnsureFolder(parent);
            string directory = NewFolder(parent, "Checkpoint " + SafeName(title));
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var instance = CloneUnderInactiveParent(root.gameObject, scene);
                var copies = new CheckpointAssetCopies(directory);
                copies.CopyAndRemap(instance.GetComponentsInChildren<Component>(true));
                string prefabPath = directory + "/Avatar.prefab";
                var prefab = PrefabUtility.SaveAsPrefabAsset(instance, prefabPath, out bool saved);
                if (!saved || prefab == null)
                    throw new IOException(Loc.T("Unity could not save the avatar prefab."));
                var record = ScriptableObject.CreateInstance<WorkbenchCheckpointData>();
                record.avatarId = id;
                record.title = title;
                record.prefab = prefab;
                record.sceneLinks = sceneLinks;
                AssetDatabase.CreateAsset(record, directory + "/" + RecordName);
                AssetDatabase.SaveAssetIfDirty(record);
                Version++;
                return prefab;
            }
            catch
            {
                AssetDatabase.DeleteAsset(directory);
                throw;
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        /// <summary>Restores an independent avatar alongside the source, with one scene Undo step.</summary>
        internal static GameObject RestoreCopy(Transform root, GameObject prefab)
        {
            RequireEditMode();
            var record = RequireRecord(root, prefab);
            var scene = root.gameObject.scene;
            EnsureFolder(RestoredFolder);
            string directory = NewFolder(RestoredFolder, "Avatar " + SafeName(record.title));
            GameObject anchor = null;
            GameObject instance = null;
            try
            {
                instance = CloneUnderInactiveParent(prefab, scene);
                anchor = instance.transform.parent.gameObject;
                if (record.sceneLinks.Count > 0)
                {
                    var nodes = Hierarchy(instance.transform);
                    foreach (var link in record.sceneLinks) RestoreSceneLink(nodes, link);
                }
                new CheckpointAssetCopies(directory).CopyAndRemap(instance.GetComponentsInChildren<Component>(true));
                instance.name = root.name + " (" + record.title + ")";
                instance.transform.SetParent(root.parent, false);
                Undo.IncrementCurrentGroup();
                string undoName = Loc.T("Restore avatar checkpoint");
                Undo.SetCurrentGroupName(undoName);
                Undo.RegisterCreatedObjectUndo(instance, undoName);
                Version++;
                return instance;
            }
            catch
            {
                if (instance != null) Object.DestroyImmediate(instance);
                AssetDatabase.DeleteAsset(directory);
                throw;
            }
            finally { if (anchor != null) Object.DestroyImmediate(anchor); }
        }

        static GameObject CloneUnderInactiveParent(GameObject source, Scene scene)
        {
            var anchor = EditorUtility.CreateGameObjectWithHideFlags("Avistry checkpoint staging", HideFlags.HideAndDontSave);
            anchor.SetActive(false);
            try
            {
                SceneManager.MoveGameObjectToScene(anchor, scene);
                var clone = Object.Instantiate(source, anchor.transform, false);
                clone.name = source.name;
                return clone;
            }
            catch
            {
                Object.DestroyImmediate(anchor);
                throw;
            }
        }

        static List<WorkbenchCheckpointData.SceneLink> CaptureSceneLinks(Transform root)
        {
            var links = new List<WorkbenchCheckpointData.SceneLink>();
            foreach (var node in Hierarchy(root))
            {
                var components = node.Value.GetComponents<Component>();
                for (int index = 0; index < components.Length; index++)
                {
                    if (components[index] == null) continue;
                    using var data = new SerializedObject(components[index]);
                    using var property = data.GetIterator();
                    for (bool valid = property.Next(true); valid; valid = CheckpointAssetCopies.Next(property))
                    {
                        if (property.propertyType != SerializedPropertyType.ObjectReference || property.propertyPath == "m_Father") continue;
                        Object reference = property.objectReferenceValue;
                        var target = reference as GameObject;
                        if (reference is Component component) target = component.gameObject;
                        if (target == null || EditorUtility.IsPersistent(target) || target.transform.IsChildOf(root)) continue;
                        if (!property.editable || AvatarId(target.transform) == null)
                            throw new InvalidOperationException(Loc.F("Save the scene object referenced by {0} before making a checkpoint.", property.displayName));
                        links.Add(new WorkbenchCheckpointData.SceneLink
                        {
                            owner = node.Key, component = index, property = property.propertyPath,
                            target = GlobalObjectId.GetGlobalObjectIdSlow(reference).ToString(),
                        });
                    }
                }
            }
            return links;
        }

        static void RestoreSceneLink(Dictionary<string, Transform> nodes, WorkbenchCheckpointData.SceneLink link)
        {
            if (!nodes.TryGetValue(link.owner, out var owner)) throw UnavailableSceneLink(link);
            var components = owner.GetComponents<Component>();
            if (link.component < 0 || link.component >= components.Length || components[link.component] == null)
                throw UnavailableSceneLink(link);
            if (string.IsNullOrEmpty(link.target) || !GlobalObjectId.TryParse(link.target, out var id)) throw UnavailableSceneLink(link);
            var reference = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
            if (reference == null) throw UnavailableSceneLink(link);
            using var data = new SerializedObject(components[link.component]);
            using var property = data.FindProperty(link.property);
            if (property == null || !property.editable || property.propertyType != SerializedPropertyType.ObjectReference)
                throw UnavailableSceneLink(link);
            property.objectReferenceValue = reference;
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        static Exception UnavailableSceneLink(WorkbenchCheckpointData.SceneLink link) =>
            new InvalidOperationException(Loc.F("The saved scene reference for {0} is unavailable.", link.property));

        static WorkbenchCheckpointData RequireRecord(Transform root, GameObject prefab)
        {
            var record = Record(prefab);
            if (record == null || record.avatarId != AvatarId(root))
                throw new InvalidOperationException(Loc.T("Choose a saved checkpoint for this avatar."));
            return record;
        }

        static WorkbenchCheckpointData Record(GameObject prefab)
        {
            if (prefab == null || !EditorUtility.IsPersistent(prefab)) return null;
            string path = AssetDatabase.GetAssetPath(prefab);
            string directory = DirectoryOf(path);
            if (!directory.StartsWith(CheckpointFolder + "/", StringComparison.Ordinal)) return null;
            var record = AssetDatabase.LoadAssetAtPath<WorkbenchCheckpointData>(directory + "/" + RecordName);
            return record != null && record.prefab == prefab ? record : null;
        }

        static IEnumerable<WorkbenchCheckpointData> Records(string id)
        {
            string folder = AvatarFolder(id);
            if (!AssetDatabase.IsValidFolder(folder)) return Enumerable.Empty<WorkbenchCheckpointData>();
            return AssetDatabase.FindAssets("t:WorkbenchCheckpointData", new[] { folder })
                .Select(guid => AssetDatabase.LoadAssetAtPath<WorkbenchCheckpointData>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(record => record != null && record.prefab != null && record.avatarId == id)
                .OrderBy(record => record.title, StringComparer.CurrentCultureIgnoreCase);
        }

        static string AvatarId(Transform root)
        {
            if (root == null || EditorUtility.IsPersistent(root)) return null;
            var scene = root.gameObject.scene;
            if (!scene.isLoaded || string.IsNullOrEmpty(scene.path) || EditorSceneManager.IsPreviewScene(scene)) return null;
            var id = GlobalObjectId.GetGlobalObjectIdSlow(root.gameObject);
            return id.targetObjectId != 0 ? id.ToString() : null;
        }

        static string AvatarFolder(string id) => CheckpointFolder + "/" + Hash128.Compute(id);

        static string DirectoryOf(string path) => Path.GetDirectoryName(path)?.Replace('\\', '/') ?? "";

        static string NewFolder(string parent, string name)
        {
            string path = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(parent, name));
            if (string.IsNullOrEmpty(path)) throw new IOException(Loc.T("Unity could not create a checkpoint folder."));
            return path;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = DirectoryOf(path);
            EnsureFolder(parent);
            NewFolder(parent, Path.GetFileName(path));
        }

        internal static string SafeName(string name) =>
            new string(name.Take(80).Select(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');

        static void RequireEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException(Loc.T("Leave Play mode before changing checkpoints."));
        }
    }
}
