using System;

namespace Avistry.Textures
{
    // How a finding is addressed from outside the scan: its code plus which one of that code, counted in scan order.
    // The Checks tab, Before you upload, the AI helper and the test hooks all send and read this one form.
    internal static class FindingAddress
    {
        internal static string Make(string code, int nth) => code + "#" + nth;

        // Reads "code", "code#2", "check:code#2" and "features.code#2"; a missing number means the first one.
        internal static bool TryParse(string text, out string code, out int nth)
        {
            code = null; nth = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            if (s.StartsWith("check:", StringComparison.Ordinal)) s = s.Substring(6);
            if (s.StartsWith("features.", StringComparison.Ordinal)) s = s.Substring(9);
            int hash = s.IndexOf('#');
            if (hash >= 0)
            {
                if (!int.TryParse(s.Substring(hash + 1), out nth) || nth < 0) return false;
                s = s.Substring(0, hash);
            }
            if (s.Length == 0) return false;
            code = s;
            return true;
        }
    }

    // What a finding means, said once beside the checks: Plain is the translated line under a row in Checks,
    // Why is the AI helper's English reason.
    internal static class FindingMeaning
    {
        internal static string Plain(string code)
        {
            switch (code)
            {
                case "wd.mixed": return Loc.T("Mixed settings can make a part keep its last look after you turn a switch off. VRChat advises one setting for all layers.");
                case "poi.inactive": return Loc.T("Harmless unless a switch is meant to change these settings.");
                case "bits.over": return Loc.T("Your menu memory is full. Remove or hide a switch before adding more.");
                case "bits.near": return Loc.T("Your menu memory is almost full.");
                case "bits.upload": return Loc.T("An estimate: Modular Avatar and VRCFury add these values when you upload. Remove switches you do not need before you upload.");
                case "wd.merge": return Loc.T("Avistry does not change this. Mixed settings can make a part keep its last look after you turn a switch off.");
                case "menu.full": return Loc.T("A menu page has more than 8 items; VRChat will not show the extra ones.");
                case "menu.empty": return Loc.T("This folder is empty in VRChat.");
                case "menu.cycle": return Loc.T("This folder points back to a page above it.");
                case "param.unused": return Loc.T("A saved value no switch uses. Safe to ignore.");
                case "menu.missing": return Loc.T("The menu item has no value to change, so it does nothing in VRChat.");
                case "menu.duplicate": return Loc.T("Two items with the same name are hard to tell apart in VRChat.");
                case "anim.missingpart": return Loc.T("The animation points at a part this avatar does not have, so it does nothing in VRChat. Point it at the right part.");
                case "anim.missingshape": return Loc.T("The part has no shape key with that name, so the animation changes nothing.");
                case "anim.deletedshape": return Loc.T("A Modular Avatar Shape Changer is set to delete this shape key, so the animation cannot move it. Select it to check the Shape Changer.");
                case "param.notincontroller": return Loc.T("The animations use a value the controller does not have, so VRChat skips it.");
                case "layer.weightzero": return Loc.T("VRChat never plays a layer that starts at weight 0 unless something turns it on.");
                case "state.empty": return Loc.T("Flipping this switch changes nothing because its states have no animation.");
                default: return null;
            }
        }

        internal static string Why(string code)
        {
            switch (code)
            {
                case "bits.over": return "VRChat can only share 256 bits of switch values with other players, so the SDK complains and the extra switches cannot work for them.";
                case "bits.near": return "Nearly all of the 256 shared bits are used, so the next switch or slider you add may not fit.";
                case "menu.full": return "VRChat shows only 8 items per menu page, so the extra ones can never be reached.";
                case "menu.cycle": return "A sub-menu that leads back to a page above it can trap the person in a loop.";
                case "menu.noparam": return "A menu item with no parameter does nothing when it is pressed.";
                case "menu.unused": return "The menu shows a switch that nothing in the animations listens to, so pressing it does nothing.";
                case "param.duplicate": return "The same parameter name twice in the list can make the SDK or the animator pick the wrong one.";
                case "param.int": return "A number that only ever holds one real value costs 8 shared bits when an on/off value would cost 1.";
                case "param.unused": return "A parameter nobody uses still takes up shared bits and clutter.";
                case "poi.breaks": return "A switch changes a material in a way that stops working once the material is locked, so it will look broken in game.";
                case "poi.inactive": return "A switch changes material values that will no longer do anything once the material is locked.";
                case "wd.mixed": return "Mixed Write Defaults settings can make switches fight or leave things stuck on.";
                case "anim.missingpart": return "An animation points at an object that is not on this avatar, so that part of the switch does nothing.";
                case "anim.missingshape": return "An animation points at a blendshape that is gone, so that part of the switch does nothing.";
                case "layer.weightzero": return "An animator layer with weight 0 is switched off, so the switch on it never shows.";
                case "twin.differs": return "The PC and Quest versions must have the same value list, in the same order, or saved values and switches break between them.";
                default: return "Checks found something in the switches or menu that may stop them working as intended.";
            }
        }
    }
}
