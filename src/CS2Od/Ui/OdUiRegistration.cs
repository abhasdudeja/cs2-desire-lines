using System;
using Colossal.IO.AssetDatabase;
using Game;
using Game.Modding;
using Game.SceneFlow;

namespace CS2Od.Ui
{
    /// <summary>The whole mod-side footprint of the OD panel, called from Mod.OnLoad. Wrapped so a failure here can only cost the panel.</summary>
    public static class OdUiRegistration
    {
        public static void Register(IMod mod, UpdateSystem updateSystem)
        {
            try
            {
                var settings = new OdUiSettings(mod);
                OdUiSettings.Instance = settings;
                settings.RegisterInOptionsUI();
                OdLocale.Register(settings); // the options page texts and the panel texts, every language (OdLocale.cs, ui/locales/*.json)
                settings.RegisterKeyBindings();
                OdUiSettings.ToggleAction = settings.GetAction(OdUiSettings.kToggleAction);
                if (OdUiSettings.ToggleAction != null)
                    OdUiSettings.ToggleAction.shouldBeEnabled = true;
                AssetDatabase.global.LoadSettings("CS2OdUi", settings, new OdUiSettings(mod), false);
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od panel: settings / hotkey not registered: " + ex.Message);
            }
            try
            {
                updateSystem.UpdateAt<OdUiSystem>(SystemUpdatePhase.UIUpdate);
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od panel: UI system not registered: " + ex.Message);
            }
            try
            {
                // the first-run notice (panel banner + one-time game notification), docs/OPTIONS.md
                updateSystem.UpdateAt<OdNoticeUiSystem>(SystemUpdatePhase.UIUpdate);
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od notice: UI system not registered: " + ex.Message);
            }
        }
    }
}
