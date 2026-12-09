using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Enchantments;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MultiEnchant.Core;

namespace MultiEnchant.Patches;

internal sealed class ExtraEnchantTabState
{
    public readonly List<TabEntry> Tabs = new();
    public readonly List<(EnchantmentModel Enchantment, Action Handler)> Subscriptions = new();

    public sealed class TabEntry
    {
        public required Control Root;
        public required TextureRect Icon;
        public required Label Label;
        public ShaderMaterial? Shader;
    }
}

internal static class CardUiHelper
{
    private static readonly ConditionalWeakTable<NCard, ExtraEnchantTabState> States = new();

    private static readonly FieldInfo? EnchantmentTabField = AccessTools.Field(typeof(NCard), "_enchantmentTab");
    private static readonly FieldInfo? PreviewTargetField = AccessTools.Field(typeof(NCard), "_previewTarget");
    private static readonly FieldInfo? ForceUnpoweredPreviewField = AccessTools.Field(typeof(NCard), "_forceUnpoweredPreview");

    private static readonly StringName ParamH = new("h");
    private static readonly StringName ParamS = new("s");
    private static readonly StringName ParamV = new("v");

    private const float NormalVerticalStep = 50f;
    private const float MaxVerticalSpan = 260f;

    public static void UpdateExtraDynamicVars(NCard cardNode, CardPreviewMode previewMode)
    {
        CardModel? model = cardNode.Model;
        if (model == null)
        {
            return;
        }

        var extras = MultiEnchantStore.GetExtraEnchantments(model);
        if (extras.Count == 0)
        {
            return;
        }

        bool forceUnpowered = ForceUnpoweredPreviewField?.GetValue(cardNode) is bool b && b;
        Creature? target = (PreviewTargetField?.GetValue(cardNode) as Creature) ?? model.CurrentTarget;

        for (int i = 0; i < extras.Count; i++)
        {
            var extra = extras[i];
            extra.DynamicVars.ClearPreview();
            if (!forceUnpowered)
            {
                model.UpdateDynamicVarPreview(previewMode, target, extra.DynamicVars);
            }
        }
    }

    public static void SubscribeExtraEnchantments(NCard cardNode, CardModel? model)
    {
        UnsubscribeExtraEnchantments(cardNode);

        if (model == null || !GodotObject.IsInstanceValid(cardNode) || !cardNode.IsInsideTree())
        {
            return;
        }

        var extras = MultiEnchantStore.GetExtraEnchantments(model);
        if (extras.Count == 0)
        {
            return;
        }

        var state = States.GetOrCreateValue(cardNode);
        for (int i = 0; i < extras.Count; i++)
        {
            EnchantmentModel ench = extras[i];
            int tabIndex = i;
            Action handler = () =>
            {
                if (!GodotObject.IsInstanceValid(cardNode))
                {
                    return;
                }
                if (tabIndex < state.Tabs.Count && GodotObject.IsInstanceValid(state.Tabs[tabIndex].Root))
                {
                    ApplyStatusVisual(state.Tabs[tabIndex], ench.Status);
                }
            };
            ench.StatusChanged += handler;
            state.Subscriptions.Add((ench, handler));
        }
    }

    public static void UnsubscribeExtraEnchantments(NCard cardNode)
    {
        if (!States.TryGetValue(cardNode, out var state))
        {
            return;
        }

        for (int i = 0; i < state.Subscriptions.Count; i++)
        {
            var (ench, handler) = state.Subscriptions[i];
            ench.StatusChanged -= handler;
        }
        state.Subscriptions.Clear();
    }

    public static void HideExtraTabs(NCard cardNode)
    {
        if (!States.TryGetValue(cardNode, out var state))
        {
            return;
        }

        for (int i = 0; i < state.Tabs.Count; i++)
        {
            if (GodotObject.IsInstanceValid(state.Tabs[i].Root))
            {
                state.Tabs[i].Root.Visible = false;
            }
        }
    }

    public static void RefreshExtraTabs(NCard cardNode)
    {
        if (!GodotObject.IsInstanceValid(cardNode) || !cardNode.IsNodeReady())
        {
            return;
        }

        CardModel? model = cardNode.Model;
        if (model == null)
        {
            HideExtraTabs(cardNode);
            return;
        }

        var extras = MultiEnchantStore.GetExtraEnchantments(model);
        if (extras.Count == 0)
        {
            HideExtraTabs(cardNode);
            return;
        }

        if (EnchantmentTabField?.GetValue(cardNode) is not Control primaryTab ||
            !GodotObject.IsInstanceValid(primaryTab) ||
            !primaryTab.Visible)
        {
            HideExtraTabs(cardNode);
            return;
        }

        Node? parent = primaryTab.GetParent();
        if (parent == null || !GodotObject.IsInstanceValid(parent))
        {
            return;
        }

        var state = States.GetOrCreateValue(cardNode);
        PruneInvalidTabs(state);

        while (state.Tabs.Count < extras.Count)
        {
            var created = CreateTabClone(primaryTab, parent, state.Tabs.Count);
            if (created == null)
            {
                break;
            }
            state.Tabs.Add(created);
        }

        Vector2 basePos = primaryTab.Position;
        float step = extras.Count <= 5
            ? NormalVerticalStep
            : MathF.Min(NormalVerticalStep, MaxVerticalSpan / extras.Count);

        for (int i = 0; i < state.Tabs.Count; i++)
        {
            var tab = state.Tabs[i];
            if (i < extras.Count)
            {
                var ench = extras[i];
                tab.Root.Visible = true;
                tab.Root.Position = basePos + new Vector2(0f, step * (i + 1));
                tab.Root.Scale = primaryTab.Scale;
                tab.Root.Rotation = primaryTab.Rotation;
                tab.Root.ZIndex = primaryTab.ZIndex;
                tab.Icon.Texture = ench.Icon;
                string amountText = ench.DisplayAmount.ToString();
                if (tab.Label is MegaLabel megaLabel)
                {
                    megaLabel.SetTextAutoSize(amountText);
                }
                else
                {
                    tab.Label.Text = amountText;
                }
                tab.Label.Visible = ench.ShowAmount;
                ApplyStatusVisual(tab, ench.Status);
            }
            else
            {
                tab.Root.Visible = false;
            }
        }
    }

    private static void PruneInvalidTabs(ExtraEnchantTabState state)
    {
        for (int i = state.Tabs.Count - 1; i >= 0; i--)
        {
            if (!GodotObject.IsInstanceValid(state.Tabs[i].Root) ||
                !GodotObject.IsInstanceValid(state.Tabs[i].Icon) ||
                !GodotObject.IsInstanceValid(state.Tabs[i].Label))
            {
                state.Tabs.RemoveAt(i);
            }
        }
    }

    private static ExtraEnchantTabState.TabEntry? CreateTabClone(Control primaryTab, Node parent, int index)
    {
        try
        {
            if (primaryTab.Duplicate((int)Node.DuplicateFlags.Scripts) is not Control clone)
            {
                Log.Warn($"[{ModEntry.ModId}] Duplicate primary enchantment tab returned non-Control.");
                return null;
            }

            clone.Name = $"MultiEnchantTab_{index}";
            clone.UniqueNameInOwner = false;
            clone.MouseFilter = Control.MouseFilterEnum.Ignore;
            clone.Visible = false;

            ShaderMaterial? shader = null;
            if (primaryTab.Material is ShaderMaterial origShader &&
                origShader.Duplicate() is ShaderMaterial dupShader)
            {
                clone.Material = dupShader;
                shader = dupShader;
            }

            var icon = clone.GetNodeOrNull<TextureRect>("Icon");
            var label = clone.GetNodeOrNull<Label>("Label");
            if (icon == null || label == null)
            {
                Log.Warn($"[{ModEntry.ModId}] Cloned enchantment tab missing child nodes (icon={icon != null}, label={label != null}).");
                clone.QueueFree();
                return null;
            }

            icon.MouseFilter = Control.MouseFilterEnum.Ignore;
            label.MouseFilter = Control.MouseFilterEnum.Ignore;

            parent.AddChild(clone);
            int primaryIdx = primaryTab.GetIndex();
            parent.MoveChild(clone, Math.Min(primaryIdx + 1 + index, parent.GetChildCount() - 1));

            return new ExtraEnchantTabState.TabEntry
            {
                Root = clone,
                Icon = icon,
                Label = label,
                Shader = shader
            };
        }
        catch (Exception ex)
        {
            Log.Error($"[{ModEntry.ModId}] 创建额外附魔图标节点失败: {ex}");
            return null;
        }
    }

    private static void ApplyStatusVisual(ExtraEnchantTabState.TabEntry tab, EnchantmentStatus status)
    {
        if (status == EnchantmentStatus.Disabled)
        {
            tab.Root.Modulate = new Color(1f, 1f, 1f, 0.9f);
            if (tab.Shader != null)
            {
                tab.Shader.SetShaderParameter(ParamH, 0.25);
                tab.Shader.SetShaderParameter(ParamS, 0.1);
                tab.Shader.SetShaderParameter(ParamV, 0.6);
            }
            tab.Icon.UseParentMaterial = true;
            tab.Label.SelfModulate = StsColors.gray;
        }
        else
        {
            tab.Root.Modulate = Colors.White;
            if (tab.Shader != null)
            {
                tab.Shader.SetShaderParameter(ParamH, 0.25);
                tab.Shader.SetShaderParameter(ParamS, 0.4);
                tab.Shader.SetShaderParameter(ParamV, 0.6);
            }
            tab.Icon.UseParentMaterial = false;
            tab.Label.SelfModulate = Colors.White;
        }
    }
}

[HarmonyPatch(typeof(NCard), nameof(NCard.UpdateVisuals))]
internal static class NCardUpdateVisualsPatch
{
    [HarmonyPrefix]
    private static void Prefix(NCard __instance, CardPreviewMode previewMode)
    {
        if (__instance.IsNodeReady() && __instance.Model != null)
        {
            CardUiHelper.UpdateExtraDynamicVars(__instance, previewMode);
        }
    }
}

[HarmonyPatch(typeof(NCard), "UpdateEnchantmentVisuals")]
internal static class NCardUpdateEnchantmentVisualsPatch
{
    [HarmonyPostfix]
    private static void Postfix(NCard __instance)
    {
        CardUiHelper.RefreshExtraTabs(__instance);
    }
}

[HarmonyPatch(typeof(NCard), "OnEnchantmentChanged")]
internal static class NCardOnEnchantmentChangedPatch
{
    [HarmonyPostfix]
    private static void Postfix(NCard __instance)
    {
        CardUiHelper.SubscribeExtraEnchantments(__instance, __instance.Model);
        CardUiHelper.RefreshExtraTabs(__instance);
    }
}

[HarmonyPatch(typeof(NCard), "SubscribeToModel")]
internal static class NCardSubscribeToModelPatch
{
    [HarmonyPostfix]
    private static void Postfix(NCard __instance, CardModel? model)
    {
        CardUiHelper.SubscribeExtraEnchantments(__instance, model);
    }
}

[HarmonyPatch(typeof(NCard), "UnsubscribeFromModel")]
internal static class NCardUnsubscribeFromModelPatch
{
    [HarmonyPostfix]
    private static void Postfix(NCard __instance)
    {
        CardUiHelper.UnsubscribeExtraEnchantments(__instance);
    }
}

[HarmonyPatch(typeof(NCard), nameof(NCard.OnReturnedFromPool))]
internal static class NCardOnReturnedFromPoolPatch
{
    [HarmonyPostfix]
    private static void Postfix(NCard __instance)
    {
        CardUiHelper.UnsubscribeExtraEnchantments(__instance);
        CardUiHelper.HideExtraTabs(__instance);
    }
}

[HarmonyPatch(typeof(NCard), nameof(NCard.OnFreedToPool))]
internal static class NCardOnFreedToPoolPatch
{
    [HarmonyPostfix]
    private static void Postfix(NCard __instance)
    {
        CardUiHelper.UnsubscribeExtraEnchantments(__instance);
        CardUiHelper.HideExtraTabs(__instance);
    }
}

[HarmonyPatch(typeof(NEnchantPreview), nameof(NEnchantPreview.Init))]
internal static class NEnchantPreviewInitPatch
{
    private static readonly FieldInfo? BeforeField = AccessTools.Field(typeof(NEnchantPreview), "_before");
    private static readonly FieldInfo? AfterField = AccessTools.Field(typeof(NEnchantPreview), "_after");
    private static readonly MethodInfo? RemoveExistingCardsMethod = AccessTools.Method(typeof(NEnchantPreview), "RemoveExistingCards");

    [HarmonyPrefix]
    private static bool Prefix(NEnchantPreview __instance, CardModel card, EnchantmentModel canonicalEnchantment, int amount)
    {
        if (card.Enchantment == null)
        {
            return true;
        }

        if (BeforeField?.GetValue(__instance) is not Control before ||
            AfterField?.GetValue(__instance) is not Control after)
        {
            return true;
        }

        canonicalEnchantment.AssertCanonical();
        RemoveExistingCardsMethod?.Invoke(__instance, null);

        var beforeCard = NCard.Create(card);
        if (beforeCard != null)
        {
            var beforeHolder = NPreviewCardHolder.Create(beforeCard, showHoverTips: true, scaleOnHover: false);
            if (beforeHolder != null)
            {
                before.AddChildSafely(beforeHolder);
                beforeHolder.CardNode?.UpdateVisuals(card.Pile?.Type ?? PileType.None, CardPreviewMode.Normal);
            }
        }

        CardModel? previewCard = card.CardScope?.CloneCard(card);
        if (previewCard == null)
        {
            return false;
        }
        EnchantmentModel mutableEnchantment = canonicalEnchantment.ToMutable();
        previewCard.IsEnchantmentPreview = true;
        MultiEnchantStore.ApplyOrStack(previewCard, mutableEnchantment, amount, runModifyCard: true, notifyUi: false);

        var afterCard = NCard.Create(previewCard);
        if (afterCard != null)
        {
            var afterHolder = NPreviewCardHolder.Create(afterCard, showHoverTips: true, scaleOnHover: false);
            if (afterHolder != null)
            {
                after.AddChildSafely(afterHolder);
                afterHolder.CardNode?.UpdateVisuals(PileType.None, CardPreviewMode.Normal);
            }
        }

        return false;
    }
}
