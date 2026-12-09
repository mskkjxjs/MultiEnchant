using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace MultiEnchant;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    public const string ModId = "MultiEnchant";
    private const string HarmonyId = "sts2.mod.MultiEnchant";

    public static void Initialize()
    {
        try
        {
            var harmony = new Harmony(HarmonyId);
            harmony.PatchAll(typeof(ModEntry).Assembly);
            Log.Info($"[{ModId}] 初始化完成：已启用卡牌多重附魔与多图标显示。");
        }
        catch (Exception ex)
        {
            Log.Error($"[{ModId}] 初始化失败: {ex}");
        }
    }
}
