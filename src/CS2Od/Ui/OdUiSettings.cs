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

    /// <summary>English texts of the options page.</summary>
    public sealed class OdUiLocaleEn : IDictionarySource
    {
        private readonly OdUiSettings _s;

        public OdUiLocaleEn(OdUiSettings s)
        {
            _s = s;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { _s.GetSettingsLocaleID(), "CS2Od panel" },
                { _s.GetOptionTabLocaleID(OdUiSettings.kSection), "Main" },
                { _s.GetOptionGroupLocaleID(OdUiSettings.kKeyGroup), "Hotkey" },
                { _s.GetOptionGroupLocaleID(OdUiSettings.kDataGroup), "Data" },
                { _s.GetOptionLabelLocaleID(nameof(OdUiSettings.ToggleBinding)), "Open the OD panel" },
                { _s.GetOptionDescLocaleID(nameof(OdUiSettings.ToggleBinding)), "Opens or closes the origin-destination panel (also the OD button at the top left)." },
                { _s.GetOptionLabelLocaleID(nameof(OdUiSettings.ForceDemoData)), "Always show demo data" },
                { _s.GetOptionDescLocaleID(nameof(OdUiSettings.ForceDemoData)), "Show a built-in demo city instead of the recorded trips (the panel says so in a badge)." },
                { _s.GetBindingKeyLocaleID(OdUiSettings.kToggleAction), "Open the OD panel" },
            };
        }

        public void Unload()
        {
        }
    }
}
