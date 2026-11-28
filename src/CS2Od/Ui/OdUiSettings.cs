using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal;
using Colossal.IO.AssetDatabase;
using Colossal.Json;
using Game.Input;
using Game.Modding;
using Game.Settings;

namespace CS2Od.Ui
{
    /// <summary>Drape style of the 3D arcs as a dropdown: "lifted" (curves at terrain height plus an offset) or "projected" (the game's projected decal style).</summary>
    public enum OdDrapeStyle
    {
        Lifted,
        Projected,
    }

    /// <summary>
    /// The options page (Options, Mods, OD Analyzer), see docs/OPTIONS.md. Built on the game's own settings API exactly like the installed mods do (verified in decompiled Anarchy, Find It,
    /// Network Tools and the game's Game.Modding.ModSetting / Game.UI.Menu.AutomaticSettings): ModSetting + [SettingsUI...] attributes, one widget per public property.
    ///
    /// ONE SOURCE OF TRUTH: every value on this page is a property that reads and writes through OdSettingsHub (od_settings.json, shared with the panel's Recorder tab and the
    /// recorder). They are marked [Exclude] so the game's own settings store (ModsSettings/..., FileLocation below) never keeps a second, stale copy: that store holds only the hotkey
    /// binding, which the game's input system owns (ProxyBinding). Pattern for hotkeys copied from the installed BetterTransitView / Anarchy mods.
    /// </summary>
    [FileLocation("ModsSettings/CS2Od/CS2Od")]
    [SettingsUIGroupOrder(kRecorderGroup, kClassGroup, kOverlayGroup, kKeyGroup, kDataGroup, kAdvancedGroup)]
    [SettingsUIShowGroupName(kRecorderGroup, kClassGroup, kOverlayGroup, kKeyGroup, kDataGroup, kAdvancedGroup)]
    [SettingsUIKeyboardAction(kToggleAction, ActionType.Button, "DefaultTool", "Tool")]
    public sealed class OdUiSettings : ModSetting
    {
        public const string kSection = "Main";
        public const string kRecorderGroup = "Recorder";
        public const string kClassGroup = "Classes";
        public const string kOverlayGroup = "Overlays";
        public const string kKeyGroup = "Hotkey";
        public const string kDataGroup = "Data";
        public const string kAdvancedGroup = "Advanced";
        public const string kToggleAction = "CS2Od_Toggle";

        public static OdUiSettings Instance;

        /// <summary>The proxy action behind the hotkey (null when the settings could not be registered).</summary>
        public static ProxyAction ToggleAction;

        /// <summary>Raised on the main thread after the options page changed something the panel mirrors (the UI systems re-read the first-run notice and the status).</summary>
        public static event Action Changed;

        public OdUiSettings(IMod mod) : base(mod)
        {
        }

        // The values live in od_settings.json (OdSettingsHub), not in this object, so there is nothing to reset here; the hotkey has its own reset button.
        public override void SetDefaults()
        {
        }

        private static void Notify()
        {
            try { Changed?.Invoke(); } catch (Exception ex) { Mod.log.Warn("CS2Od options: change handler failed: " + ex.Message); }
        }

        private static void Edit(Action<OdSettings> change)
        {
            string err = OdSettingsHub.UpdateRecorder(change);
            if (err != null)
                Mod.log.Warn("CS2Od options: recorder setting not applied: " + err);
            Notify();
        }

        private static bool GroupOn(string id)
        {
            OdClassGroup g = OdClassGroup.Find(id);
            return g != null && g.IsOn(OdSettingsHub.Recorder);
        }

        private static void SetGroup(string id, bool on)
        {
            OdClassGroup g = OdClassGroup.Find(id);
            if (g != null)
                Edit(s => g.Set(s, on));   // refused (nothing changes) when it would leave no class recorded
        }

        private static void EditOverlay(Action<OdOverlayDefaults> change)
        {
            string err = OdSettingsHub.UpdateOverlay(change);
            if (err != null)
                Mod.log.Warn("CS2Od options: overlay default not saved: " + err);
            try
            {
                // a changed default also applies to the running arcs (their own sliders in the World tab are the same values)
                World.OdWorldDefaults.ApplyToRunning();
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od options: overlay defaults not applied to the running arcs: " + ex.Message);
            }
            Notify();
        }

        // ---------------------------------------------------------------------------------------------- recorder

        [Exclude]
        [SettingsUISection(kSection, kRecorderGroup)]
        public bool RecorderEnabled
        {
            get => OdSettingsHub.Recorder.Enabled;
            set => Edit(s => s.Enabled = value);
        }

        [Exclude]
        [SettingsUISection(kSection, kRecorderGroup)]
        [SettingsUISlider(min = OdConst.MinIntervalMin, max = OdConst.MaxIntervalMin, step = 5, unit = "integer")]
        public int IntervalMinutes
        {
            get => OdSettingsHub.Recorder.IntervalMin;
            set => Edit(s => s.IntervalMin = value);
        }

        [Exclude]
        [SettingsUISection(kSection, kRecorderGroup)]
        [SettingsUISlider(min = (float)OdConst.MinBudgetMs, max = (float)OdConst.MaxBudgetMs, step = 0.1f, unit = "floatSingleFraction")]
        public float BudgetMs
        {
            get => (float)OdSettingsHub.Recorder.BudgetMs;
            set => Edit(s => s.BudgetMs = Math.Round(value, 1));
        }

        [Exclude]
        [SettingsUISection(kSection, kRecorderGroup)]
        [SettingsUISlider(min = 1, max = OdConst.MaxKeepDays, step = 1, unit = "integer")]
        public int DaysKept
        {
            get => OdSettingsHub.Recorder.KeepDays;
            set => Edit(s => s.KeepDays = value);
        }

        // ---------------------------------------------------------------------------------------------- recorded classes (OdClassGroup: every class is in exactly one group)

        [Exclude] [SettingsUISection(kSection, kClassGroup)]
        public bool RecordPedestrians { get => GroupOn("pedestrian"); set => SetGroup("pedestrian", value); }

        [Exclude] [SettingsUISection(kSection, kClassGroup)]
        public bool RecordCars { get => GroupOn("car"); set => SetGroup("car", value); }

        [Exclude] [SettingsUISection(kSection, kClassGroup)]
        public bool RecordTaxis { get => GroupOn("taxi"); set => SetGroup("taxi", value); }

        [Exclude] [SettingsUISection(kSection, kClassGroup)]
        public bool RecordBuses { get => GroupOn("bus"); set => SetGroup("bus", value); }

        [Exclude] [SettingsUISection(kSection, kClassGroup)]
        public bool RecordTrucks { get => GroupOn("truck"); set => SetGroup("truck", value); }

        [Exclude] [SettingsUISection(kSection, kClassGroup)]
        public bool RecordRail { get => GroupOn("rail"); set => SetGroup("rail", value); }

        [Exclude] [SettingsUISection(kSection, kClassGroup)]
        public bool RecordWaterAir { get => GroupOn("water_air"); set => SetGroup("water_air", value); }

        [Exclude] [SettingsUISection(kSection, kClassGroup)]
        public bool RecordOther { get => GroupOn("other"); set => SetGroup("other", value); }

        // ---------------------------------------------------------------------------------------------- overlay defaults (the overlays themselves are OFF at every start)

        [Exclude]
        [SettingsUISection(kSection, kOverlayGroup)]
        [SettingsUISlider(min = OdOverlayDefaults.MinArcWidthPct, max = OdOverlayDefaults.MaxArcWidthPct, step = 5, unit = "integer")]
        public int ArcWidthPercent
        {
            get => OdSettingsHub.User.Overlay.ArcWidthPct;
            set => EditOverlay(o => o.ArcWidthPct = value);
        }

        [Exclude]
        [SettingsUISection(kSection, kOverlayGroup)]
        [SettingsUISlider(min = OdOverlayDefaults.MinArcOpacityPct, max = OdOverlayDefaults.MaxArcOpacityPct, step = 5, unit = "integer")]
        public int ArcOpacityPercent
        {
            get => OdSettingsHub.User.Overlay.ArcOpacityPct;
            set => EditOverlay(o => o.ArcOpacityPct = value);
        }

        [Exclude]
        [SettingsUISection(kSection, kOverlayGroup)]
        public bool ArcRings
        {
            get => OdSettingsHub.User.Overlay.Rings;
            set => EditOverlay(o => o.Rings = value);
        }

        [Exclude]
        [SettingsUISection(kSection, kOverlayGroup)]
        public OdDrapeStyle ArcDrape
        {
            get => string.Equals(OdSettingsHub.User.Overlay.Drape, OdOverlayDefaults.DrapeProjected, StringComparison.OrdinalIgnoreCase) ? OdDrapeStyle.Projected : OdDrapeStyle.Lifted;
            set => EditOverlay(o => o.Drape = value == OdDrapeStyle.Projected ? OdOverlayDefaults.DrapeProjected : OdOverlayDefaults.DrapeLifted);
        }

        // ---------------------------------------------------------------------------------------------- hotkey (rebindable in the game's own binding UI; saved by the game)

        [SettingsUIKeyboardBinding(BindingKeyboard.O, kToggleAction, shift: true, ctrl: true)]
        [SettingsUISection(kSection, kKeyGroup)]
        public ProxyBinding ToggleBinding { get; set; }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeyGroup)]
        public bool ResetHotkey
        {
            set => ResetKeyBindings();
        }

        // ---------------------------------------------------------------------------------------------- data

        [SettingsUIButton]
        [SettingsUIConfirmation]
        [SettingsUISection(kSection, kDataGroup)]
        public bool ClearAllData
        {
            set
            {
                int n = OdSettingsHub.ClearAllData(out string err);
                Mod.log.Info("CS2Od options: recorded data cleared (" + n + " day files deleted" + (err != null ? "; " + err : "") + ")");
                Notify();
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kDataGroup)]
        public bool OpenDataFolder
        {
            set => OpenFolder(OdSettingsHub.Root ?? OdHost.DataRoot);
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kDataGroup)]
        public bool ShowNoticeAgain
        {
            set
            {
                OdSettingsHub.ShowNoticeAgain();
                Notify();
            }
        }

        [Exclude]
        [SettingsUISection(kSection, kDataGroup)]
        public string DataFolderPath => OdSettingsHub.Root ?? OdHost.DataRoot ?? "(none)";

        // ---------------------------------------------------------------------------------------------- advanced (only listed when the options' "advanced" switch is on)

        [Exclude]
        [SettingsUIAdvanced]
        [SettingsUISection(kSection, kAdvancedGroup)]
        public bool DemoData
        {
            get => OdSettingsHub.DemoData;
            set
            {
                OdSettingsHub.SetDemoData(value);
                Notify();
            }
        }

        /// <summary>Opens a folder in the file explorer (best effort; the path is also shown as text on this page).</summary>
        private static void OpenFolder(string path)
        {
            if (string.IsNullOrEmpty(path))
                return;
            try
            {
                System.IO.Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od options: could not open the data folder: " + ex.Message);
                try { UnityEngine.Application.OpenURL(new Uri(path).AbsoluteUri); } catch (Exception) { }
            }
        }
    }

    /// <summary>English texts of the options page and of the first-run notification (the panel's own texts are in the UI module).</summary>
    public sealed class OdUiLocaleEn : IDictionarySource
    {
        public const string NoticeTitleId = "CS2Od.Notice.Title";
        public const string NoticeTextId = "CS2Od.Notice.Text";
        public const string NoticeTitle = "OD Analyzer is recording trips";
        public const string NoticeText = "It counts trips per district (stored on this PC only, nothing is written into your save) and uses about 2 ms per tick. Click to review or switch it off.";

        private readonly OdUiSettings _s;

        public OdUiLocaleEn(OdUiSettings s)
        {
            _s = s;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            var d = new Dictionary<string, string>
            {
                { _s.GetSettingsLocaleID(), "OD Analyzer" },
                { _s.GetOptionTabLocaleID(OdUiSettings.kSection), "Main" },
                { _s.GetOptionGroupLocaleID(OdUiSettings.kRecorderGroup), "Recorder" },
                { _s.GetOptionGroupLocaleID(OdUiSettings.kClassGroup), "Recorded movers" },
                { _s.GetOptionGroupLocaleID(OdUiSettings.kOverlayGroup), "Overlay defaults" },
                { _s.GetOptionGroupLocaleID(OdUiSettings.kKeyGroup), "Hotkey" },
                { _s.GetOptionGroupLocaleID(OdUiSettings.kDataGroup), "Data" },
                { _s.GetOptionGroupLocaleID(OdUiSettings.kAdvancedGroup), "Advanced" },

                { NoticeTitleId, NoticeTitle },
                { NoticeTextId, NoticeText },

                { _s.GetBindingKeyLocaleID(OdUiSettings.kToggleAction), "Open the OD panel" },
                { _s.GetEnumValueLocaleID(OdDrapeStyle.Lifted), "Lifted above the terrain" },
                { _s.GetEnumValueLocaleID(OdDrapeStyle.Projected), "Projected onto the surface" },
            };
            Opt(d, nameof(OdUiSettings.RecorderEnabled), "Record trips", "Counts trips between districts while a city is loaded: the origin and destination district, the mode and the purpose of each trip, aggregated per game day. Stored on this PC only; nothing is written into your save and nothing is sent anywhere.");
            Opt(d, nameof(OdUiSettings.IntervalMinutes), "Interval (game minutes)", "How often the recorder visits all movers (5 to 720 game minutes). A shorter interval catches more short trips and costs more. Default 20.");
            Opt(d, nameof(OdUiSettings.BudgetMs), "Time budget per tick (ms)", "The most time one simulation tick may spend on recording (0.5 to 3 ms). The recorder spreads a cycle over many ticks so the game never stalls. Default 2.");
            Opt(d, nameof(OdUiSettings.DaysKept), "Days kept", "Recorded game days older than this are deleted from disk (1 to 120). Default 14.");
            Opt(d, nameof(OdUiSettings.RecordPedestrians), "Pedestrians", "Walking trips (also the walking legs of transit trips). At least one mover class must stay on.");
            Opt(d, nameof(OdUiSettings.RecordCars), "Cars", "Private cars.");
            Opt(d, nameof(OdUiSettings.RecordTaxis), "Taxis", "Taxis.");
            Opt(d, nameof(OdUiSettings.RecordBuses), "Buses", "Buses on transit lines.");
            Opt(d, nameof(OdUiSettings.RecordTrucks), "Trucks", "Delivery and freight trucks.");
            Opt(d, nameof(OdUiSettings.RecordRail), "Trams, trains and subways", "Rail vehicles.");
            Opt(d, nameof(OdUiSettings.RecordWaterAir), "Ferries, ships and aircraft", "Water and air vehicles.");
            Opt(d, nameof(OdUiSettings.RecordOther), "Bicycles, service vehicles and other", "Bicycles, service vehicles and anything else the recorder cannot classify.");
            Opt(d, nameof(OdUiSettings.ArcWidthPercent), "Arc width (%)", "Starting width of the desire lines drawn in the 3D city. Also changes the World tab's slider now. The overlay itself always starts OFF.");
            Opt(d, nameof(OdUiSettings.ArcOpacityPercent), "Arc opacity (%)", "Starting opacity of the desire lines. Also changes the World tab's slider now.");
            Opt(d, nameof(OdUiSettings.ArcRings), "Rings at district centres", "Draw a ring at the centre of every district the lines touch.");
            Opt(d, nameof(OdUiSettings.ArcDrape), "Drape style", "Lifted: curves follow the terrain a few metres above it. Projected: the game's projected decal style.");
            Opt(d, nameof(OdUiSettings.ToggleBinding), "Open the OD panel", "Opens or closes the origin-destination panel (also the OD button at the top left). Default Ctrl+Shift+O; click to rebind.");
            Opt(d, nameof(OdUiSettings.ResetHotkey), "Reset hotkey", "Puts the panel hotkey back to Ctrl+Shift+O.");
            Opt(d, nameof(OdUiSettings.ClearAllData), "Clear all recorded data", "Deletes every recorded day of every city from this PC. Your settings stay.");
            d[_s.GetOptionWarningLocaleID(nameof(OdUiSettings.ClearAllData))] = "This deletes all trips recorded by OD Analyzer, for every city. It cannot be undone. Continue?";
            Opt(d, nameof(OdUiSettings.OpenDataFolder), "Open data folder", "Opens the folder with the recorded days and the settings file in the file explorer.");
            Opt(d, nameof(OdUiSettings.ShowNoticeAgain), "Show the first-run notice again", "Shows the introduction banner at the top of the panel again.");
            Opt(d, nameof(OdUiSettings.DataFolderPath), "Data folder", "Where recorded days and settings are kept.");
            Opt(d, nameof(OdUiSettings.DemoData), "Demo data", "Shows a built-in demo city in the panel instead of your recorded trips. For screenshots and testing only.");
            return d;
        }

        private void Opt(Dictionary<string, string> d, string name, string label, string description)
        {
            d[_s.GetOptionLabelLocaleID(name)] = label;
            d[_s.GetOptionDescLocaleID(name)] = description;
        }

        public void Unload()
        {
        }
    }
}
