using System;
using System.IO;
using Colossal.Logging;
using Game;
using Game.Modding;

namespace CS2Od
{
    /// <summary>
    /// Entry point discovered by the game's ModManager. Registers the four OD systems (recorder, panel UI, in-world arcs, road flow) and nothing else:
    /// no HTTP server, no write actions. Every registration is wrapped, so a failure in one part costs that part only.
    /// </summary>
    public sealed class Mod : IMod
    {
        /// <summary>The mod's logger (Logs/CS2Od.log). The name is the one place besides RENAMING.md that decides the log file's name.</summary>
        public static readonly ILog log = LogManager.GetLogger(nameof(CS2Od)).SetShowsErrorsInUI(false);

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info($"{nameof(CS2Od)} OnLoad");

            // The recorder: the data folder (ModsData/CS2Od/od under the game's user data path) and the system itself, before
            // Game.Common.ModificationSystem, the same place in the frame as the other samplers that read the movers.
            try
            {
                OdHost.ModName = nameof(CS2Od);
                OdHost.DataRoot = Path.Combine(UnityEngine.Application.persistentDataPath, "ModsData", "CS2Od", "od");
                // the settings file (options page, panel and recorder share it): read before anything else, written on a first run
                string settingsWarning = OdSettingsHub.Init(OdHost.DataRoot);
                if (settingsWarning != null)
                    log.Warn("settings: " + settingsWarning);
                else if (OdSettingsHub.FirstRun)
                    log.Info("first run: default settings written (recorder " + (OdSettingsHub.User.Recorder.Enabled ? "ON" : "off") + ")");
                updateSystem.UpdateBefore<OdRecorderSystem, Game.Common.ModificationSystem>(SystemUpdatePhase.MainLoop);
            }
            catch (Exception ex)
            {
                log.Error(ex, "OD recorder: registering the system failed; the panel will show no data");
            }

            // The in-game OD panel (src/CS2Od/Ui, ui/, docs/OD_UI.md): options page, hotkey, panel UI system.
            Ui.OdUiRegistration.Register(this, updateSystem);

            // In-world OD desire lines (src/CS2Od/World, docs/OD_WORLD.md): off until switched on in the panel's World tab.
            World.OdWorldRegistration.Register(this, updateSystem);

            // The in-world road-flow overlay (src/CS2Od/Flow, docs/OD_FLOW.md): off until the UI switches it on.
            Flow.OdFlowRegistration.Register(updateSystem);
        }

        public void OnDispose()
        {
            log.Info($"{nameof(CS2Od)} OnDispose");
        }
    }
}
