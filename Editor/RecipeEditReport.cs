using System.Collections.Generic;
using System.Linq;

namespace Avistry.Textures
{
    /// <summary>
    /// What one recipe change did to the layer list: which layers it added and which a change named as re-masked. Built from a snapshot
    /// taken before the change, so a caller learns it from the recipe itself instead of tracking it on the side.
    /// </summary>
    internal sealed class RecipeEditReport
    {
        readonly TextureRecipe _beginRecipe;
        readonly HashSet<string> _before = new HashSet<string>();
        readonly HashSet<string> _named = new HashSet<string>();
        readonly List<Layer> _added = new List<Layer>();
        readonly List<Layer> _remasked = new List<Layer>();
        bool _finished;

        RecipeEditReport(TextureRecipe recipe)
        {
            _beginRecipe = recipe;
            if (recipe == null) return;
            foreach (var l in recipe.layers)
                if (l != null) _before.Add(l.id);
        }

        internal IReadOnlyList<Layer> added => _added;
        internal IReadOnlyList<Layer> remasked => _remasked;

        internal static RecipeEditReport Begin(TextureRecipe recipe) => new RecipeEditReport(recipe);

        // A layer whose mask a change set counts as re-masked even when it was set to what it already was.
        internal void NoteRemasked(Layer layer)
        {
            if (layer != null && !_finished) _named.Add(layer.id);
        }

        internal RecipeEditReport Finish(TextureRecipe recipe)
        {
            if (_finished) return this;
            _finished = true;
            // A different recipe (another texture, a loaded edit) has no before to compare with; its layers are not this edit's.
            if (recipe == null || recipe != _beginRecipe) return this;
            foreach (var l in recipe.layers.Where(l => l != null))
            {
                if (!_before.Contains(l.id)) _added.Add(l);
                else if (_named.Contains(l.id)) _remasked.Add(l);
            }
            return this;
        }
    }
}
