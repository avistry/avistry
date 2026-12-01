using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal enum PerfRank { Excellent, Good, Medium, Poor, VeryPoor }

    internal enum PerfMetric
    {
        Triangles, TextureMemory, SkinnedMeshes, Meshes, MaterialSlots, Bones,
        PhysBones, PhysBoneTransforms, PhysBoneColliders, PhysBoneChecks,
        Contacts, Constraints, Animators, Lights, ParticleSystems, AudioSources,
        // Appended so the earlier numbers never change.
        BoundsSize, MaxParticles, MeshParticlePolys, ParticleTrails, ParticleCollision, TrailRenderers, LineRenderers,
        Cloths, ClothVertices, PhysicsColliders, Rigidbodies,
    }

    // The official VRChat rank tables, copied by hand. Each row holds the largest value still allowed for
    // Excellent, Good, Medium and Poor; anything above the last number is Very Poor.
    internal static class PerfLimits
    {
        internal const string TableDate = "2026-12-01";
        internal const int MetricCount = 27;

        static float[] L(params float[] v) => v;

        static readonly float[][] s_pc =
        {
            L(32000, 70000, 70000, 70000), L(40, 75, 110, 150), L(1, 2, 8, 16), L(4, 8, 16, 24),
            L(4, 8, 16, 32), L(75, 150, 256, 400),
            L(4, 8, 16, 32), L(16, 64, 128, 256), L(4, 8, 16, 32), L(32, 128, 256, 512),
            L(8, 16, 24, 32), L(100, 250, 300, 350), L(1, 4, 16, 32), L(0, 0, 0, 1), L(0, 4, 8, 16), L(1, 4, 8, 8),
            L(2.5f, 4, 5, 6), L(0, 300, 1000, 2500), L(0, 1000, 2000, 5000), L(0, 0, 1, 1), L(0, 0, 1, 1),
            L(1, 2, 4, 8), L(1, 2, 4, 8), L(0, 1, 1, 1), L(0, 50, 100, 200), L(0, 1, 8, 8), L(0, 1, 8, 8),
        };

        static readonly float[][] s_mobile =
        {
            L(7500, 10000, 15000, 20000), L(10, 18, 25, 40), L(1, 1, 2, 2), L(1, 1, 2, 2),
            L(1, 1, 2, 4), L(75, 90, 150, 150),
            L(0, 4, 6, 8), L(0, 16, 32, 64), L(0, 4, 8, 16), L(0, 16, 32, 64),
            L(2, 4, 8, 16), L(30, 60, 120, 150), L(1, 1, 1, 2), L(0, 0, 0, 0), L(0, 0, 0, 2), L(0, 0, 0, 0),
            L(2.5f, 4, 5, 6), L(0, 0, 0, 200), L(0, 0, 0, 400), L(0, 0, 0, 1), L(0, 0, 0, 1),
            L(0, 0, 0, 1), L(0, 0, 0, 1), L(0, 0, 0, 0), L(0, 0, 0, 0), L(0, 0, 0, 0), L(0, 0, 0, 0),
        };

        // What the user is aiming for. Good is the default; Medium and Poor are real goals for heavy avatars.
        // Remembered per project, never in the avatar or the scene.
        static PerfRank s_goal = PerfRank.Good;
        static bool s_goalRead;

        internal static PerfRank Goal
        {
            get
            {
                if (!s_goalRead)
                {
                    s_goalRead = true;
                    s_goal = ClampGoal(EditorPrefs.GetInt(GoalKey, (int)PerfRank.Good));
                }
                return s_goal;
            }
            set
            {
                s_goalRead = true;
                s_goal = ClampGoal((int)value);
                EditorPrefs.SetInt(GoalKey, (int)s_goal);
            }
        }

        static string GoalKey => "Avistry.Perf.Goal." + PlayerSettings.productGUID;

        static PerfRank ClampGoal(int v) => (PerfRank)Mathf.Clamp(v, (int)PerfRank.Good, (int)PerfRank.Poor);

        // The same sentence the Performance window and Before you upload show for why a platform is not Good.
        internal static string RankReasons(PerfReport rep, bool mobile)
        {
            var worst = mobile ? rep.mobileWorst : rep.pcWorst;
            if (rep.noReadWrite.Count > 0) return rep.noReadWrite.Count == 1 ? Loc.T("Very Poor because Read/Write is off on 1 part.") : Loc.F("Very Poor because Read/Write is off on {0} parts.", rep.noReadWrite.Count);
            if (worst <= PerfRank.Good) return Loc.T("Nothing blocks Good.");
            string text = null;
            int shown = 0;
            for (int i = 0; i < MetricCount && shown < 3; i++)
            {
                var m = (PerfMetric)i;
                if (rep.RankOf(m, mobile) != worst) continue;
                string one = Loc.F("{0} {1} (Good is {2})", Format(m, rep.Value(m, mobile)), Name(m).ToLowerInvariant().Replace("physbone", "PhysBone"), Format(m, Of(m, mobile)[1]));
                text = text == null ? one : text + ", " + one;
                shown++;
            }
            return Loc.F("{0} because of {1}.", RankName(worst), text);
        }

        // One line per count still above the goal, with how much it has to drop: "Texture memory 181 -> 150 MB (cut 32 MB)".
        internal static List<string> GoalGaps(PerfReport rep, bool mobile, PerfRank goal)
        {
            var lines = new List<string>();
            if (rep.noReadWrite.Count > 0) lines.Add(Loc.T("Turn Read/Write on for the model files (see the Read/Write card)"));
            for (int i = 0; i < MetricCount; i++)
            {
                var m = (PerfMetric)i;
                if (mobile && RemovedOnAndroid(m)) continue;
                if (rep.RankOf(m, mobile) <= goal) continue;
                float v = rep.Value(m, mobile), limit = Of(m, mobile)[(int)goal];
                if (m == PerfMetric.BoundsSize) limit = BoundsLimit(rep.boundsSize, (int)goal, out v);
                string plain = m == PerfMetric.TextureMemory ? v.ToString("0.#") : Format(m, v);
                lines.Add(v - limit > 0 && !IsFlag(m)
                    ? Loc.F("{0} {1} → {2} (cut {3})", Name(m), plain, Format(m, limit), Format(m, v - limit))
                    : Loc.F("{0} {1} → {2}", Name(m), plain, Format(m, limit)));
            }
            return lines;
        }

        internal static float[] Of(PerfMetric m, bool mobile) => (mobile ? s_mobile : s_pc)[(int)m];

        internal static PerfRank RankOf(PerfMetric m, float value, bool mobile)
        {
            var l = Of(m, mobile);
            for (int i = 0; i < l.Length; i++) if (value <= l[i]) return (PerfRank)i;
            return PerfRank.VeryPoor;
        }

        // Over these limits VRChat swaps the whole avatar for a fallback; other stats only lose the extra components.
        internal static bool Blocking(PerfMetric m) =>
            m == PerfMetric.Triangles || m == PerfMetric.TextureMemory || m == PerfMetric.SkinnedMeshes ||
            m == PerfMetric.Meshes || m == PerfMetric.MaterialSlots || m == PerfMetric.Bones;

        // The limit the size breaks at this rank and the size on that axis; the smallest broken limit wins.
        internal static float BoundsLimit(Vector3 size, int rank, out float value)
        {
            var side = new[] { 2.5f, 4f, 5f, 5f };
            var tall = new[] { 2.5f, 4f, 6f, 6f };
            rank = Mathf.Clamp(rank, 0, 3);
            float limit = side[rank], val = Mathf.Max(size.x, size.z);
            bool found = false;
            void Try(float v, float l)
            {
                if (v <= l) return;
                if (!found || l < limit || (l == limit && v > val)) { limit = l; val = v; found = true; }
            }
            Try(size.x, side[rank]); Try(size.y, tall[rank]); Try(size.z, side[rank]);
            value = val;
            return limit;
        }

        // The table allows 5 m on the sides and 6 m in height at Medium and Poor, so each axis is ranked on its own.
        internal static PerfRank BoundsRank(Vector3 size)
        {
            var side = new[] { 2.5f, 4f, 5f, 5f };
            var tall = new[] { 2.5f, 4f, 6f, 6f };
            PerfRank Axis(float v, float[] l)
            {
                for (int i = 0; i < l.Length; i++) if (v <= l[i]) return (PerfRank)i;
                return PerfRank.VeryPoor;
            }
            var r = Axis(size.x, side);
            var y = Axis(size.y, tall); if (y > r) r = y;
            var z = Axis(size.z, side); if (z > r) r = z;
            return r;
        }

        // VRChat removes these on Android, so they never count against the Android rank.
        internal static bool RemovedOnAndroid(PerfMetric m) =>
            m == PerfMetric.Lights || m == PerfMetric.AudioSources || m == PerfMetric.Cloths || m == PerfMetric.ClothVertices ||
            m == PerfMetric.PhysicsColliders || m == PerfMetric.Rigidbodies;

        // Yes/no stats in the table (trails and collision on particles).
        internal static bool IsFlag(PerfMetric m) => m == PerfMetric.ParticleTrails || m == PerfMetric.ParticleCollision;

        internal static string Name(PerfMetric m)
        {
            switch (m)
            {
                case PerfMetric.Triangles: return Loc.T("Triangles");
                case PerfMetric.TextureMemory: return Loc.T("Texture memory");
                case PerfMetric.SkinnedMeshes: return Loc.T("Skinned meshes");
                case PerfMetric.Meshes: return Loc.T("Basic meshes");
                case PerfMetric.MaterialSlots: return Loc.T("Material slots");
                case PerfMetric.Bones: return Loc.T("Bones");
                case PerfMetric.PhysBones: return Loc.T("PhysBones");
                case PerfMetric.PhysBoneTransforms: return Loc.T("PhysBone transforms");
                case PerfMetric.PhysBoneColliders: return Loc.T("PhysBone colliders");
                case PerfMetric.PhysBoneChecks: return Loc.T("PhysBone collision checks");
                case PerfMetric.Contacts: return Loc.T("Contacts");
                case PerfMetric.Constraints: return Loc.T("Constraints");
                case PerfMetric.Animators: return Loc.T("Animators");
                case PerfMetric.Lights: return Loc.T("Lights");
                case PerfMetric.ParticleSystems: return Loc.T("Particle systems");
                case PerfMetric.BoundsSize: return Loc.T("Bounds size (m)");
                case PerfMetric.MaxParticles: return Loc.T("Max particles");
                case PerfMetric.MeshParticlePolys: return Loc.T("Mesh particle polygons");
                case PerfMetric.ParticleTrails: return Loc.T("Particle trails");
                case PerfMetric.ParticleCollision: return Loc.T("Particle collision");
                case PerfMetric.TrailRenderers: return Loc.T("Trail renderers");
                case PerfMetric.LineRenderers: return Loc.T("Line renderers");
                case PerfMetric.Cloths: return Loc.T("Cloth");
                case PerfMetric.ClothVertices: return Loc.T("Cloth vertices");
                case PerfMetric.PhysicsColliders: return Loc.T("Physics colliders");
                case PerfMetric.Rigidbodies: return Loc.T("Rigidbodies");
                default: return Loc.T("Audio sources");
            }
        }

        // VRChat shows these five words in English in its own UI, so they stay English in every language.
        internal static string RankName(PerfRank r)
        {
            switch (r)
            {
                case PerfRank.Excellent: return "Excellent";
                case PerfRank.Good: return "Good";
                case PerfRank.Medium: return "Medium";
                case PerfRank.Poor: return "Poor";
                default: return "Very Poor";
            }
        }

        internal static Color RankColor(PerfRank r)
        {
            switch (r)
            {
                case PerfRank.Excellent: return new Color(0.40f, 0.85f, 0.55f);
                case PerfRank.Good: return new Color(0.62f, 0.85f, 0.40f);
                case PerfRank.Medium: return new Color(0.95f, 0.82f, 0.35f);
                case PerfRank.Poor: return new Color(0.96f, 0.60f, 0.30f);
                default: return new Color(0.95f, 0.40f, 0.38f);
            }
        }

        internal static string Format(PerfMetric m, float v)
        {
            if (m == PerfMetric.TextureMemory) return v.ToString("0.#") + " MB";
            if (m == PerfMetric.Triangles) return ((int)v).ToString("N0");
            if (m == PerfMetric.BoundsSize) return v.ToString("0.#");
            if (IsFlag(m)) return v > 0 ? Loc.T("on") : Loc.T("off");
            return ((int)v).ToString();
        }

        static string Short(PerfMetric m, float v)
        {
            if (m == PerfMetric.Triangles && v >= 1000) return (v / 1000f).ToString("0.#") + "k";
            if (IsFlag(m)) return v > 0 ? Loc.T("on") : Loc.T("off");
            return v.ToString("0.##");
        }

        internal static string LimitsText(PerfMetric m, bool mobile)
        {
            var l = Of(m, mobile);
            return Short(m, l[0]) + " / " + Short(m, l[1]) + " / " + Short(m, l[2]) + " / " + Short(m, l[3]);
        }

        // Distance to the next better rank, 0 when already Excellent.
        internal static float ToNextRank(PerfMetric m, float value, bool mobile, out PerfRank next)
        {
            var r = RankOf(m, value, mobile);
            next = r == PerfRank.Excellent ? r : (PerfRank)((int)r - 1);
            return r == PerfRank.Excellent ? 0f : value - Of(m, mobile)[(int)next];
        }
    }
}
