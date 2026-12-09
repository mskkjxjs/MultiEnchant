using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using MultiEnchant.Core;

namespace MultiEnchant.Patches;

internal static class MultiEnchantSerialization
{
    public const string ExtraEnchantmentsPropName = "MultiEnchant_Extras";

    public static string SerializeList(IReadOnlyList<EnchantmentModel> extras)
    {
        var typeInfo = JsonSerializationUtility.GetTypeInfo<SerializableEnchantment>();
        var sb = new StringBuilder();
        sb.Append('[');
        for (int i = 0; i < extras.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }
            var serialized = extras[i].ToSerializable();
            sb.Append(JsonSerializer.Serialize(serialized, typeInfo));
        }
        sb.Append(']');
        return sb.ToString();
    }

    public static List<SerializableEnchantment> DeserializeList(string json)
    {
        var result = new List<SerializableEnchantment>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }

        var typeInfo = JsonSerializationUtility.GetTypeInfo<SerializableEnchantment>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var element in doc.RootElement.EnumerateArray())
        {
            var item = JsonSerializer.Deserialize(element.GetRawText(), typeInfo);
            if (item != null)
            {
                result.Add(item);
            }
        }

        return result;
    }
}

[HarmonyPatch(typeof(ModelIdSerializationCache), nameof(ModelIdSerializationCache.Init))]
internal static class ModelIdSerializationCachePatch
{
    private static readonly FieldInfo? PropNameToNetIdField =
        AccessTools.Field(typeof(ModelIdSerializationCache), "_propertyNameToNetIdMap");

    private static readonly FieldInfo? NetIdToPropNameField =
        AccessTools.Field(typeof(ModelIdSerializationCache), "_netIdToPropertyNameMap");

    private static readonly PropertyInfo? PropertyIdBitSizeProp =
        AccessTools.Property(typeof(ModelIdSerializationCache), nameof(ModelIdSerializationCache.PropertyIdBitSize));

    public static bool IsKnownPropertyName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        return PropNameToNetIdField?.GetValue(null) is Dictionary<string, int> map && map.ContainsKey(name);
    }

    [HarmonyPostfix]
    private static void Postfix()
    {
        try
        {
            if (PropNameToNetIdField?.GetValue(null) is not Dictionary<string, int> toNetId ||
                NetIdToPropNameField?.GetValue(null) is not List<string> fromNetId)
            {
                return;
            }

            if (!toNetId.ContainsKey(MultiEnchantSerialization.ExtraEnchantmentsPropName))
            {
                int id = fromNetId.Count;
                toNetId[MultiEnchantSerialization.ExtraEnchantmentsPropName] = id;
                fromNetId.Add(MultiEnchantSerialization.ExtraEnchantmentsPropName);

                int bitSize = Mathf.CeilToInt(Math.Log2(fromNetId.Count));
                PropertyIdBitSizeProp?.SetValue(null, bitSize);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[{ModEntry.ModId}] 注册网络属性名失败（单人模式不受影响）: {ex.Message}");
        }
    }
}

[HarmonyPatch(typeof(CardModel), nameof(CardModel.ToSerializable))]
internal static class CardToSerializablePatch
{
    [HarmonyPostfix]
    private static void Postfix(CardModel __instance, ref SerializableCard __result)
    {
        var extras = MultiEnchantStore.GetExtraEnchantments(__instance);
        if (extras.Count == 0)
        {
            return;
        }

        try
        {
            string payload = MultiEnchantSerialization.SerializeList(extras);
            __result.Props ??= new SavedProperties();
            __result.Props.strings ??= new List<SavedProperties.SavedProperty<string>>();

            int idx = __result.Props.strings.FindIndex(
                p => string.Equals(p.name, MultiEnchantSerialization.ExtraEnchantmentsPropName, StringComparison.Ordinal));
            var entry = new SavedProperties.SavedProperty<string>(MultiEnchantSerialization.ExtraEnchantmentsPropName, payload);
            if (idx >= 0)
            {
                __result.Props.strings[idx] = entry;
            }
            else
            {
                __result.Props.strings.Add(entry);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"[{ModEntry.ModId}] 序列化额外附魔失败 ({__instance.Id}): {ex}");
        }
    }
}

[HarmonyPatch(typeof(CardModel), nameof(CardModel.FromSerializable))]
internal static class CardFromSerializablePatch
{
    [HarmonyPostfix]
    private static void Postfix(SerializableCard save, ref CardModel __result)
    {
        var strings = save.Props?.strings;
        if (strings == null || __result == null)
        {
            return;
        }

        string? payload = null;
        for (int i = 0; i < strings.Count; i++)
        {
            if (string.Equals(strings[i].name, MultiEnchantSerialization.ExtraEnchantmentsPropName, StringComparison.Ordinal))
            {
                payload = strings[i].value;
                break;
            }
        }

        if (string.IsNullOrEmpty(payload))
        {
            return;
        }

        try
        {
            var items = MultiEnchantSerialization.DeserializeList(payload);
            foreach (var se in items)
            {
                var ench = EnchantmentModel.FromSerializable(se);
                if (__result.Enchantment == null)
                {
                    __result.EnchantInternal(ench, se.Amount);
                    ench.ModifyCard();
                }
                else
                {
                    MultiEnchantStore.AddExtraEnchantment(__result, ench, se.Amount, runModifyCard: true, notifyUi: false);
                }
            }

            if (items.Count > 0)
            {
                __result.FinalizeUpgradeInternal();
            }
        }
        catch (Exception ex)
        {
            Log.Error($"[{ModEntry.ModId}] 反序列化额外附魔失败 ({__result.Id}): {ex}");
        }
    }
}

[HarmonyPatch(typeof(SavedProperties), nameof(SavedProperties.Serialize))]
internal static class SavedPropertiesPacketSerializeGuardPatch
{
    [HarmonyPrefix]
    private static void Prefix(SavedProperties __instance)
    {
        PruneUnknown(ref __instance.ints);
        PruneUnknown(ref __instance.intArrays);
        PruneUnknown(ref __instance.bools);
        PruneUnknown(ref __instance.modelIds);
        PruneUnknown(ref __instance.cards);
        PruneUnknown(ref __instance.cardArrays);
        PruneUnknown(ref __instance.strings);
    }

    private static void PruneUnknown<T>(ref List<SavedProperties.SavedProperty<T>>? list)
    {
        if (list == null || list.Count == 0)
        {
            return;
        }

        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (!ModelIdSerializationCachePatch.IsKnownPropertyName(list[i].name))
            {
                list.RemoveAt(i);
            }
        }

        if (list.Count == 0)
        {
            list = null;
        }
    }
}
