using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;

namespace MultiEnchant.Core;

internal static class MultiEnchantStore
{
    private static readonly ConditionalWeakTable<CardModel, List<EnchantmentModel>> ExtraSlots = new();

    private static readonly FieldInfo? EnchantmentChangedField =
        AccessTools.Field(typeof(CardModel), "EnchantmentChanged");

    private static readonly HashSet<Type> NonDuplicableTypes = new()
    {
        typeof(Imbued),
        typeof(Steady),
        typeof(RoyallyApproved),
        typeof(PerfectFit),
        typeof(Slither),
        typeof(SoulsPower)
    };

    public static IReadOnlyList<EnchantmentModel> GetExtraEnchantments(CardModel? card)
    {
        if (card == null)
        {
            return Array.Empty<EnchantmentModel>();
        }

        if (ExtraSlots.TryGetValue(card, out var list) && list.Count > 0)
        {
            return list;
        }

        return Array.Empty<EnchantmentModel>();
    }

    public static bool HasExtraEnchantments(CardModel? card)
    {
        return card != null && ExtraSlots.TryGetValue(card, out var list) && list.Count > 0;
    }

    public static IEnumerable<EnchantmentModel> GetAllEnchantments(CardModel? card)
    {
        if (card == null)
        {
            yield break;
        }

        if (card.Enchantment != null)
        {
            yield return card.Enchantment;
        }

        if (ExtraSlots.TryGetValue(card, out var list))
        {
            for (int i = 0; i < list.Count; i++)
            {
                yield return list[i];
            }
        }
    }

    public static bool HasEnchantment<T>(CardModel? card) where T : EnchantmentModel
    {
        if (card == null)
        {
            return false;
        }

        if (card.Enchantment is T)
        {
            return true;
        }

        if (ExtraSlots.TryGetValue(card, out var list))
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is T)
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static int CountEnchantments<T>(CardModel? card) where T : EnchantmentModel
    {
        int count = 0;
        foreach (var e in GetAllEnchantments(card))
        {
            if (e is T)
            {
                count++;
            }
        }
        return count;
    }

    public static EnchantmentModel? FindEnchantmentOfType(CardModel card, Type enchantmentType)
    {
        if (card.Enchantment != null && card.Enchantment.GetType() == enchantmentType)
        {
            return card.Enchantment;
        }

        if (ExtraSlots.TryGetValue(card, out var list))
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].GetType() == enchantmentType)
                {
                    return list[i];
                }
            }
        }

        return null;
    }

    public static bool ShouldStackAmount(EnchantmentModel enchantment)
    {
        return enchantment.IsStackable
            || enchantment.ShowAmount
            || enchantment is Goopy
            || enchantment is Sown;
    }

    public static bool CanAllowDuplicateType(EnchantmentModel enchantment)
    {
        if (ShouldStackAmount(enchantment))
        {
            return true;
        }

        return !NonDuplicableTypes.Contains(enchantment.GetType());
    }

    public static EnchantmentModel ApplyOrStack(
        CardModel card,
        EnchantmentModel enchantment,
        decimal amount,
        bool runModifyCard = true,
        bool notifyUi = true)
    {
        card.AssertMutable();
        enchantment.AssertMutable();

        if (card.Enchantment == null)
        {
            card.EnchantInternal(enchantment, amount);
            if (runModifyCard)
            {
                enchantment.ModifyCard();
            }
            return card.Enchantment!;
        }

        if (ShouldStackAmount(enchantment))
        {
            var existing = FindEnchantmentOfType(card, enchantment.GetType());
            if (existing != null)
            {
                existing.Amount += (int)amount;
                existing.RecalculateValues();
                card.DynamicVars.RecalculateForUpgradeOrEnchant();
                if (notifyUi)
                {
                    NotifyEnchantmentChanged(card);
                }
                return existing;
            }
        }

        return AddExtraEnchantment(card, enchantment, amount, runModifyCard, notifyUi);
    }

    public static EnchantmentModel AddExtraEnchantment(
        CardModel card,
        EnchantmentModel enchantment,
        decimal amount,
        bool runModifyCard = true,
        bool notifyUi = true)
    {
        card.AssertMutable();
        enchantment.AssertMutable();

        var list = ExtraSlots.GetOrCreateValue(card);
        enchantment.ApplyInternal(card, amount);
        list.Add(enchantment);

        if (runModifyCard)
        {
            enchantment.ModifyCard();
        }

        if (notifyUi)
        {
            NotifyEnchantmentChanged(card);
        }

        return enchantment;
    }

    public static void ClearExtraEnchantments(CardModel card)
    {
        if (!ExtraSlots.TryGetValue(card, out var list) || list.Count == 0)
        {
            return;
        }

        foreach (var extra in list.ToList())
        {
            if (extra.HasCard)
            {
                extra.ClearInternal();
            }
        }

        list.Clear();
    }

    public static void CloneExtraEnchantments(CardModel source, CardModel clone)
    {
        if (!ExtraSlots.TryGetValue(source, out var sourceList) || sourceList.Count == 0)
        {
            return;
        }

        var cloneList = ExtraSlots.GetOrCreateValue(clone);
        cloneList.Clear();

        foreach (var extra in sourceList)
        {
            var clonedExtra = (EnchantmentModel)extra.ClonePreservingMutability();
            if (clonedExtra.HasCard)
            {
                clonedExtra.ClearInternal();
            }
            clonedExtra.ApplyInternal(clone, clonedExtra.Amount);
            cloneList.Add(clonedExtra);
        }
    }

    public static void NotifyEnchantmentChanged(CardModel card)
    {
        if (EnchantmentChangedField?.GetValue(card) is Action handler)
        {
            handler.Invoke();
        }
    }
}
