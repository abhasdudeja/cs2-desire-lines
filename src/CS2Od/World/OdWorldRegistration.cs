using System;
using Game;
using Game.Modding;

namespace CS2Od.World
{
    /// <summary>The whole mod-side footprint of the in-world OD arcs, called from Mod.OnLoad. Wrapped so a failure here can only cost the arcs, never the mod.</summary>
    public static class OdWorldRegistration
    {
        public static void Register(IMod mod, UpdateSystem updateSystem)
        {
            // the options page's overlay defaults (width, opacity, rings, drape); the arcs themselves stay OFF until the World tab switches them on
            try
            {
                OdWorldDefaults.ApplyToRunning();
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od world arcs: overlay defaults not applied: " + ex.Message);
            }
            try
            {
                updateSystem.UpdateAt<OdWorldUiSystem>(SystemUpdatePhase.UIUpdate);
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od world arcs: UI system not registered: " + ex.Message);
            }
            try
            {
                // the draw system runs in the rendering phase, before the game's OverlayRenderSystem uploads the buffer (the overlay buffer is cleared every frame)
                updateSystem.UpdateBefore<OdWorldArcSystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering);
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od world arcs: ordered registration failed (" + ex.Message + "), trying a plain one");
                try
                {
                    updateSystem.UpdateAt<OdWorldArcSystem>(SystemUpdatePhase.Rendering);
                }
                catch (Exception ex2)
                {
                    Mod.log.Warn("CS2Od world arcs: rendering system not registered: " + ex2.Message);
                }
            }
        }
    }
}
