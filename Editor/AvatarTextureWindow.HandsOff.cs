using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The person's side of "hands off": marks on pieces and layers that the AI helper can read but not change.
    partial class AvatarTextureWindow
    {
        static GUIStyle s_handsOffChip;

        string HandsOffTexture() => AgentApi.HandsOffTextureKey(CurrentSlot?.texture, CurrentSlot?.assetPath);

        bool LayerHandsOff(Layer l) => l != null && AgentApi.IsHandsOff(AutoAvatarRoot(), AgentApi.HandsOffLayer, l.id);

        void ToggleLayerHandsOff(Layer l)
        {
            var root = AutoAvatarRoot();
            if (root == null || l == null) return;
            bool on = !AgentApi.IsHandsOff(root, AgentApi.HandsOffLayer, l.id);
            AgentApi.SetHandsOff(root, AgentApi.HandsOffLayer, new[] { l.id }, LayerDisplayName(l), null, on);
            Repaint();
        }

        void AddLayerHandsOffItem(GenericMenu menu, Layer l)
        {
            if (l == null || AutoAvatarRoot() == null) return;
            menu.AddSeparator("");
            bool on = LayerHandsOff(l);
            menu.AddItem(new GUIContent(on ? Loc.T("Let the AI helper change this") : Loc.T("Hands off for the AI helper"),
                Loc.T("The AI helper can still see this layer, but cannot change it.")), false, () => ToggleLayerHandsOff(l));
        }

        // The Limit card's ⋯ menu: mark the selected pieces.
        void FillHandsOffSelectionMenu(GenericMenu menu)
        {
            var root = AutoAvatarRoot();
            var pieces = _selection.Where(IsCurrentPiece).ToList();
            string tex = HandsOffTexture();
            bool any = root != null && pieces.Count > 0 && !SelectionUsesFaces(PendingLayerLimit);
            bool allOn = any && pieces.All(i => AgentApi.IsHandsOff(root, AgentApi.HandsOffPiece, i.ToString(), tex));
            string why = Loc.T("Pick some pieces first.");
            StudioGUI.AddItem(menu, allOn ? Loc.T("Let the AI helper change these") : Loc.T("Hands off for the AI helper"), any, why, () =>
            {
                AgentApi.SetHandsOff(root, AgentApi.HandsOffPiece, pieces.Select(i => i.ToString()).ToList(), Loc.T("Piece"), tex, !allOn);
                Repaint();
            });
        }

        // A small "Lock" chip on a row the AI helper must not change.
        internal static void DrawHandsOffChip(Rect r)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            var fill = StudioGUI.Danger;
            fill.a = 0.85f;
            EditorGUI.DrawRect(r, fill);
            s_handsOffChip ??= new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 8, padding = new RectOffset(), normal = { textColor = Color.black } };
            GUI.Label(r, new GUIContent(Loc.T("Lock"), Loc.T("Hands off: the AI helper cannot change this.")), s_handsOffChip);
        }
    }
}
