using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;
using MultiEnchant.Core;

namespace MultiEnchant.Patches;

internal static class MultiEnchantMath
{
    public static decimal SumDamageAdditive(EnchantmentModel primary, decimal originalDamage, ValueProp props)
    {
        decimal total = primary.EnchantDamageAdditive(originalDamage, props);
        if (primary.HasCard)
        {
            var extras = MultiEnchantStore.GetExtraEnchantments(primary.Card);
            for (int i = 0; i < extras.Count; i++)
            {
                total += extras[i].EnchantDamageAdditive(originalDamage, props);
            }
        }
        return total;
    }

    public static decimal ProdDamageMultiplicative(EnchantmentModel primary, decimal originalDamage, ValueProp props)
    {
        decimal factor = primary.EnchantDamageMultiplicative(originalDamage, props);
        if (primary.HasCard)
        {
            var extras = MultiEnchantStore.GetExtraEnchantments(primary.Card);
            for (int i = 0; i < extras.Count; i++)
            {
                factor *= extras[i].EnchantDamageMultiplicative(originalDamage, props);
            }
        }
        return factor;
    }

    public static decimal SumBlockAdditive(EnchantmentModel primary, decimal originalBlock)
    {
        decimal total = primary.EnchantBlockAdditive(originalBlock);
        if (primary.HasCard)
        {
            var extras = MultiEnchantStore.GetExtraEnchantments(primary.Card);
            for (int i = 0; i < extras.Count; i++)
            {
                total += extras[i].EnchantBlockAdditive(originalBlock);
            }
        }
        return total;
    }

    public static decimal ProdBlockMultiplicative(EnchantmentModel primary, decimal originalBlock)
    {
        decimal factor = primary.EnchantBlockMultiplicative(originalBlock);
        if (primary.HasCard)
        {
            var extras = MultiEnchantStore.GetExtraEnchantments(primary.Card);
            for (int i = 0; i < extras.Count; i++)
            {
                factor *= extras[i].EnchantBlockMultiplicative(originalBlock);
            }
        }
        return factor;
    }

    public static bool AnyShouldStartAtBottomOfDrawPile(EnchantmentModel primary)
    {
        if (primary.ShouldStartAtBottomOfDrawPile)
        {
            return true;
        }
        if (primary.HasCard)
        {
            var extras = MultiEnchantStore.GetExtraEnchantments(primary.Card);
            for (int i = 0; i < extras.Count; i++)
            {
                if (extras[i].ShouldStartAtBottomOfDrawPile)
                {
                    return true;
                }
            }
        }
        return false;
    }

    public static async Task RunAllEnchantmentOnPlay(EnchantmentModel primary, PlayerChoiceContext choiceContext, CardPlay? cardPlay)
    {
        await primary.OnPlay(choiceContext, cardPlay);
        if (!primary.HasCard)
        {
            return;
        }

        CardModel card = primary.Card;
        if (card.Owner.Creature.IsDead)
        {
            return;
        }

        var extras = MultiEnchantStore.GetExtraEnchantments(card);
        if (extras.Count == 0)
        {
            return;
        }

        foreach (var extra in extras.ToList())
        {
            if (card.Owner.Creature.IsDead)
            {
                return;
            }
            await extra.OnPlay(choiceContext, cardPlay);
            if (card.Owner.Creature.IsDead)
            {
                return;
            }
            extra.InvokeExecutionFinished();
        }
    }
}

[HarmonyPatch(typeof(RunState), nameof(RunState.IterateHookListeners))]
internal static class RunStateHookListenersPatch
{
    [HarmonyPostfix]
    private static void Postfix(RunState __instance, ref IEnumerable<AbstractModel> __result)
    {
        __result = AppendExtraDeckListeners(__instance, __result);
    }

    private static IEnumerable<AbstractModel> AppendExtraDeckListeners(RunState runState, IEnumerable<AbstractModel> original)
    {
        foreach (var listener in original)
        {
            yield return listener;
        }

        foreach (var player in runState.Players)
        {
            if (!player.IsActiveForHooks)
            {
                continue;
            }

            foreach (var card in player.Deck.Cards)
            {
                var extras = MultiEnchantStore.GetExtraEnchantments(card);
                for (int i = 0; i < extras.Count; i++)
                {
                    yield return extras[i];
                }
            }
        }
    }
}

[HarmonyPatch(typeof(CombatState), nameof(CombatState.IterateHookListeners))]
internal static class CombatStateHookListenersPatch
{
    [HarmonyPostfix]
    private static void Postfix(CombatState __instance, ref IEnumerable<AbstractModel> __result)
    {
        __result = AppendExtraCombatListeners(__instance, __result);
    }

    private static IEnumerable<AbstractModel> AppendExtraCombatListeners(CombatState combatState, IEnumerable<AbstractModel> original)
    {
        var seen = new HashSet<EnchantmentModel>(ReferenceEqualityComparer.Instance);
        foreach (var listener in original)
        {
            yield return listener;
            if (listener is CardModel card)
            {
                var extras = MultiEnchantStore.GetExtraEnchantments(card);
                for (int i = 0; i < extras.Count; i++)
                {
                    var extra = extras[i];
                    if (extra.HasCard && !extra.Card.HasBeenRemovedFromState && seen.Add(extra))
                    {
                        yield return extra;
                    }
                }
            }
        }
    }
}

[HarmonyPatch(typeof(CardModel), nameof(CardModel.GetEnchantedReplayCount))]
internal static class CardReplayCountPatch
{
    [HarmonyPostfix]
    private static void Postfix(CardModel __instance, ref int __result)
    {
        var extras = MultiEnchantStore.GetExtraEnchantments(__instance);
        for (int i = 0; i < extras.Count; i++)
        {
            __result = extras[i].EnchantPlayCount(__result);
        }
    }
}

[HarmonyPatch(typeof(CardModel), nameof(CardModel.ShouldGlowGold), MethodType.Getter)]
internal static class CardGlowGoldPatch
{
    [HarmonyPostfix]
    private static void Postfix(CardModel __instance, ref bool __result)
    {
        if (__result)
        {
            return;
        }

        var extras = MultiEnchantStore.GetExtraEnchantments(__instance);
        for (int i = 0; i < extras.Count; i++)
        {
            if (extras[i].ShouldGlowGold)
            {
                __result = true;
                return;
            }
        }
    }
}

[HarmonyPatch(typeof(CardModel), nameof(CardModel.ShouldGlowRed), MethodType.Getter)]
internal static class CardGlowRedPatch
{
    [HarmonyPostfix]
    private static void Postfix(CardModel __instance, ref bool __result)
    {
        if (__result)
        {
            return;
        }

        var extras = MultiEnchantStore.GetExtraEnchantments(__instance);
        for (int i = 0; i < extras.Count; i++)
        {
            if (extras[i].ShouldGlowRed)
            {
                __result = true;
                return;
            }
        }
    }
}

[HarmonyPatch(typeof(CardModel), nameof(CardModel.HoverTips), MethodType.Getter)]
internal static class CardHoverTipsPatch
{
    [HarmonyPostfix]
    private static void Postfix(CardModel __instance, ref IEnumerable<IHoverTip> __result)
    {
        var extras = MultiEnchantStore.GetExtraEnchantments(__instance);
        if (extras.Count == 0)
        {
            return;
        }

        var list = __result.ToList();
        for (int i = 0; i < extras.Count; i++)
        {
            list.AddRange(extras[i].HoverTips);
        }
        __result = list.Distinct();
    }
}

[HarmonyPatch]
internal static class CardDescriptionExtraTextPatch
{
    [HarmonyTargetMethod]
    private static MethodBase TargetMethod()
    {
        var methods = AccessTools.GetDeclaredMethods(typeof(CardModel))
            .Where(m => m.Name == "GetDescriptionForPile" && m.GetParameters().Length == 3)
            .ToList();
        return methods.First();
    }

    [HarmonyPostfix]
    private static void Postfix(CardModel __instance, ref string __result)
    {
        var extras = MultiEnchantStore.GetExtraEnchantments(__instance);
        if (extras.Count == 0)
        {
            return;
        }

        var extraLines = new List<string>();
        for (int i = 0; i < extras.Count; i++)
        {
            LocString? extraText = extras[i].DynamicExtraCardText;
            if (extraText != null)
            {
                string? formatted = extraText.GetFormattedText();
                if (!string.IsNullOrEmpty(formatted))
                {
                    extraLines.Add("[purple]" + formatted + "[/purple]");
                }
            }
        }

        if (extraLines.Count == 0)
        {
            return;
        }

        string appended = string.Join('\n', extraLines);
        __result = string.IsNullOrEmpty(__result) ? appended : (__result + "\n" + appended);
    }
}

[HarmonyPatch]
internal static class CardOnPlayWrapperTranspiler
{
    private static readonly MethodInfo OriginalOnPlay =
        AccessTools.Method(typeof(EnchantmentModel), nameof(EnchantmentModel.OnPlay));

    private static readonly MethodInfo ReplacementOnPlay =
        AccessTools.Method(typeof(MultiEnchantMath), nameof(MultiEnchantMath.RunAllEnchantmentOnPlay));

    [HarmonyTargetMethod]
    private static MethodBase TargetMethod()
    {
        var outer = AccessTools.Method(typeof(CardModel), nameof(CardModel.OnPlayWrapper));
        return AccessTools.AsyncMoveNext(outer);
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        int replaced = 0;
        foreach (var code in instructions)
        {
            if ((code.opcode == OpCodes.Callvirt || code.opcode == OpCodes.Call) &&
                code.operand is MethodInfo mi &&
                mi == OriginalOnPlay)
            {
                var next = new CodeInstruction(OpCodes.Call, ReplacementOnPlay);
                next.labels.AddRange(code.labels);
                next.blocks.AddRange(code.blocks);
                yield return next;
                replaced++;
            }
            else
            {
                yield return code;
            }
        }

        if (replaced == 0)
        {
            Log.Warn($"[{ModEntry.ModId}] CardModel.OnPlayWrapper transpiler did not find EnchantmentModel.OnPlay call.");
        }
    }
}

[HarmonyPatch]
internal static class EnchantDamageBlockMathTranspiler
{
    private static readonly MethodInfo OrigDmgAdd = AccessTools.Method(typeof(EnchantmentModel), nameof(EnchantmentModel.EnchantDamageAdditive));
    private static readonly MethodInfo OrigDmgMul = AccessTools.Method(typeof(EnchantmentModel), nameof(EnchantmentModel.EnchantDamageMultiplicative));
    private static readonly MethodInfo OrigBlkAdd = AccessTools.Method(typeof(EnchantmentModel), nameof(EnchantmentModel.EnchantBlockAdditive));
    private static readonly MethodInfo OrigBlkMul = AccessTools.Method(typeof(EnchantmentModel), nameof(EnchantmentModel.EnchantBlockMultiplicative));

    private static readonly MethodInfo NewDmgAdd = AccessTools.Method(typeof(MultiEnchantMath), nameof(MultiEnchantMath.SumDamageAdditive));
    private static readonly MethodInfo NewDmgMul = AccessTools.Method(typeof(MultiEnchantMath), nameof(MultiEnchantMath.ProdDamageMultiplicative));
    private static readonly MethodInfo NewBlkAdd = AccessTools.Method(typeof(MultiEnchantMath), nameof(MultiEnchantMath.SumBlockAdditive));
    private static readonly MethodInfo NewBlkMul = AccessTools.Method(typeof(MultiEnchantMath), nameof(MultiEnchantMath.ProdBlockMultiplicative));

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(Hook), nameof(Hook.ModifyDamage));
        yield return AccessTools.Method(typeof(Hook), nameof(Hook.ModifyBlock));
        yield return AccessTools.Method(typeof(DamageVar), nameof(DamageVar.UpdateCardPreview));
        yield return AccessTools.Method(typeof(BlockVar), nameof(BlockVar.UpdateCardPreview));
        yield return AccessTools.Method(typeof(CalculatedDamageVar), nameof(CalculatedDamageVar.UpdateCardPreview));
        yield return AccessTools.Method(typeof(CalculatedBlockVar), nameof(CalculatedBlockVar.UpdateCardPreview));
        yield return AccessTools.Method(typeof(ExtraDamageVar), nameof(ExtraDamageVar.UpdateCardPreview));
        yield return AccessTools.Method(typeof(OstyDamageVar), nameof(OstyDamageVar.UpdateCardPreview));
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var code in instructions)
        {
            if ((code.opcode == OpCodes.Callvirt || code.opcode == OpCodes.Call) && code.operand is MethodInfo mi)
            {
                MethodInfo? replacement = null;
                if (mi == OrigDmgAdd) replacement = NewDmgAdd;
                else if (mi == OrigDmgMul) replacement = NewDmgMul;
                else if (mi == OrigBlkAdd) replacement = NewBlkAdd;
                else if (mi == OrigBlkMul) replacement = NewBlkMul;

                if (replacement != null)
                {
                    var next = new CodeInstruction(OpCodes.Call, replacement);
                    next.labels.AddRange(code.labels);
                    next.blocks.AddRange(code.blocks);
                    yield return next;
                    continue;
                }
            }
            yield return code;
        }
    }
}

[HarmonyPatch]
internal static class StartAtBottomOfDrawPileTranspiler
{
    private static readonly MethodInfo OrigGetter =
        AccessTools.PropertyGetter(typeof(EnchantmentModel), nameof(EnchantmentModel.ShouldStartAtBottomOfDrawPile));

    private static readonly MethodInfo Replacement =
        AccessTools.Method(typeof(MultiEnchantMath), nameof(MultiEnchantMath.AnyShouldStartAtBottomOfDrawPile));

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        var results = new List<MethodBase>();
        var nested = typeof(CombatManager).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public);
        foreach (var t in nested)
        {
            foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                try
                {
                    var instrs = PatchProcessor.GetOriginalInstructions(m);
                    if (instrs.Any(c => c.operand is MethodInfo mi && mi == OrigGetter))
                    {
                        results.Add(m);
                    }
                }
                catch
                {
                    // Skip methods that cannot be disassembled
                }
            }
        }
        return results;
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var code in instructions)
        {
            if ((code.opcode == OpCodes.Callvirt || code.opcode == OpCodes.Call) &&
                code.operand is MethodInfo mi &&
                mi == OrigGetter)
            {
                var next = new CodeInstruction(OpCodes.Call, Replacement);
                next.labels.AddRange(code.labels);
                next.blocks.AddRange(code.blocks);
                yield return next;
            }
            else
            {
                yield return code;
            }
        }
    }
}

[HarmonyPatch(typeof(StretchPower), "GainsBlock")]
internal static class StretchPowerGainsBlockPatch
{
    [HarmonyPostfix]
    private static void Postfix(CardModel card, ref bool __result)
    {
        if (__result)
        {
            return;
        }

        var extras = MultiEnchantStore.GetExtraEnchantments(card);
        for (int i = 0; i < extras.Count; i++)
        {
            if (extras[i].GainsBlock)
            {
                __result = true;
                return;
            }
        }
    }
}

internal static class RestSiteOptionAccess
{
    private static readonly PropertyInfo? OwnerProp = AccessTools.Property(typeof(RestSiteOption), "Owner");

    public static Player? GetOwner(RestSiteOption option) => OwnerProp?.GetValue(option) as Player;
}

[HarmonyPatch(typeof(CloneRestSiteOption), nameof(CloneRestSiteOption.IsEnabled), MethodType.Getter)]
internal static class CloneRestSiteIsEnabledPatch
{
    [HarmonyPostfix]
    private static void Postfix(CloneRestSiteOption __instance, ref bool __result)
    {
        if (__result)
        {
            return;
        }

        var owner = RestSiteOptionAccess.GetOwner(__instance);
        if (owner?.Deck?.Cards.Any(MultiEnchantStore.HasEnchantment<Clone>) == true)
        {
            __result = true;
        }
    }
}

[HarmonyPatch(typeof(CloneRestSiteOption), nameof(CloneRestSiteOption.OnSelect))]
internal static class CloneRestSiteOnSelectPatch
{
    [HarmonyPrefix]
    private static bool Prefix(CloneRestSiteOption __instance, ref Task<bool> __result)
    {
        var owner = RestSiteOptionAccess.GetOwner(__instance);
        if (owner == null)
        {
            return true;
        }

        bool anyMultiOrExtra = owner.Deck.Cards.Any(
            c => MultiEnchantStore.CountEnchantments<Clone>(c) > 1 ||
                 (c.Enchantment is not Clone && MultiEnchantStore.HasEnchantment<Clone>(c)));

        if (!anyMultiOrExtra)
        {
            return true;
        }

        __result = ExecuteCloneAsync(owner);
        return false;
    }

    private static async Task<bool> ExecuteCloneAsync(Player owner)
    {
        var cardsToClone = owner.Deck.Cards
            .Where(MultiEnchantStore.HasEnchantment<Clone>)
            .ToList();

        var results = new List<CardPileAddResult>();
        foreach (var card in cardsToClone)
        {
            int cloneCount = Math.Max(1, MultiEnchantStore.CountEnchantments<Clone>(card));
            for (int i = 0; i < cloneCount; i++)
            {
                CardModel cloned = owner.RunState.CloneCard(card);
                results.Add(await CardPileCmd.Add(cloned, PileType.Deck));
            }
        }

        CardCmd.PreviewCardPileAdd(results, 1.2f, CardPreviewStyle.MessyLayout);
        return true;
    }
}

[HarmonyPatch(typeof(Goopy), nameof(Goopy.AfterCardPlayed))]
internal static class GoopyAfterCardPlayedPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Goopy __instance, CardPlay cardPlay, ref Task __result)
    {
        if (!__instance.HasCard || cardPlay.Card != __instance.Card)
        {
            return true;
        }

        if (__instance.Card.Enchantment == __instance)
        {
            return true;
        }

        __instance.Amount++;
        CardModel? deckVersion = __instance.Card.DeckVersion;
        if (deckVersion != null)
        {
            var deckGoopy = MultiEnchantStore.FindEnchantmentOfType(deckVersion, typeof(Goopy));
            if (deckGoopy != null)
            {
                deckGoopy.Amount++;
            }
        }

        __result = Task.CompletedTask;
        return false;
    }
}
