using System;
using Game;
using Game.Rendering;

namespace CS2Od.Flow
{
    /// <summary>The whole mod-side footprint of the road-flow overlay, called from Mod.OnLoad. Each registration is wrapped, so a failure can only cost the overlay.</summary>
    public static class OdFlowRegistration
    {
        public static void Register(UpdateSystem updateSystem)
        {
            try
            {
                updateSystem.UpdateAt<OdFlowUiSystem>(SystemUpdatePhase.UIUpdate);
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od road flow: UI system not registered: " + ex.Message);
            }
            try
            {
                // before the game's OverlayRenderSystem, which copies and clears the overlay buffer every frame
                updateSystem.UpdateBefore<OdFlowRenderSystem, OverlayRenderSystem>(SystemUpdatePhase.Rendering);
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od road flow: render system not registered: " + ex.Message);
            }
        }
    }
}
