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
    ///     Entries may exist for options that the settings class does not have (yet): the game ignores ids nothing asks for, so the table can run ahead of the page.
    ///     To add an option: add its Label / Desc rows to EnUs AND FrFr (tests/test_od_ui.py and ui/test/i18n.test.js compare the two tables).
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
            { "Settings.Title", "OD Analyzer" },
            { "SettingsTab.Main", "Main" },
            { "SettingsGroup.Recorder", "Recorder" },
            { "SettingsGroup.Overlays", "Overlays" },
            { "SettingsGroup.Hotkey", "Hotkey" },
            { "SettingsGroup.Data", "Data" },

            { "Option.RecorderEnabled.Label", "Record trips" },
            { "Option.RecorderEnabled.Desc", "Records where the city's movers go, every few game minutes, and keeps one file per game day. Turn it off to stop all recording; the files already written are kept." },
            { "Option.IntervalMinutes.Label", "Recording interval (game minutes)" },
            { "Option.IntervalMinutes.Desc", "Game minutes between two recording passes. A shorter interval catches more short trips but costs more frame time." },
            { "Option.BudgetMs.Label", "Frame budget (ms)" },
            { "Option.BudgetMs.Desc", "The most milliseconds one frame may spend on recording. The recorder spreads a pass over many frames to stay under it." },
            { "Option.KeepDays.Label", "Days kept" },
            { "Option.KeepDays.Desc", "How many game days of data stay on disk. Older days are deleted when a day closes." },
            { "Option.RecordClasses.Label", "Recorded modes" },
            { "Option.RecordClasses.Desc", "Which kinds of movers are recorded: pedestrians, cars, buses, taxis and trucks by default." },

            { "Option.ArcsDefault.Label", "Desire lines on at start" },
            { "Option.ArcsDefault.Desc", "Draw the origin-destination arcs in the city (World tab of the panel) as soon as a city has loaded. Off by default." },
            { "Option.FlowDefault.Label", "Road flow on at start" },
            { "Option.FlowDefault.Desc", "Draw the road-flow overlay (World tab of the panel) as soon as a city has loaded. Off by default." },

            { "Option.ToggleBinding.Label", "Open the OD panel" },
            { "Option.ToggleBinding.Desc", "Opens or closes the origin-destination panel (also the OD button at the top left)." },
            { "Binding.CS2Od_Toggle", "Open the OD panel" },

            { "Option.ForceDemoData.Label", "Always show demo data" },
            { "Option.ForceDemoData.Desc", "Show a built-in demo city instead of the recorded trips (the panel says so in a badge)." },
            { "Option.OpenDataFolder.Label", "Open data folder" },
            { "Option.OpenDataFolder.Desc", "Opens the folder that holds the recorded day files and the exports." },
            { "Option.ClearData.Label", "Delete recorded data" },
            { "Option.ClearData.Desc", "Deletes the recorded day files of this city. This cannot be undone." },
            { "Option.ClearData.Warning", "Delete all recorded origin-destination data of this city? This cannot be undone." },
            { "Option.FirstRunNotice.Label", "About recording" },
            { "Option.FirstRunNotice.Desc", "OD Analyzer records trips in your city (every 20 game minutes by default, at most about 2 ms per frame). Everything stays on this computer. Open the panel with Ctrl+Shift+O, or switch recording off here." },
        };

        // ------------------------------------------------------------------------------------------------------------------------ the options page, fr-FR
        // MACHINE TRANSLATION, UNTRUSTED: written by an AI model as a proof of the mechanism; a native speaker must review every row before this language is released.
        private static readonly string[,] FrFr = new string[,]
        {
            { "Settings.Title", "OD Analyzer" },
            { "SettingsTab.Main", "Principal" },
            { "SettingsGroup.Recorder", "Enregistreur" },
            { "SettingsGroup.Overlays", "Surcouches" },
            { "SettingsGroup.Hotkey", "Raccourci clavier" },
            { "SettingsGroup.Data", "Données" },

            { "Option.RecorderEnabled.Label", "Enregistrer les trajets" },
            { "Option.RecorderEnabled.Desc", "Enregistre où vont les déplacements de la ville, toutes les quelques minutes de jeu, et garde un fichier par jour de jeu. Désactivez-le pour tout arrêter ; les fichiers déjà écrits sont conservés." },
            { "Option.IntervalMinutes.Label", "Intervalle d'enregistrement (minutes de jeu)" },
            { "Option.IntervalMinutes.Desc", "Minutes de jeu entre deux passages d'enregistrement. Un intervalle plus court capte plus de trajets courts mais coûte plus de temps par image." },
            { "Option.BudgetMs.Label", "Budget par image (ms)" },
            { "Option.BudgetMs.Desc", "Le maximum de millisecondes qu'une image peut consacrer à l'enregistrement. L'enregistreur répartit un passage sur de nombreuses images pour rester en dessous." },
            { "Option.KeepDays.Label", "Jours conservés" },
            { "Option.KeepDays.Desc", "Combien de jours de jeu de données restent sur le disque. Les jours plus anciens sont supprimés à la clôture d'un jour." },
            { "Option.RecordClasses.Label", "Modes enregistrés" },
            { "Option.RecordClasses.Desc", "Quels types de déplacements sont enregistrés : piétons, voitures, bus, taxis et camions par défaut." },

            { "Option.ArcsDefault.Label", "Lignes de désir actives au démarrage" },
            { "Option.ArcsDefault.Desc", "Dessine les arcs origine-destination dans la ville (onglet Monde du panneau) dès qu'une ville est chargée. Désactivé par défaut." },
            { "Option.FlowDefault.Label", "Flux routier actif au démarrage" },
            { "Option.FlowDefault.Desc", "Dessine la surcouche de flux routier (onglet Monde du panneau) dès qu'une ville est chargée. Désactivé par défaut." },

            { "Option.ToggleBinding.Label", "Ouvrir le panneau OD" },
            { "Option.ToggleBinding.Desc", "Ouvre ou ferme le panneau origine-destination (comme le bouton OD en haut à gauche)." },
            { "Binding.CS2Od_Toggle", "Ouvrir le panneau OD" },

            { "Option.ForceDemoData.Label", "Toujours afficher les données de démo" },
            { "Option.ForceDemoData.Desc", "Affiche une ville de démonstration intégrée au lieu des trajets enregistrés (le panneau l'indique par un badge)." },
            { "Option.OpenDataFolder.Label", "Ouvrir le dossier de données" },
            { "Option.OpenDataFolder.Desc", "Ouvre le dossier qui contient les fichiers journaliers enregistrés et les exports." },
            { "Option.ClearData.Label", "Supprimer les données enregistrées" },
            { "Option.ClearData.Desc", "Supprime les fichiers journaliers enregistrés de cette ville. Cette action est irréversible." },
            { "Option.ClearData.Warning", "Supprimer toutes les données origine-destination enregistrées de cette ville ? Cette action est irréversible." },
            { "Option.FirstRunNotice.Label", "À propos de l'enregistrement" },
            { "Option.FirstRunNotice.Desc", "OD Analyzer enregistre les trajets de votre ville (toutes les 20 minutes de jeu par défaut, environ 2 ms par image au plus). Tout reste sur cet ordinateur. Ouvrez le panneau avec Ctrl+Maj+O, ou désactivez l'enregistrement ici." },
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
