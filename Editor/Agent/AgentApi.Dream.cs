using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal static partial class AgentApi
    {
        const int DreamTileSize = 512, DreamMaxSize = 2048, DreamMaxColours = 5;

        static List<object> Pair(float x, float y) => new List<object> { Mathf.Round(x * 10000f) / 10000f, Mathf.Round(y * 10000f) / 10000f };

        static string PickWord(string word, string[] words)
        {
            if (string.IsNullOrEmpty(word)) return null;
            return words.FirstOrDefault(x => string.Equals(x, word.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        static AgentResult EditDream(AvatarTextureWindow w, AgentArgs a)
        {
            var slot = w.AutoCurrentSlot;
            var uv = w.AutoMeshUV;
            if (w.AutoCompositor == null || slot == null || slot.texture == null || uv == null) return NoTarget(a.action);

            bool hasPattern = !string.IsNullOrEmpty(a.pattern), hasShape = !string.IsNullOrEmpty(a.shape);
            if (hasPattern == hasShape)
                return Invalid(a.action, "Give exactly one of pattern or shape.",
                    "pattern: " + string.Join(", ", DreamPainter.Patterns) + ". shape: " + string.Join(", ", DreamPainter.Shapes) + ".");
            string pattern = null, shape = null;
            if (hasPattern && (pattern = PickWord(a.pattern, DreamPainter.Patterns)) == null)
                return Invalid(a.action, $"“{Clip(a.pattern)}” is not a pattern.", "pattern is one of: " + string.Join(", ", DreamPainter.Patterns) + ".");
            if (hasShape && (shape = PickWord(a.shape, DreamPainter.Shapes)) == null)
                return Invalid(a.action, $"“{Clip(a.shape)}” is not a shape.", "shape is one of: " + string.Join(", ", DreamPainter.Shapes) + ".");

            if (hasShape && (a.scale.HasValue || a.angle.HasValue))
                return Invalid(a.action, "scale and angle are for patterns.", "A shape is turned with rotation and sized with size_uv.");
            if (shape != "polygon" && a.points != null) return Invalid(a.action, "points is only for the polygon shape.");
            Vector2[] points = null;
            if (shape == "polygon")
            {
                points = a.points;
                if (points == null || points.Length < 3 || points.Length > DreamPainter.MaxPoints)
                    return Invalid(a.action, $"A polygon needs points: 3 to {DreamPainter.MaxPoints} pairs of numbers from 0 to 1.");
                foreach (var p in points)
                    if (!CheckRange(p.x, 0f, 1f) || !CheckRange(p.y, 0f, 1f)) return Invalid(a.action, "Every point is [u, v] with both numbers from 0 to 1.");
            }

            Color[] colours;
            if (a.colours == null) colours = new[] { Opaque(w.AutoBrushInfo.colour) };
            else
            {
                if (a.colours.Length < 1 || a.colours.Length > DreamMaxColours)
                    return Invalid(a.action, $"colours holds 1 to {DreamMaxColours} colours.");
                colours = new Color[a.colours.Length];
                for (int i = 0; i < colours.Length; i++)
                    if (!TryColour(a.colours[i], out colours[i])) return Invalid(a.action, "Every colour is like #RRGGBB.");
                for (int i = 0; i < colours.Length; i++) colours[i].a = 1f;
            }

            if (!CheckRange(a.scale, 1f, 64f)) return Invalid(a.action, "scale is a number from 1 to 64.");
            if (!CheckRange(a.angle, -360f, 360f)) return Invalid(a.action, "angle is degrees from -360 to 360.");
            if (!CheckRange(a.softness, 0f, 1f)) return Invalid(a.action, "softness is a number from 0 to 1.");
            if (!CheckRange(a.rotation, -180f, 180f)) return Invalid(a.action, "rotation is degrees from -180 to 180.");
            if (a.position.HasValue && (!CheckRange(a.position.Value.x, 0f, 1f) || !CheckRange(a.position.Value.y, 0f, 1f)))
                return Invalid(a.action, "position is [u, v] with both numbers from 0 to 1.");
            if (a.sizeUv.HasValue && (!CheckRange(a.sizeUv.Value.x, 0.01f, 4f) || !CheckRange(a.sizeUv.Value.y, 0.01f, 4f)))
                return Invalid(a.action, "size_uv is [width, height], each from 0.01 to 4 (1 is the whole texture).");

            if (a.onPiece.HasValue && a.ids != null) return Invalid(a.action, "Give on_piece or ids, not both.");
            List<int> pieceIds = null;
            Rect pieceBounds = default;
            if (a.onPiece.HasValue)
            {
                if (!TryIds(w, new[] { a.onPiece.Value }, a.action, out pieceIds, out var failPiece)) return failPiece;
                pieceBounds = uv.PieceStats(null, 0)[a.onPiece.Value].bounds;
                if (pieceBounds.width <= 0f || pieceBounds.height <= 0f)
                    return Invalid(a.action, $"Piece {a.onPiece.Value} has no area on this texture.");
            }
            else if (a.ids != null && !TryIds(w, a.ids, a.action, out pieceIds, out var failIds)) return failIds;

            var root = w.AutoAvatarRoot();
            if (root == null) return Fail(a.action, AgentResult.Codes.NoTarget, "No avatar is chosen yet.", "Ask the person to click the avatar in the Hierarchy.");
            var needs = NeedsFiles(a.action, root);
            if (needs != null) return needs;

            Vector2 position = new Vector2(0.5f, 0.5f), sizeUv = hasPattern ? Vector2.one : new Vector2(0.25f, 0.25f);
            if (a.onPiece.HasValue)
            {
                position = pieceBounds.center;
                float side = Mathf.Min(pieceBounds.width, pieceBounds.height);
                sizeUv = hasPattern ? pieceBounds.size : new Vector2(side, side);
            }
            if (a.position.HasValue) position = a.position.Value;
            if (a.sizeUv.HasValue) sizeUv = a.sizeUv.Value;
            sizeUv = new Vector2(Mathf.Clamp(sizeUv.x, 0.01f, 4f), Mathf.Clamp(sizeUv.y, 0.01f, 4f));
            float rotation = a.rotation ?? 0f;
            bool tiled = a.tiled ?? false;

            int px, py;
            if (hasShape || tiled) px = py = DreamTileSize;
            else
            {
                px = Mathf.Clamp(Mathf.RoundToInt(slot.texture.width * sizeUv.x), 64, DreamMaxSize);
                py = Mathf.Clamp(Mathf.RoundToInt(slot.texture.height * sizeUv.y), 64, DreamMaxSize);
            }
            var spec = new DreamPainter.Spec
            {
                pattern = pattern, shape = shape, colours = colours, width = px, height = py, scale = a.scale ?? 8f,
                angle = a.angle ?? 0f, softness = a.softness ?? 0f, seed = a.seed ?? 1, tiled = tiled, points = points,
            };
            DreamPainter.Resolve(spec, out float scaleUsed, out float angleUsed);

            string word = pattern ?? shape;
            string layerName = Clip(string.IsNullOrWhiteSpace(a.name) ? "Dream " + word : a.name);
            string path = WriteDream(root, layerName, DreamPainter.Render(spec), px, py, tiled);
            if (path == null) return Fail(a.action, AgentResult.Codes.Unsupported, "The picture could not be written or loaded.", "Ask the person to look at the Console in Unity.");
            var image = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (image == null) return Fail(a.action, AgentResult.Codes.Unsupported, "The picture was written but Unity could not load it.", "Ask the person to look at the Console in Unity.");

            var layer = new ImageLayer { name = layerName, image = image, position = position, size = sizeUv, rotation = rotation, tiled = tiled };
            return InScope(w, hasPattern ? "Dream a pattern" : "Dream a shape", EditAnswers(null), () =>
            {
                w.AutoInsertLayer(layer);
                if (pieceIds != null)
                {
                    w.AutoCommit("AI: Dream", () => layer.SetLimit(MaskMode.SelectedIslands, layer.invertMask, new List<int>(pieceIds), new List<int>(), null));
                }
                AgentLive.Touch("layer", layer.id, "Dreamed " + word);
                AgentLive.Show(AvistryContext.Textures, "Layers");
                int pieces = layer.maskMode == MaskMode.SelectedIslands ? layer.islands.Count : 0;
                var data = D(
                    ("layer_id", layer.id), ("png", path), ("size", D(("width", px), ("height", py))),
                    ("placed", D(
                        ("position", Pair(layer.position.x, layer.position.y)), ("size_uv", Pair(layer.size.x, layer.size.y)),
                        ("rotation", layer.rotation), ("tiled", layer.tiled), ("pieces", pieces),
                        ("mask_mode", (int)layer.maskMode >= 0 && (int)layer.maskMode < MaskWords.Length ? MaskWords[(int)layer.maskMode] : "other"))),
                    ("drawn", D(
                        ("kind", pattern != null ? "pattern" : "shape"), ("name", word), ("colours", colours.Select(c => (object)Hex(c)).ToList()),
                        ("scale", hasPattern ? (object)scaleUsed : null), ("angle", hasPattern ? (object)angleUsed : null),
                        ("seed", spec.seed), ("softness", spec.softness))));
                var res = Done(a.action, data, $"Dreamed {word} as layer “{layer.name}”");
                res.message = "The PNG is Avistry's own new file under Assets/Avistry. It stays in the project if the layer is undone.";
                return res;
            });
        }

        static Color Opaque(Color c) { c.a = 1f; return c; }

        // The PNG is a new file the tool owns; a name clash gets a number, never an overwrite.
        static string WriteDream(Transform root, string name, Color32[] pixels, int width, int height, bool tiled)
        {
            string folder = "Assets/Avistry/" + ToggleBuilder.Sanitize(root.name) + "/Dreams";
            ToggleWriterOwn.EnsureFolder(folder);
            string file = ToggleBuilder.Sanitize(name);
            if (file.Length > 40) file = file.Substring(0, 40);
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + file + ".png");
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            byte[] png;
            try
            {
                tex.SetPixels32(pixels);
                tex.Apply(false);
                png = tex.EncodeToPNG();
            }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
            File.WriteAllBytes(path, png);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(path) is TextureImporter imp)
            {
                imp.textureType = TextureImporterType.Default;
                imp.sRGBTexture = true;
                imp.alphaSource = TextureImporterAlphaSource.FromInput;
                imp.alphaIsTransparency = true;
                imp.mipmapEnabled = true;
                imp.isReadable = false;
                imp.npotScale = TextureImporterNPOTScale.None;
                imp.wrapMode = tiled ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                imp.maxTextureSize = DreamMaxSize;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.SaveAndReimport();
            }
            else return null;
            return path;
        }

        static readonly string[] HarmonySchemes = { "complementary", "analogous", "triad", "split", "mono" };

        static AgentResult ReadHarmony(AgentArgs a)
        {
            if (!TryColour(a.colour, out var baseColour)) return Invalid(a.action, "Give colour like #RRGGBB.");
            string scheme = a.scheme == null ? "complementary" : a.scheme.Trim().ToLowerInvariant().Replace(' ', '_');
            switch (scheme)
            {
                case "split_complementary": case "split-complementary": scheme = "split"; break;
                case "triadic": scheme = "triad"; break;
                case "monochrome": case "monochromatic": scheme = "mono"; break;
            }
            if (Array.IndexOf(HarmonySchemes, scheme) < 0)
                return Invalid(a.action, $"“{Clip(a.scheme)}” is not a scheme.", "scheme is one of: " + string.Join(", ", HarmonySchemes) + ".");

            Color.RGBToHSV(baseColour, out float h, out float s, out float v);
            Color At(float degrees, float sat, float val) =>
                Color.HSVToRGB(Mathf.Repeat(h + degrees / 360f, 1f), Mathf.Clamp01(sat), Mathf.Clamp01(val));
            var list = new List<(Color colour, string role)> { (baseColour, "base") };
            switch (scheme)
            {
                case "complementary":
                    list.Add((At(180, s, v), "complement, the opposite on the colour wheel"));
                    list.Add((At(0, s * 0.35f, Mathf.Max(v, 0.9f)), "soft tint of the base, for large calm areas"));
                    list.Add((At(180, s, v * 0.55f), "dark shade of the complement, for shadows and lines"));
                    break;
                case "analogous":
                    list.Add((At(-30, s, v), "neighbour, 30 degrees one way"));
                    list.Add((At(30, s, v), "neighbour, 30 degrees the other way"));
                    list.Add((At(180, s * 0.7f, v), "accent, softened complement, use sparingly"));
                    break;
                case "triad":
                    list.Add((At(120, s, v), "triad, a third of the wheel on"));
                    list.Add((At(240, s, v), "triad, two thirds on"));
                    list.Add((At(0, s * 0.3f, Mathf.Max(v, 0.92f)), "soft tint of the base, to calm the three"));
                    break;
                case "split":
                    list.Add((At(150, s, v), "split, next to the complement"));
                    list.Add((At(210, s, v), "split, the other side of the complement"));
                    list.Add((At(0, s, v * 0.5f), "dark shade of the base, for shadows and lines"));
                    break;
                default:
                    list.Insert(0, (At(0, s, v * 0.45f), "dark shade"));
                    list.Insert(1, (At(0, s, v * 0.7f), "shade"));
                    list.Add((At(0, s * 0.55f, Mathf.Min(1f, v * 1.2f + 0.1f)), "tint"));
                    list.Add((At(0, s * 0.25f, 0.97f), "light tint"));
                    break;
            }
            var colours = list.Select(x => (object)D(("colour", Hex(x.colour)), ("role", x.role))).ToList();
            var data = D(("colour", Hex(baseColour)), ("scheme", scheme), ("colours", colours));
            if (s < 0.05f) data["note"] = "The base colour is grey, so it has no hue to turn. The result is greys.";
            return AgentResult.Ok(a.action, data);
        }

        // The piece map for avistry_request picture with view "pieces". Same data as MakePicture, plus a legend.
        internal static AgentResult MakePiecesPicture(AvatarTextureWindow w, int size)
        {
            var uv = w.AutoMeshUV;
            if (uv == null) return NoTarget("picture");
            size = Mathf.Clamp(size, AgentArgs.MinPictureSize, AgentArgs.MaxPictureSize);
            var ids = uv.RasterIslandIdMap(size, size, 0, CancellationToken.None);
            var pixels = PieceMap.Render(ids, size, out var entries);
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            byte[] png;
            try
            {
                tex.SetPixels32(pixels);
                tex.Apply(false);
                png = tex.EncodeToPNG();
            }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
            Directory.CreateDirectory(PictureFolder);
            string file = PictureFolder + "/agent-pieces.png";
            File.WriteAllBytes(file, png);

            var info = uv.PieceStats(null, 0);
            var legend = new List<object>();
            foreach (var e in entries)
            {
                if (legend.Count >= PieceMap.MaxEntries) break;
                int part = e.id < info.Length ? info[e.id].part : -1;
                var renderer = part >= 0 && part < uv.parts.Count ? uv.parts[part].renderer : null;
                legend.Add(D(("id", e.id), ("part", renderer != null ? renderer.name : null), ("colour", Hex(e.colour)), ("labelled", e.labelled)));
            }
            var data = D(("path", file), ("width", size), ("height", size));
            if (size <= AgentArgs.MaxInlinePictureSize) data["base64"] = Convert.ToBase64String(png);
            data["legend"] = legend;
            data["pieces_shown"] = entries.Count;
            data["truncated"] = entries.Count > legend.Count;
            AgentAccess.Log("Showed a numbered picture of the pieces");
            return Done("picture", data, "Showed a numbered picture of the pieces");
        }
    }
}
