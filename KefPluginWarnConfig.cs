namespace Kef.PluginRuntime;

internal static class KefPluginWarn
{
    public const string PluginGuid = CraftingTweaks.CraftingTweaksPlugin.PluginGuid + ".dependencywarning";
    public const string PluginName = "Crafting Tweaks Dependency Warning";
    public const string PluginVersion = CraftingTweaks.CraftingTweaksPlugin.PluginVersion;
    public const string LogName = CraftingTweaks.CraftingTweaksPlugin.PluginName;
    public const string MissingRuntimeMessage =
        "Crafting Tweaks is disabled: missing KefPluginRuntime.dll. Install Kef Plugin Runtime or run the Crafting Tweaks build-and-install.bat.";
}
