using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Avistry.Textures
{
    // What Modular Avatar and VRCFury add to menu memory at upload, and Merge Animators whose Write Defaults differ from
    // the avatar's. Both only read. The count follows the rules of the versions in CommunityTools (MA's parameter
    // passes, VRCFury's Toggle); anything those rules do not cover goes to uploadUnsure, which makes the number "about".
    internal sealed partial class FeatureBuilder
    {
        const string MaReactive = "nadena.dev.modular_avatar.core.ReactiveComponent";

        sealed class MaItemRead
        {
            internal Component item;
            internal float value;
            internal bool auto, isDefault, synced;
        }

        // Merged controllers keep their Write Defaults counts until the asset changes, so a rescan after every
        // hierarchy change does not walk a large outfit controller again.
        static readonly Dictionary<int, (int dirty, int on, int off)> s_wdCache = new Dictionary<int, (int, int, int)>();

        internal static void ClearWriteDefaultsCache() => s_wdCache.Clear();

        void EstimateUploadBits()
        {
            _g.uploadBits = _g.syncedBits;
            if (!_g.hasComponents) return;
            var usage = ToolUsage.Of(_root);
            var declared = new HashSet<string>();
            foreach (var p in _g.parameters) declared.Add(p.name);
            var owners = new Dictionary<Component, Feature>();
            foreach (var f in _compFeatures)
                if (f.components.Count > 0 && f.components[0] != null) owners[f.components[0]] = f;

            int ma = 0, fury = 0;
            bool maAbout = false, furyAbout = false;
            // NDMF runs MA's passes; with Apply on Build off, or VRCFury off for uploads, the tool adds nothing.
            if (_maItems.Count + _maParams.Count > 0 && usage.ndmfApplyOnBuild != false)
            {
                maAbout = NotChecked(CommunityTools.ModularAvatar);
                // MA declares its Parameters entries before it gives menu items their values.
                ma = MaParameterBits(declared) + MaItemBits(declared, owners, ref maAbout);
            }
            if (_furies.Count + _furyOther > 0 && usage.vrcfuryUseInUpload != false)
            {
                furyAbout = NotChecked(CommunityTools.VrcFury);
                fury = FuryBits(declared, owners, ref furyAbout);
            }
            if (ma > 0 || maAbout) _g.uploadAdds.Add(new KeyValuePair<string, int>("Modular Avatar", ma));
            if (fury > 0 || furyAbout) _g.uploadAdds.Add(new KeyValuePair<string, int>("VRCFury", fury));
            _g.uploadBits = _g.syncedBits + ma + fury;
        }

        bool NotChecked(string id)
        {
            var tool = CommunityTools.Find(id);
            if (tool == null || tool.VersionVsVerified == 0) return false;
            Unsure(Loc.F("Counted with the rules of {0} {1}; your version may count differently.", tool.Name, tool.Verified));
            return true;
        }

        void Unsure(string line)
        {
            if (!_g.uploadUnsure.Contains(line)) _g.uploadUnsure.Add(line);
        }

        // NDMF removes EditorOnly objects before any tool runs.
        bool RemovedAtUpload(Component c)
        {
            for (var t = c.transform; t != null; t = t.parent)
            {
                if (t.CompareTag("EditorOnly")) return true;
                if (t == _root) break;
            }
            return false;
        }

        static int BitsOf(int valueType) => valueType == Vrc.ParamBool ? 1 : 8;

        // Entries with a sync type are added when no value of that name is in the list yet; local-only ones cost no
        // slot. Prefix entries are PhysBone names, never synced. An internal entry gets a name of its own.
        int MaParameterBits(HashSet<string> declared)
        {
            int bits = 0;
            foreach (var c in _maParams)
            {
                if (c == null || RemovedAtUpload(c)) continue;
                using (var so = new SerializedObject(c))
                {
                    var list = so.FindProperty("parameters");
                    if (list == null || !list.isArray) continue;
                    for (int i = 0; i < list.arraySize; i++)
                    {
                        var e = list.GetArrayElementAtIndex(i);
                        if (BoolAt(e, "isPrefix")) continue;
                        var sync = e.FindPropertyRelative("syncType");
                        int syncType = sync != null && (sync.propertyType == SerializedPropertyType.Enum || sync.propertyType == SerializedPropertyType.Integer) ? sync.intValue : 0;
                        if (syncType == 0) continue; // NotSynced: only in the animator
                        string name = StringAt(e, "remapTo");
                        if (string.IsNullOrEmpty(name)) name = StringAt(e, "nameOrPrefix");
                        if (string.IsNullOrEmpty(name)) continue;
                        if (BoolAt(e, "internalParameter")) name = "\0internal" + c.GetInstanceID() + "#" + i;
                        if (!declared.Add(name)) continue;
                        if (!BoolAt(e, "localOnly")) bits += syncType == 3 ? 1 : 8; // 3 = Bool; Int and Float take 8
                    }
                }
            }
            return bits;
        }

        // Menu items that name the same value share it. A value not in the list is made Bool, Int or Float from the
        // items' numbers (automatic ones counted up from 1), and synced when any item says so.
        int MaItemBits(HashSet<string> declared, Dictionary<Component, Feature> owners, ref bool about)
        {
            var groups = new Dictionary<string, List<MaItemRead>>();
            var order = new List<string>();
            var reactive = Vrc.FindType(MaReactive);
            var itemType = Vrc.FindType(MaMenuItem);
            int auto = 0;
            foreach (var c in _maItems)
            {
                if (c == null || RemovedAtUpload(c)) continue;
                string name;
                var read = new MaItemRead { item = c };
                using (var so = new SerializedObject(c))
                {
                    if (so.FindProperty("Control") == null)
                    {
                        about = true;
                        Unsure(Loc.T("Some Modular Avatar menu items could not be read, so their values are not counted."));
                        continue;
                    }
                    name = FirstString(so, "Control.parameter.name") ?? "";
                    int type = FirstInt(so, Vrc.Toggle, "Control.type");
                    var v = so.FindProperty("Control.value");
                    read.value = v != null && v.propertyType == SerializedPropertyType.Float ? v.floatValue : 1f;
                    read.auto = Bool(so, "automaticValue", false);
                    read.isDefault = Bool(so, "isDefault", false);
                    read.synced = Bool(so, "isSynced", true);
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        if ((type != Vrc.Button && type != Vrc.Toggle) || !DrivesReactive(c, reactive, itemType)) continue;
                        name = "\0auto" + auto++;
                    }
                }
                if (!groups.TryGetValue(name, out var list)) { groups[name] = list = new List<MaItemRead>(); order.Add(name); }
                list.Add(read);
            }

            int bits = 0;
            foreach (var name in order)
            {
                if (declared.Contains(name)) continue;
                var list = groups[name];
                int? def = null;
                foreach (var m in list) if (m.isDefault && !m.auto) { def = (int)m.value; break; }
                if (list.Count == 1 && list[0].isDefault && list[0].auto) def = 1;
                var used = new HashSet<int>();
                if (def.HasValue) used.Add(def.Value);
                foreach (var m in list) if (!m.auto) used.Add((int)m.value);
                if (!def.HasValue)
                    for (int i = 0; i < 256; i++)
                        if (used.Add(i)) { def = i; break; }
                int next = 1, valueType = Vrc.ParamBool;
                bool synced = false;
                foreach (var m in list)
                {
                    float v = m.value;
                    if (m.auto)
                    {
                        if (m.isDefault) v = def ?? 0;
                        else { while (used.Contains(next)) next++; v = next; used.Add(next); }
                    }
                    int t = v < 0 || Mathf.Abs(v - Mathf.Round(v)) > 0.01f ? Vrc.ParamFloat : v > 1 ? Vrc.ParamInt : Vrc.ParamBool;
                    if (valueType == Vrc.ParamBool || t == Vrc.ParamFloat) valueType = t;
                    synced |= m.synced;
                }
                declared.Add(name);
                if (!synced) continue;
                int cost = BitsOf(valueType);
                bits += cost;
                foreach (var m in list)
                    if (owners.TryGetValue(m.item, out var f)) { f.uploadBits += cost; f.syncedBits += cost; break; }
            }
            return bits;
        }

        // An item with no value of its own gets one only when a reactive component (Object Toggle, Shape Changer...)
        // sits on it or below it with no closer menu item.
        static bool DrivesReactive(Component item, Type reactive, Type itemType)
        {
            if (reactive == null) return false;
            foreach (var rc in item.GetComponentsInChildren(reactive, true))
            {
                if (rc.transform == item.transform) return true;
                if (itemType != null && rc.GetComponentInParent(itemType) == item) return true;
            }
            return false;
        }

        // A Toggle adds a Bool (1 slot) or, as a slider, a Float (8 slots). A global value that is one of VRChat's own
        // is not synced. Other features are not counted.
        int FuryBits(HashSet<string> declared, Dictionary<Component, Feature> owners, ref bool about)
        {
            int bits = 0;
            if (_furyOther > 0)
            {
                about = true;
                Unsure(Loc.T("Some VRCFury components, such as Full Controller or SPS, can add values that are not counted here."));
            }
            foreach (var c in _furies)
            {
                if (c == null || RemovedAtUpload(c)) continue;
                using (var so = new SerializedObject(c))
                {
                    var content = so.FindProperty("content");
                    string full = content != null && content.propertyType == SerializedPropertyType.ManagedReference ? content.managedReferenceFullTypename ?? "" : "";
                    int cut = Math.Max(full.LastIndexOf('.'), full.LastIndexOf(' '));
                    string typeName = cut >= 0 ? full.Substring(cut + 1) : full;
                    if (typeName == "UnlimitedParameters")
                    {
                        about = true;
                        Unsure(Loc.T("VRCFury's Parameter Compressor can make the real number lower."));
                        continue;
                    }
                    if (typeName != "Toggle")
                    {
                        about = true;
                        Unsure(Loc.T("Some VRCFury components, such as Full Controller or SPS, can add values that are not counted here."));
                        continue;
                    }
                    bool slider = Bool(so, "content.slider", false);
                    string global = Bool(so, "content.useGlobalParam", false) ? FirstString(so, "content.globalParam") : null;
                    string name = string.IsNullOrWhiteSpace(global) ? "\0vf" + c.GetInstanceID() : global.Trim();
                    if (!string.IsNullOrWhiteSpace(global) && FeatureRules.IsBuiltin(name)) continue;
                    if (!declared.Add(name))
                    {
                        about = true;
                        Unsure(Loc.T("A VRCFury toggle uses a value that is already in the list, so it is counted once."));
                        continue;
                    }
                    int cost = slider ? 8 : 1;
                    bits += cost;
                    if (owners.TryGetValue(c, out var f)) { f.uploadBits += cost; f.syncedBits += cost; }
                }
            }
            return bits;
        }

        void CheckUploadBits()
        {
            if (_g.syncedBits > Vrc.MaxSyncedBits || _g.uploadBits <= Vrc.MaxSyncedBits || _g.uploadAdds.Count == 0) return;
            string tools = _g.uploadAdds.Count == 1 ? _g.uploadAdds[0].Key : Loc.F("{0} and {1}", _g.uploadAdds[0].Key, _g.uploadAdds[1].Key);
            AddFinding(FindingSeverity.Warning, "bits.upload",
                Loc.F("At upload the avatar may use about {0} of {1} menu memory slots, counting the values from {2}. VRChat only syncs {1}.", _g.uploadBits, Vrc.MaxSyncedBits, tools),
                null, Vrc.GetParameters(_descriptor));
        }

        // MA keeps a merged controller's own Write Defaults unless Match Avatar Write Defaults is ticked.
        void CheckMergeWriteDefaults()
        {
            foreach (var c in _mergeAnimators)
            {
                if (c == null) continue;
                RuntimeAnimatorController animator;
                int layerType;
                using (var so = new SerializedObject(c))
                {
                    if (Bool(so, "matchAvatarWriteDefaults", true)) continue;
                    var a = so.FindProperty("animator");
                    animator = a != null && a.propertyType == SerializedPropertyType.ObjectReference ? a.objectReferenceValue as RuntimeAnimatorController : null;
                    layerType = FirstInt(so, -1, "layerType");
                }
                if (animator == null || layerType < 0) continue;
                ControllerNode target = null;
                foreach (var node in _g.controllers) if (node.playable.type == layerType) { target = node; break; }
                if (target == null || target.wdOn == target.wdOff) continue;
                var merged = animator;
                for (int depth = 0; merged is AnimatorOverrideController oc && depth < 8; depth++) merged = oc.runtimeAnimatorController;
                if (!(merged is AnimatorController ac)) continue;
                CountWriteDefaults(ac, out int on, out int off);
                if (on == off) continue;
                bool mergedOn = on > off, avatarOn = target.wdOn > target.wdOff;
                if (mergedOn == avatarOn) continue;
                AddFinding(FindingSeverity.Note, "wd.merge", mergedOn
                    ? Loc.F("Modular Avatar merges '{0}' with Write Defaults on while your {1} uses off. Tick Match Avatar Write Defaults on the Merge Animator to keep them the same.", animator.name, target.label)
                    : Loc.F("Modular Avatar merges '{0}' with Write Defaults off while your {1} uses on. Tick Match Avatar Write Defaults on the Merge Animator to keep them the same.", animator.name, target.label),
                    null, c.gameObject);
            }
        }

        static void CountWriteDefaults(AnimatorController c, out int on, out int off)
        {
            int id = c.GetInstanceID(), dirty = EditorUtility.GetDirtyCount(c);
            if (s_wdCache.TryGetValue(id, out var hit) && hit.dirty == dirty) { on = hit.on; off = hit.off; return; }
            on = off = 0;
            foreach (var layer in c.layers) CountStates(layer.stateMachine, new HashSet<AnimatorStateMachine>(), ref on, ref off);
            s_wdCache[id] = (dirty, on, off);
        }

        static void CountStates(AnimatorStateMachine sm, HashSet<AnimatorStateMachine> seen, ref int on, ref int off)
        {
            if (sm == null || !seen.Add(sm)) return;
            foreach (var cs in sm.states)
            {
                if (cs.state == null) continue;
                if (cs.state.writeDefaultValues) on++; else off++;
            }
            foreach (var child in sm.stateMachines) CountStates(child.stateMachine, seen, ref on, ref off);
        }

        static bool Bool(SerializedObject so, string path, bool fallback)
        {
            var p = so.FindProperty(path);
            return p != null && p.propertyType == SerializedPropertyType.Boolean ? p.boolValue : fallback;
        }

        static bool BoolAt(SerializedProperty e, string field)
        {
            var p = e.FindPropertyRelative(field);
            return p != null && p.propertyType == SerializedPropertyType.Boolean && p.boolValue;
        }

        static string StringAt(SerializedProperty e, string field)
        {
            var p = e.FindPropertyRelative(field);
            return p != null && p.propertyType == SerializedPropertyType.String ? p.stringValue : null;
        }
    }
}
