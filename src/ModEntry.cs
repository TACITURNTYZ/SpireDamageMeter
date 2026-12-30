using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace SpireDamageMeter;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    public const string ModId = "SpireDamageMeter";
    private static bool _initialized;

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        try
        {
            var harmony = new Harmony($"com.spiredamagemeter.{ModId.ToLowerInvariant()}");
            harmony.PatchAll(typeof(ModEntry).Assembly);
            OverlayController.EnsureAttached();
            Log.Info("[SpireDamageMeter] Initialized v1.0.0 successfully.");
        }
        catch (Exception ex)
        {
            Log.Error($"[SpireDamageMeter] Failed to initialize: {ex}");
        }
    }
}
