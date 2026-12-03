using System.Linq;
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Search;
using UnityEngine;

namespace Avistry.Textures
{
    // Avistry in Unity Search (Ctrl+K, then "av:"): the modules and their pages, the community tools, the lessons in the
    // glossary and the current avatar's switches. It only reads and navigates; nothing here changes an asset or the scene.
    // Opening a tool's own window may select the avatar first, which is only a selection.
    internal static class AvistrySearchProvider
    {
        internal const string ProviderId = "av";
        const int MaxHits = 40;

        internal sealed class Hit
        {
            internal string id, label, detail, kind;
            internal int score;
            internal Action open;
            // Only on a tool hit for a ready tool: opens the tool's own window on the current avatar.
            internal Action openTool;
        }

        [MenuItem("Tools/Avistry/Search…", false, 54)]
        static void OpenSearch() => SearchService.ShowContextual(ProviderId);

        [SearchItemProvider]
        static SearchProvider CreateProvider()
        {
            var p = new SearchProvider(ProviderId, "Avistry")
            {
                filterId = "av:",
                priority = 80,
                showDetails = true,
                isExplicitProvider = false,
            };
            p.fetchItems = (context, items, provider) =>
            {
                foreach (var h in Find(context.searchQuery))
                    items.Add(provider.CreateItem(context, h.id, h.score, h.label, h.detail, null, h));
                return null;
            };
            p.actions.Add(new SearchAction(ProviderId, "open", null, Loc.T("Open")) { handler = (item) => (item.data as Hit)?.open?.Invoke() });
            p.actions.Add(new SearchAction(ProviderId, "open_tool", null, Loc.T("Open the tool"))
            {
                enabled = (items) => items.Count == 1 && items.All(i => (i.data as Hit)?.openTool != null),
                handler = (item) => (item.data as Hit)?.openTool?.Invoke(),
            });
            return p;
        }

        // Test hook and the provider's one source of results. Lower scores are better.
        internal static List<Hit> Find(string query)
        {
            var words = Words(query);
            var hits = new List<Hit>();
            AddPages(hits, words);
            AddSwitches(hits, words);
            AddTools(hits, words);
            AddConcepts(hits, words);
            hits.Sort((a, b) => a.score != b.score ? a.score.CompareTo(b.score) : string.CompareOrdinal(a.label, b.label));
            if (hits.Count > MaxHits) hits.RemoveRange(MaxHits, hits.Count - MaxHits);
            return hits;
        }

        static string[] Words(string query)
        {
            string q = (query ?? "").Trim();
            if (q.StartsWith("av:", StringComparison.OrdinalIgnoreCase)) q = q.Substring(3);
            return q.ToLowerInvariant().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        }

        // Every word must appear somewhere in the text.
        static bool Matches(string[] words, string text)
        {
            if (words.Length == 0) return true;
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.ToLowerInvariant();
            foreach (var w in words) if (t.IndexOf(w, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        static bool Usable(string module)
        {
            if (module == AvistryContext.Modules || module == AvistryContext.Updates || module == AvistryContext.UploadCheck) return true;
            var m = ModuleRegistry.Find(module);
            return m != null && m.Available && ModuleRegistry.IsEnabled(module);
        }

        // Where a search result lands. The Textures window and the shell windows open differently.
        internal static void Go(string module, string page = null, string focus = null)
        {
            if (module == AvistryContext.Textures)
            {
                if (string.IsNullOrEmpty(page)) AvatarTextureWindow.Open(false);
                else AvatarTextureWindow.OpenOn(new NavEntry { module = module, page = page, focus = focus });
                return;
            }
            AvistryShellWindow.OpenModule(module, null)?.Navigate(module, page, focus);
        }

        static void AddPages(List<Hit> hits, string[] words)
        {
            // Keywords are plain English so a search works in any language; the label shown is translated.
            Page(hits, words, AvistryContext.Textures, null, Loc.T("Textures"), "textures texture recolour recolor colour color paint image png");
            Page(hits, words, AvistryContext.Textures, "Target", StudioGUI.Label("tab.target", "Pick"), "pick part texture choose material");
            Page(hits, words, AvistryContext.Textures, "Colour", StudioGUI.Label("tab.colour", "Recolour"), "recolour recolor colour color hue change shade tint material");
            Page(hits, words, AvistryContext.Textures, "Select", StudioGUI.Label("tab.select", "Limit"), "limit select pieces islands uv wand mask");
            Page(hits, words, AvistryContext.Textures, "Paint", StudioGUI.Label("tab.paint", "Paint"), "paint brush layers gradient fade draw blend decal stamp");
            Page(hits, words, AvistryContext.Textures, "Save", StudioGUI.Label("tab.save", "Save"), "save export bake png material new copy");
            Page(hits, words, AvistryContext.Features, null, Loc.T("Animations & Toggles"), "animations toggles switches clothing outfit menu hide show fade");
            Page(hits, words, AvistryContext.Features, "Overview", Loc.T("Overview"), "overview switches list toggles");
            Page(hits, words, AvistryContext.Features, "Checks", Loc.T("Checks"), "checks problems errors parameters menu memory");
            Page(hits, words, AvistryContext.Features, "Create", Loc.T("Create"), "create add new switch toggle clothing outfit hide show fade");
            Page(hits, words, AvistryContext.Performance, null, Loc.T("Performance"), "performance rank poor quest lighter fps polygons materials bones lag");
            Page(hits, words, AvatarWorkbenchModule.Id, "preview", Loc.T("Preview"), "avatar compare original pose lighting scrub frame");
            Page(hits, words, AvatarWorkbenchModule.Id, "checkpoints", Loc.T("Checkpoints"), "avatar save snapshot compare review restore");
            Page(hits, words, AvatarWorkbenchModule.Id, "motion", Loc.T("Motion"), "physbone eye gesture expression outfit fit");
            Page(hits, words, AvatarWorkbenchModule.Id, "platforms", Loc.T("PC and Quest"), "avatar pair menus parameters outfits texture cap");
            Page(hits, words, AvatarWorkbenchModule.Id, "assets", Loc.T("Assets"), "colour roles asset usage animation rename batch texture export");
            Page(hits, words, AvatarWorkbenchModule.Id, "helper", Loc.T("Helper plans"), "ai review before after approve rerun roll back");
            Page(hits, words, AvistryContext.Modules, null, Loc.T("Modules"), "modules turn on off tools");
            Page(hits, words, AvistryContext.Updates, null, Loc.T("Updates"), "updates version new install stable dev");
            Page(hits, words, AvistryContext.UploadCheck, null, Loc.T("Before you upload"), "upload check publish vrchat problems");
        }

        static void Page(List<Hit> hits, string[] words, string module, string page, string label, string keywords)
        {
            if (!Usable(module)) return;
            string full = page == null ? label : ModuleBar.NameOf(module) + " · " + label;
            if (!Matches(words, label + " " + ModuleBar.NameOf(module) + " " + keywords)) return;
            bool nameHit = words.Length > 0 && Matches(words, label);
            hits.Add(new Hit
            {
                id = "page:" + module + (page == null ? "" : "/" + page),
                label = full,
                detail = Loc.T("Open this page"),
                kind = "page",
                score = (nameHit ? 0 : 5) + (page == null ? 0 : 1),
                open = () => Go(module, page),
            });
        }

        // The avatar's switches, only from what a scan already found. A scan per keystroke would stall the editor.
        static void AddSwitches(List<Hit> hits, string[] words)
        {
            if (words.Length == 0 || !Usable(AvistryContext.Features)) return;
            var root = AvistryContext.CurrentAvatar;
            var d = root == null ? null : Vrc.DescriptorOn(root);
            var graph = d == null ? null : FeatureScanner.TryGetCached(d);
            if (graph == null) return;
            foreach (var f in graph.features)
            {
                if (f.hidden || !Matches(words, f.label)) continue;
                string featureId = f.id;
                var desc = d;
                hits.Add(new Hit
                {
                    id = "switch:" + f.id,
                    label = f.label,
                    detail = Loc.F("A switch on {0}", root.name),
                    kind = "switch",
                    score = 8,
                    open = () => { AvistryContext.SetCurrentAvatar(root); FeaturesWindow.Open(desc, featureId); },
                });
            }
        }

        // The community tools, with what each does at upload. The result opens the tool list in Modules; a ready tool
        // can also be opened itself, the same as the Open button in that list.
        static void AddTools(List<Hit> hits, string[] words)
        {
            if (words.Length == 0) return;
            foreach (var t in CommunityTools.All)
            {
                if (!Matches(words, t.Name + " " + t.SearchWords + " tool tools community")) continue;
                string state = !t.Found ? Loc.T("Missing") : t.Compiled ? Loc.T("Installed") : Loc.T("Not working");
                string problem = CommunityTools.Problem(t);
                var tool = t;
                hits.Add(new Hit
                {
                    id = "tool:" + t.Id,
                    label = t.Name + " · " + state,
                    detail = problem != null ? problem + " " + Loc.T(t.Effect) : Loc.T(t.Effect),
                    kind = "tool",
                    score = Matches(words, t.Name) ? 3 : 9,
                    open = () => Go(AvistryContext.Modules, "tools"),
                    openTool = t.Ready && CommunityTools.MenuOf(t.Id) != null ? () => OpenTool(tool) : (Action)null,
                });
            }
        }

        static void OpenTool(CommunityTools.Tool tool)
        {
            var root = AvistryContext.CurrentAvatar;
            // When its menu moved in this version, the tool list is the next best place: its row says what to do.
            CommunityTools.OpenLater(tool.Id, root != null ? root.gameObject : null, ok => { if (!ok) Go(AvistryContext.Modules, "tools"); });
        }

        static Dictionary<string, string> s_english;

        // English titles and aliases by concept id, so a lesson is found in English whatever the language is.
        static Dictionary<string, string> English()
        {
            if (s_english != null) return s_english;
            s_english = new Dictionary<string, string>();
            if (Loc.Current == "en") return s_english;
            try
            {
                string path = Glossary.JsonPath;
                var asset = path == null ? null : AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                var data = asset == null ? null : JsonUtility.FromJson<Glossary.Data>(asset.text);
                if (data?.entries != null)
                    foreach (var e in data.entries)
                        s_english[e.id] = e.title + " " + string.Join(" ", e.aliases ?? new string[0]) + " " + string.Join(" ", e.alsoCalled ?? new string[0]);
            }
            catch (Exception) { }
            return s_english;
        }

        [InitializeOnLoadMethod]
        static void ForgetEnglish() => Loc.Changed += () => s_english = null;

        static void AddConcepts(List<Hit> hits, string[] words)
        {
            if (words.Length == 0) return;
            var en = English();
            var found = new List<Hit>();
            foreach (var e in Glossary.All)
            {
                string names = e.title + " " + string.Join(" ", e.aliases ?? new string[0]) + " " + string.Join(" ", e.alsoCalled ?? new string[0]);
                en.TryGetValue(e.id, out string english);
                int score;
                if (Matches(words, names) || Matches(words, english)) score = 12;
                else if (Matches(words, e.tip + " " + e.definition)) score = 40;
                else continue;
                string id = e.id;
                bool canShow = ConceptCard.ShowMeHandler != null && !string.IsNullOrEmpty(e.tryIt) && (!string.IsNullOrEmpty(e.tryTab) || !string.IsNullOrEmpty(e.tryControl));
                found.Add(new Hit
                {
                    id = "concept:" + id,
                    label = e.title,
                    detail = canShow ? Loc.T("Lesson. Opens and shows you where.") : Loc.T("Lesson. Opens the glossary."),
                    kind = "concept",
                    score = score,
                    open = () => { if (canShow) ConceptCard.ShowMeHandler(id); else ConceptCard.OpenInTree(id); },
                });
            }
            hits.AddRange(found.OrderBy(h => h.score).Take(12));
        }
    }
}
