namespace CS2Od.World
{
    /// <summary>Applies the options page's overlay defaults (OdOverlayDefaults) to the arcs' settings. Game-free. It never switches the overlay on: Enabled is not touched, the arcs
    /// are OFF at every start (docs/OPTIONS.md).</summary>
    public static class OdWorldDefaults
    {
        public static void ApplyDefaults(this OdWorldSettings s, OdOverlayDefaults d)
        {
            if (s == null || d == null)
                return;
            s.WidthPct = d.ArcWidthPct;
            s.OpacityPct = d.ArcOpacityPct;
            s.Markers = d.Rings;
            s.Drape = d.Drape;
            s.Sanitize();
        }

        /// <summary>The saved defaults go into the running arcs' settings (at mod load, and again when the options page changes one).</summary>
        public static void ApplyToRunning()
        {
            OdWorldController c = OdWorldHolder.Controller;
            c.Settings.ApplyDefaults(OdSettingsHub.User.Overlay);
            c.SettingsChanged();
        }
    }
}
