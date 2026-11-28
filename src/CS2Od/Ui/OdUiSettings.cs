using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Input;
using Game.Modding;
using Game.Settings;

namespace CS2Od.Ui
{
    /// <summary>
    /// Options page of the OD panel (Options, Mods, CS2Od panel): the hotkey that opens or closes it, and a switch that forces the demo data.
    /// All TEXTS of the page (names, descriptions, group names, the key binding name) live in OdLocale.cs, keyed by the property names below.
    /// Pattern copied from the installed BetterTransitView / Anarchy mods (decompiled): ModSetting + SettingsUIKeyboardAction/Binding + GetAction.
    /// </summary>
    [FileLocation("CS2OdUi")]
    [SettingsUIGroupOrder(kKeyGroup, kDataGroup)]
    [SettingsUIShowGroupName(kKeyGroup, kDataGroup)]
    [SettingsUIKeyboardAction(kToggleAction, ActionType.Button, "DefaultTool", "Tool")]
    public sealed class OdUiSettings : ModSetting
    {
        public const string kSection = "Main";
        public const string kKeyGroup = "Hotkey";
        public const string kDataGroup = "Data";
        public const string kToggleAction = "CS2Od_Toggle";

        public static OdUiSettings Instance;

        /// <summary>The proxy action behind the hotkey (null when the settings could not be registered).</summary>
        public static ProxyAction ToggleAction;

        public OdUiSettings(IMod mod) : base(mod)
        {
            SetDefaults();
        }

        [SettingsUIKeyboardBinding(BindingKeyboard.O, kToggleAction, shift: true, ctrl: true)]
        [SettingsUISection(kSection, kKeyGroup)]
        public ProxyBinding ToggleBinding { get; set; }

        [SettingsUISection(kSection, kDataGroup)]
        public bool ForceDemoData { get; set; }

        public override void SetDefaults()
        {
            ForceDemoData = false;
        }
    }
}
