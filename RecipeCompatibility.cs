using System;
using System.Reflection;

namespace CraftingTweaks;

/// <summary>
/// Bridges ingredient rules that exist only in the full game release while
/// keeping the assembly safe to run against the demo. In particular,
/// RecipeItem.noMaxCondition is absent from the demo's Assembly-CSharp, so it
/// must be read through reflection instead of being referenced directly.
/// </summary>
internal static class RecipeCompatibility
{
    private static readonly FieldInfo NoMaxConditionField =
        typeof(RecipeItem).GetField("noMaxCondition",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    internal static bool RequiresDamagedItem(RecipeItem ingredient)
    {
        return ingredient != null &&
               NoMaxConditionField != null &&
               NoMaxConditionField.FieldType == typeof(bool) &&
               (bool)NoMaxConditionField.GetValue(ingredient);
    }

    internal static bool IsIgnored(RecipeItem ingredient, string itemId)
    {
        return ingredient != null &&
               !ingredient.isLiquid &&
               !string.IsNullOrEmpty(ingredient.ignoredId) &&
               string.Equals(ingredient.ignoredId, itemId, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool CanUseNonLiquid(RecipeItem ingredient, float condition,
        bool destroyAtZeroCondition)
    {
        if (ingredient == null || condition + 0.0001f < ingredient.minimumCondition)
        {
            return false;
        }

        if (destroyAtZeroCondition && condition <= 0f)
        {
            return false;
        }

        return !RequiresDamagedItem(ingredient) || condition < 0.991f;
    }

    internal static bool ItemDestroyAtZero(Item item)
    {
        return item?.Stats != null && item.Stats.destroyAtZeroCondition;
    }

    internal static bool ResultDestroyAtZero(string itemId)
    {
        return !string.IsNullOrEmpty(itemId) &&
               Item.GlobalItems != null &&
               Item.GlobalItems.TryGetValue(itemId, out ItemInfo info) &&
               info != null &&
               info.destroyAtZeroCondition;
    }
}
