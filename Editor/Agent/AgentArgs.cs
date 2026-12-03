using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    internal class AgentArgs
    {
        internal const int MaxStrokePoints = 2048;
        internal const int MaxIds = 4096;
        internal const int MaxPiecesPerPage = 1024;
        internal const int DefaultPieces = 256;
        internal const int MinPictureSize = 256, MaxPictureSize = 1024, DefaultPictureSize = 512, MaxInlinePictureSize = 512;
        internal const int MaxWritesPerWindow = 20;
        internal const double WriteWindowSeconds = 10;

        public string action;

        public string part;
        public string partId;
        public int? materialSlot;
        public string texture;
        public string onLayers;
        public string tab;
        public string mode;
        public int[] ids;
        public string kind;
        public string name;
        public string layerId;
        public bool? enabled;
        public float? opacity;
        public string blend;
        public string maskMode;
        public bool? clip;
        public Dictionary<string, object> fields;
        public int? toIndex;
        public float? hue;
        public float? saturation;
        public float? brightness;
        public string colour;
        public int? swatch;
        public bool? matchBrightness;
        public float? strength;
        public float? size;
        public float? hardness;
        public Vector2[] points;
        public float? pressure;
        public Vector2? gradientFrom, gradientTo;
        public float? u, v;
        public int? index;
        public int? offset, max;
        public string concept, query;
        public bool? use;

        internal const int MaxBatchSteps = 50;
        internal const int MaxLassoPoints = 64;
        internal const int MaxNameList = 64;

        // Avatar and batch.
        public string avatar, avatarId;
        public string objectId;
        public AgentArgs[] steps;
        public bool? dryRun;

        // Selection, layer menu, pictures.
        public string how;
        public float? tolerance;
        public bool? contiguous;
        public string item;
        public string view;

        // Animations & Toggles.
        public string featureId;
        public string[] featureIds;
        public bool? planOnly;
        public float? defaultValue;
        public bool? saved;
        public string menuName;
        public string page, toPage;
        public string code;
        public string[] objects;
        public bool? synced;
        public float? value;
        public int? option;

        // Performance.
        public int? cap;

        // Notes.
        public string topic, text, about, noteId;
        public bool? pinned;

        // Dreaming and colour help.
        public string pattern, shape, scheme;
        public string[] colours;
        public float? scale, angle, softness, rotation;
        public int? seed, onPiece;
        public Vector2? position, sizeUv;
        public bool? tiled;

        // Batch step names and references ("$name.key"), and the raw steps for saved macros.
        public string stepAs, idsFrom;
        internal string stepsJson;
        internal static System.Func<string, AgentArgs[]> StepsParser;

        // Reads: several at once, and "unchanged since".
        public string[] reads;
        public string since;

        // Regions, masks, snapshots and images.
        public string bone, snapshot, compare, op, image;
        public float? amount, margin;
        public bool? mirror;

        // Looks and macros.
        public string recipe, style, like, macro;
        public string[] parts;

        // Notes and memory.
        public string why, noteKind, refKind, refId, scope, word, done, next;
        public int? maxChars;

        // Avatar health.
        public string platform, goal;
        public string[] planned;

        // Community tools.
        public string tool, component, objectPath;
        public Dictionary<string, object> settings;
        public string shader;
        public Dictionary<string, object> shaderOptions;
        public string[] shapeKeys;
        public string into, step;
        public Dictionary<string, object> swaps;
        public List<Dictionary<string, object>> maParameters;
    }
}
