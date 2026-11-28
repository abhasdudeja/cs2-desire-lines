using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Colossal.Localization;
using Game.Modding;
using Game.SceneFlow;

namespace CS2Od.Ui
{
    /// <summary>
    /// Localisation of the whole mod, game side (docs/LOCALISATION.md). Two kinds of text reach the game's localisation manager (LocalizationManager.AddSource), one source per language:
    ///
    ///  1. The PANEL's texts: ui/locales/&lt;locale&gt;.json, embedded in this DLL (csproj, resource name "CS2Od.lang.&lt;locale&gt;.json"), flat {"Tab.table": "OD table", ...}.
    ///     Each key is registered under the game id GameId(key) = "CS2Od.Tab[table]" (the group.name[hash] shape the game's LocalizationValidation accepts) and read by the UI module
    ///     with the game's own useLocalization().translate(id, fallback). The same function exists in ui/src/lib/i18n.js (gameId); a test keeps them equal.
    ///  2. The OPTIONS PAGE: the tables EnUs and FrFr below. THIS FILE IS THE ONE PLACE for those strings; the settings class refers to the PROPERTY NAMES only
    ///     (nameof(OdUiSettings.X)), the keys here are derived from them. Key shapes (the left column of a table):
    ///        Settings.Title                the page's title in Options, Mods
    ///        SettingsTab.&lt;tab&gt;            a tab of the page         (the first argument of [SettingsUISection(tab, group)])
    ///        SettingsGroup.&lt;group&gt;        a group inside a tab      (the second argument of [SettingsUISection(tab, group)])
    ///        Option.&lt;Property&gt;.Label      the name of an option     (ModSetting.GetOptionLabelLocaleID)
    ///        Option.&lt;Property&gt;.Desc       its description / tooltip (GetOptionDescLocaleID)
    ///        Option.&lt;Property&gt;.Warning    the confirmation text of a button marked [SettingsUIConfirmation] (GetOptionWarningLocaleID)
    ///        Binding.&lt;Action&gt;             the name of a keyboard action in the game's key binding list (GetBindingKeyLocaleID)
    ///        Enum.DrapeStyle.&lt;Value&gt;      a value of the OdDrapeStyle dropdown (GetEnumValueLocaleID)
    ///        Notice.Title / Notice.Text    the first-run notification (the fixed ids OdNoticeIds.NoticeTitleId / NoticeTextId, read by OdNoticeUiSystem)
    ///     Every public property of OdUiSettings has its Label and Desc rows (tests/test_od_settings.py checks it, and that both tables have the same rows).
    ///     To add an option: add its Label / Desc rows to EnUs AND FrFr.
    ///
    /// A language that has no table or no JSON simply gets the game's en-US fallback per key (the manager merges the fallback locale into the active one).
    /// </summary>
    public static class OdLocale
    {
        private const string ResourcePrefix = "CS2Od.lang.";
        private const string ResourceSuffix = ".json";

        /// <summary>The language of the shipped fallback text.</summary>
        public const string Fallback = "en-US";

        // ------------------------------------------------------------------------------------------------------------------------ the options page, en-US
        private static readonly string[,] EnUs = new string[,]
        {
            { "Settings.Title", "Desire Lines" },
            { "SettingsTab.Main", "Main" },
            { "SettingsGroup.Recorder", "Recorder" },
            { "SettingsGroup.Classes", "Recorded movers" },
            { "SettingsGroup.Overlays", "Overlay defaults" },
            { "SettingsGroup.Hotkey", "Hotkey" },
            { "SettingsGroup.Data", "Data" },
            { "SettingsGroup.Advanced", "Advanced" },
            { "Notice.Title", "Desire Lines is recording trips" },
            { "Notice.Text", "It counts trips per district (stored on this PC only, nothing is written into your save) and uses about 2 ms per tick. Click to review or switch it off." },
            { "Binding.CS2Od_Toggle", "Open the OD panel" },
            { "Enum.DrapeStyle.Lifted", "Lifted above the terrain" },
            { "Enum.DrapeStyle.Projected", "Projected onto the surface" },
            { "Option.RecorderEnabled.Label", "Record trips" },
            { "Option.RecorderEnabled.Desc", "Counts trips between districts while a city is loaded: the origin and destination district, the mode and the purpose of each trip, aggregated per game day. Stored on this PC only; nothing is written into your save and nothing is sent anywhere." },
            { "Option.IntervalMinutes.Label", "Interval (game minutes)" },
            { "Option.IntervalMinutes.Desc", "How often the recorder visits all movers (5 to 720 game minutes). A shorter interval catches more short trips and costs more. Default 20." },
            { "Option.BudgetMs.Label", "Time budget per tick (ms)" },
            { "Option.BudgetMs.Desc", "The most time one simulation tick may spend on recording (0.5 to 3 ms). The recorder spreads a cycle over many ticks so the game never stalls. Default 2." },
            { "Option.DaysKept.Label", "Days kept" },
            { "Option.DaysKept.Desc", "Recorded game days older than this are deleted from disk (1 to 120). Default 14." },
            { "Option.RecordPedestrians.Label", "Pedestrians" },
            { "Option.RecordPedestrians.Desc", "Walking trips (also the walking legs of transit trips). At least one mover class must stay on." },
            { "Option.RecordCars.Label", "Cars" },
            { "Option.RecordCars.Desc", "Private cars." },
            { "Option.RecordTaxis.Label", "Taxis" },
            { "Option.RecordTaxis.Desc", "Taxis." },
            { "Option.RecordBuses.Label", "Buses" },
            { "Option.RecordBuses.Desc", "Buses on transit lines." },
            { "Option.RecordTrucks.Label", "Trucks" },
            { "Option.RecordTrucks.Desc", "Delivery and freight trucks." },
            { "Option.RecordRail.Label", "Trams, trains and subways" },
            { "Option.RecordRail.Desc", "Rail vehicles." },
            { "Option.RecordWaterAir.Label", "Ferries, ships and aircraft" },
            { "Option.RecordWaterAir.Desc", "Water and air vehicles." },
            { "Option.RecordOther.Label", "Bicycles, service vehicles and other" },
            { "Option.RecordOther.Desc", "Bicycles, service vehicles and anything else the recorder cannot classify." },
            { "Option.ArcWidthPercent.Label", "Arc width (%)" },
            { "Option.ArcWidthPercent.Desc", "Starting width of the desire lines drawn in the 3D city. Also changes the World tab's slider now. The overlay itself always starts OFF." },
            { "Option.ArcOpacityPercent.Label", "Arc opacity (%)" },
            { "Option.ArcOpacityPercent.Desc", "Starting opacity of the desire lines. Also changes the World tab's slider now." },
            { "Option.ArcRings.Label", "Rings at district centres" },
            { "Option.ArcRings.Desc", "Draw a ring at the centre of every district the lines touch." },
            { "Option.ArcDrape.Label", "Drape style" },
            { "Option.ArcDrape.Desc", "Lifted: curves follow the terrain a few metres above it. Projected: the game's projected decal style." },
            { "Option.ToggleBinding.Label", "Open the OD panel" },
            { "Option.ToggleBinding.Desc", "Opens or closes the origin-destination panel (also the OD button at the top left). Default Ctrl+Shift+O; click to rebind." },
            { "Option.ResetHotkey.Label", "Reset hotkey" },
            { "Option.ResetHotkey.Desc", "Puts the panel hotkey back to Ctrl+Shift+O." },
            { "Option.ClearAllData.Label", "Clear all recorded data" },
            { "Option.ClearAllData.Desc", "Deletes every recorded day of every city from this PC. Your settings stay." },
            { "Option.ClearAllData.Warning", "This deletes all trips recorded by Desire Lines, for every city. It cannot be undone. Continue?" },
            { "Option.OpenDataFolder.Label", "Open data folder" },
            { "Option.OpenDataFolder.Desc", "Opens the folder with the recorded days and the settings file in the file explorer." },
            { "Option.ShowNoticeAgain.Label", "Show the first-run notice again" },
            { "Option.ShowNoticeAgain.Desc", "Shows the introduction banner at the top of the panel again." },
            { "Option.DataFolderPath.Label", "Data folder" },
            { "Option.DataFolderPath.Desc", "Where recorded days and settings are kept." },
            { "Option.DemoData.Label", "Demo data" },
            { "Option.DemoData.Desc", "Shows a built-in demo city in the panel instead of your recorded trips. For screenshots and testing only." },
        };

        // ------------------------------------------------------------------------------------------------------------------------ the options page, fr-FR
        // MACHINE TRANSLATION, UNTRUSTED: written by an AI model as a proof of the mechanism; a native speaker must review every row before this language is released.
        private static readonly string[,] FrFr = new string[,]
        {
            { "Settings.Title", "Desire Lines" },
            { "SettingsTab.Main", "Principal" },
            { "SettingsGroup.Recorder", "Enregistreur" },
            { "SettingsGroup.Classes", "Déplacements enregistrés" },
            { "SettingsGroup.Overlays", "Surcouches : valeurs par défaut" },
            { "SettingsGroup.Hotkey", "Raccourci clavier" },
            { "SettingsGroup.Data", "Données" },
            { "SettingsGroup.Advanced", "Avancé" },
            { "Notice.Title", "Desire Lines enregistre les trajets" },
            { "Notice.Text", "Il compte les trajets par quartier (stockés uniquement sur ce PC, rien n'est écrit dans votre sauvegarde) et utilise environ 2 ms par tick. Cliquez pour le consulter ou le désactiver." },
            { "Binding.CS2Od_Toggle", "Ouvrir le panneau OD" },
            { "Enum.DrapeStyle.Lifted", "Surélevé au-dessus du terrain" },
            { "Enum.DrapeStyle.Projected", "Projeté sur la surface" },
            { "Option.RecorderEnabled.Label", "Enregistrer les trajets" },
            { "Option.RecorderEnabled.Desc", "Compte les trajets entre quartiers tant qu'une ville est chargée : le quartier d'origine et de destination, le mode et le motif de chaque trajet, agrégés par jour de jeu. Stocké uniquement sur ce PC ; rien n'est écrit dans votre sauvegarde et rien n'est envoyé nulle part." },
            { "Option.IntervalMinutes.Label", "Intervalle (minutes de jeu)" },
            { "Option.IntervalMinutes.Desc", "Fréquence à laquelle l'enregistreur visite tous les déplacements (5 à 720 minutes de jeu). Un intervalle plus court capte plus de trajets courts et coûte plus cher. Par défaut 20." },
            { "Option.BudgetMs.Label", "Budget de temps par tick (ms)" },
            { "Option.BudgetMs.Desc", "Le maximum de temps qu'un tick de simulation peut consacrer à l'enregistrement (0,5 à 3 ms). L'enregistreur répartit un cycle sur de nombreux ticks pour que le jeu ne se fige jamais. Par défaut 2." },
            { "Option.DaysKept.Label", "Jours conservés" },
            { "Option.DaysKept.Desc", "Les jours de jeu enregistrés plus anciens sont supprimés du disque (1 à 120). Par défaut 14." },
            { "Option.RecordPedestrians.Label", "Piétons" },
            { "Option.RecordPedestrians.Desc", "Trajets à pied (y compris les tronçons à pied des trajets en transport). Au moins une classe de déplacement doit rester active." },
            { "Option.RecordCars.Label", "Voitures" },
            { "Option.RecordCars.Desc", "Voitures particulières." },
            { "Option.RecordTaxis.Label", "Taxis" },
            { "Option.RecordTaxis.Desc", "Taxis." },
            { "Option.RecordBuses.Label", "Bus" },
            { "Option.RecordBuses.Desc", "Bus sur les lignes de transport." },
            { "Option.RecordTrucks.Label", "Camions" },
            { "Option.RecordTrucks.Desc", "Camions de livraison et de fret." },
            { "Option.RecordRail.Label", "Tramways, trains et métros" },
            { "Option.RecordRail.Desc", "Véhicules ferroviaires." },
            { "Option.RecordWaterAir.Label", "Ferries, navires et avions" },
            { "Option.RecordWaterAir.Desc", "Véhicules aquatiques et aériens." },
            { "Option.RecordOther.Label", "Vélos, véhicules de service et autres" },
            { "Option.RecordOther.Desc", "Vélos, véhicules de service et tout ce que l'enregistreur ne sait pas classer." },
            { "Option.ArcWidthPercent.Label", "Largeur des arcs (%)" },
            { "Option.ArcWidthPercent.Desc", "Largeur initiale des lignes de désir dessinées dans la ville en 3D. Modifie aussi dès maintenant le curseur de l'onglet Monde. La surcouche elle-même démarre toujours désactivée." },
            { "Option.ArcOpacityPercent.Label", "Opacité des arcs (%)" },
            { "Option.ArcOpacityPercent.Desc", "Opacité initiale des lignes de désir. Modifie aussi dès maintenant le curseur de l'onglet Monde." },
            { "Option.ArcRings.Label", "Anneaux au centre des quartiers" },
            { "Option.ArcRings.Desc", "Dessine un anneau au centre de chaque quartier touché par les lignes." },
            { "Option.ArcDrape.Label", "Style de dessin" },
            { "Option.ArcDrape.Desc", "Surélevé : les courbes suivent le terrain à quelques mètres au-dessus. Projeté : le style de décalque projeté du jeu." },
            { "Option.ToggleBinding.Label", "Ouvrir le panneau OD" },
            { "Option.ToggleBinding.Desc", "Ouvre ou ferme le panneau origine-destination (comme le bouton OD en haut à gauche). Par défaut Ctrl+Maj+O ; cliquez pour changer." },
            { "Option.ResetHotkey.Label", "Réinitialiser le raccourci" },
            { "Option.ResetHotkey.Desc", "Remet le raccourci du panneau sur Ctrl+Maj+O." },
            { "Option.ClearAllData.Label", "Effacer toutes les données enregistrées" },
            { "Option.ClearAllData.Desc", "Supprime de ce PC tous les jours enregistrés de toutes les villes. Vos réglages restent." },
            { "Option.ClearAllData.Warning", "Cela supprime tous les trajets enregistrés par Desire Lines, pour toutes les villes. Cette action est irréversible. Continuer ?" },
            { "Option.OpenDataFolder.Label", "Ouvrir le dossier de données" },
            { "Option.OpenDataFolder.Desc", "Ouvre dans l'explorateur de fichiers le dossier des jours enregistrés et du fichier de réglages." },
            { "Option.ShowNoticeAgain.Label", "Afficher à nouveau la notice de premier lancement" },
            { "Option.ShowNoticeAgain.Desc", "Affiche à nouveau la bannière d'introduction en haut du panneau." },
            { "Option.DataFolderPath.Label", "Dossier de données" },
            { "Option.DataFolderPath.Desc", "Où sont conservés les jours enregistrés et les réglages." },
            { "Option.DemoData.Label", "Données de démo" },
            { "Option.DemoData.Desc", "Affiche dans le panneau une ville de démonstration intégrée à la place de vos trajets enregistrés. Pour les captures d'écran et les tests uniquement." },
        };

        private static string[,] OptionTable(string locale)
        {
            if (locale == "en-US")
                return EnUs;
            if (locale == "fr-FR")
                return FrFr;
            return null;
        }

        // ------------------------------------------------------------------------------------------------------------------------ ids

        /// <summary>The game id of a panel text key: "Tab.table" becomes "CS2Od.Tab[table]". Must stay equal to gameId() in ui/src/lib/i18n.js.</summary>
        public static string GameId(string key)
        {
            int dot = key.IndexOf('.');
            return dot < 0 ? "CS2Od.Misc[" + key + "]" : "CS2Od." + key.Substring(0, dot) + "[" + key.Substring(dot + 1) + "]";
        }

        /// <summary>The game id of one row of an options table (the key shapes are in the class comment); null for a shape this version does not know.</summary>
        public static string OptionId(ModSetting settings, string key)
        {
            if (key == "Notice.Title")
                return OdNoticeIds.NoticeTitleId;
            if (key == "Notice.Text")
                return OdNoticeIds.NoticeTextId;
            if (key.StartsWith("Enum.DrapeStyle.", StringComparison.Ordinal))
                return Enum.TryParse(key.Substring("Enum.DrapeStyle.".Length), out OdDrapeStyle drape) ? settings.GetEnumValueLocaleID(drape) : null;
            if (key == "Settings.Title")
                return settings.GetSettingsLocaleID();
            if (key.StartsWith("SettingsTab.", StringComparison.Ordinal))
                return settings.GetOptionTabLocaleID(key.Substring("SettingsTab.".Length));
            if (key.StartsWith("SettingsGroup.", StringComparison.Ordinal))
                return settings.GetOptionGroupLocaleID(key.Substring("SettingsGroup.".Length));
            if (key.StartsWith("Binding.", StringComparison.Ordinal))
                return settings.GetBindingKeyLocaleID(key.Substring("Binding.".Length));
            if (key.StartsWith("Option.", StringComparison.Ordinal))
            {
                int last = key.LastIndexOf('.');
                string prop = key.Substring("Option.".Length, last - "Option.".Length);
                switch (key.Substring(last + 1))
                {
                    case "Label": return settings.GetOptionLabelLocaleID(prop);
                    case "Desc": return settings.GetOptionDescLocaleID(prop);
                    case "Warning": return settings.GetOptionWarningLocaleID(prop);
                }
            }
            return null;
        }

        /// <summary>The en-US text of a row of the options table (a fallback for code that needs a literal, e.g. the first-run notification), or the key when there is none.</summary>
        public static string English(string key)
        {
            for (int i = 0; i < EnUs.GetLength(0); i++)
                if (EnUs[i, 0] == key)
                    return EnUs[i, 1];
            return key;
        }

        // ------------------------------------------------------------------------------------------------------------------------ registration

        /// <summary>The locales this build carries panel texts for: every embedded ui/locales/*.json.</summary>
        public static List<string> EmbeddedLocales()
        {
            var list = new List<string>();
            foreach (string name in Assembly.GetExecutingAssembly().GetManifestResourceNames())
                if (name.StartsWith(ResourcePrefix, StringComparison.Ordinal) && name.EndsWith(ResourceSuffix, StringComparison.Ordinal))
                    list.Add(name.Substring(ResourcePrefix.Length, name.Length - ResourcePrefix.Length - ResourceSuffix.Length));
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        /// <summary>The panel texts of one locale as { game id: text } (empty when the DLL has no such file or it is malformed: the panel then shows its bundled English).</summary>
        public static Dictionary<string, string> PanelEntries(string locale)
        {
            var dict = new Dictionary<string, string>();
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourcePrefix + locale + ResourceSuffix))
                {
                    if (s == null)
                        return dict;
                    using (var r = new StreamReader(s))
                    {
                        var flat = OdJsonReader.Parse(r.ReadToEnd()) as Dictionary<string, object>;
                        if (flat != null)
                            foreach (KeyValuePair<string, object> kv in flat)
                                if (kv.Value is string text)
                                    dict[GameId(kv.Key)] = text;
                    }
                }
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od localisation: could not read the panel texts of " + locale + ": " + ex.Message);
            }
            return dict;
        }

        /// <summary>The options page texts of one locale as { game id: text }.</summary>
        public static Dictionary<string, string> OptionEntries(ModSetting settings, string locale)
        {
            var dict = new Dictionary<string, string>();
            string[,] table = OptionTable(locale);
            if (table == null || settings == null)
                return dict;
            for (int i = 0; i < table.GetLength(0); i++)
            {
                string id = OptionId(settings, table[i, 0]);
                if (id != null)
                    dict[id] = table[i, 1];
            }
            return dict;
        }

        /// <summary>
        /// Registers the panel texts and the options page texts of every language this build has with the game, one MemorySource per language (en-US is the game's fallback
        /// language, so it is always registered). Never throws: a failure costs the translations, not the mod.
        /// </summary>
        public static void Register(ModSetting settings)
        {
            try
            {
                LocalizationManager manager = GameManager.instance.localizationManager;
                var locales = new List<string>(EmbeddedLocales());
                foreach (string l in new[] { "en-US", "fr-FR" })
                    if (!locales.Contains(l))
                        locales.Add(l);
                foreach (string locale in locales)
                {
                    if (locale != Fallback && !manager.SupportsLocale(locale))
                        continue; // a language the game does not know (the game would ignore the source anyway)
                    Dictionary<string, string> dict = PanelEntries(locale);
                    foreach (KeyValuePair<string, string> kv in OptionEntries(settings, locale))
                        dict[kv.Key] = kv.Value;
                    if (dict.Count == 0)
                        continue;
                    manager.AddSource(locale, new MemorySource(dict));
                    Mod.log.Info("CS2Od localisation: " + locale + " registered, " + dict.Count + " texts");
                }
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od localisation: not registered: " + ex.Message);
            }
        }
    }
}
