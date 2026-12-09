using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs.History;
using MultiEnchant.Core;

namespace MultiEnchant.Patches;

[HarmonyPatch(typeof(EnchantmentModel), nameof(EnchantmentModel.CanEnchant))]
internal static class EnchantmentCanEnchantPatch
{
    [HarmonyPrefix]
    private static bool Prefix(EnchantmentModel __instance, CardModel card, ref bool __result)
    {
        CardType type = card.Type;
        if ((uint)(type - 4) <= 2u)
        {
            __result = false;
            return false;
        }

        if (!__instance.CanEnchantCardType(card.Type))
        {
            __result = false;
            return false;
        }

        CardPile? pile = card.Pile;
        if (pile != null && pile.Type == PileType.Deck && card.Keywords.Contains(CardKeyword.Unplayable))
        {
            __result = false;
            return false;
        }

        var existingSameType = MultiEnchantStore.FindEnchantmentOfType(card, __instance.GetType());
        if (existingSameType != null && !MultiEnchantStore.CanAllowDuplicateType(__instance))
        {
            __result = false;
            return false;
        }

        __result = true;
        return false;
    }
}

[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Enchant), new[] { typeof(EnchantmentModel), typeof(CardModel), typeof(decimal) })]
internal static class CardCmdEnchantPatch
{
    [HarmonyPrefix]
    private static bool Prefix(EnchantmentModel enchantment, CardModel card, decimal amount, ref EnchantmentModel? __result)
    {
        if (card.Enchantment == null)
        {
            return true;
        }

        enchantment.AssertMutable();
        if (!enchantment.CanEnchant(card))
        {
            throw new InvalidOperationException($"Cannot enchant {card.Id} with {enchantment.Id}.");
        }

        EnchantmentModel applied = MultiEnchantStore.ApplyOrStack(card, enchantment, amount, runModifyCard: true, notifyUi: true);
        card.FinalizeUpgradeInternal();

        CardPile? pile = card.Pile;
        if (pile != null && pile.Type == PileType.Deck)
        {
            card.Owner?.RunState?.CurrentMapPointHistoryEntry?
                .GetEntry(card.Owner.NetId)
                .CardsEnchanted
                .Add(new CardEnchantmentHistoryEntry(card, enchantment.Id));
        }

        __result = applied;
        return false;
    }
}

[HarmonyPatch(typeof(CardModel), nameof(CardModel.ClearEnchantmentInternal))]
internal static class CardClearEnchantmentPatch
{
    [HarmonyPostfix]
    private static void Postfix(CardModel __instance)
    {
        MultiEnchantStore.ClearExtraEnchantments(__instance);
    }
}

[HarmonyPatch(typeof(CardModel), nameof(CardModel.DowngradeInternal))]
internal static class CardDowngradePatch
{
    [HarmonyPostfix]
    private static void Postfix(CardModel __instance)
    {
        foreach (var extra in MultiEnchantStore.GetExtraEnchantments(__instance))
        {
            extra.ModifyCard();
        }
    }
}

[HarmonyPatch(typeof(AbstractModel), nameof(AbstractModel.MutableClone))]
internal static class CardMutableClonePatch
{
    [HarmonyPostfix]
    private static void Postfix(AbstractModel __instance, AbstractModel __result)
    {
        if (__instance is CardModel source && __result is CardModel clone)
        {
            MultiEnchantStore.CloneExtraEnchantments(source, clone);
        }
    }
}
