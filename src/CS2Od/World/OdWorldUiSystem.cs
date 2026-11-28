using System;
using Colossal.UI.Binding;
using Game;
using Game.UI;

namespace CS2Od.World
{
    /// <summary>
    /// The World tab's side of the in-world arcs: bindings of group "CS2OdWorld" (UISystemBase at SystemUpdatePhase.UIUpdate, like the OD panel's OdUiSystem). It owns no state of
    /// its own: every value lives in OdWorldHolder.Controller (settings, the panel's current queries, status), so a city reload or a UI reload loses nothing.
    ///
    ///   values   (C# to JS): enabled bool, mode string (centre|pairs), widthPct int, opacityPct int, markers bool, drape string (lifted|projected), status string (JSON, see docs/OD_WORLD.md)
    ///   triggers (JS to C#): SetEnabled(bool), SetMode(string), SetWidthPct(int), SetOpacityPct(int), SetMarkers(bool), SetDrape(string), SetQueries(string spiderJson, string matrixJson), ResetGuard()
    /// </summary>
    public sealed partial class OdWorldUiSystem : UISystemBase
    {
        public const string Group = "CS2OdWorld";

        private ValueBinding<bool> _enabled, _markers;
        private ValueBinding<string> _mode, _drape, _status;
        private ValueBinding<int> _widthPct, _opacityPct;
        private int _shownVersion = -1;

        public override GameMode gameMode => GameMode.Game;

        private static OdWorldController Ctl => OdWorldHolder.Controller;

        protected override void OnCreate()
        {
            base.OnCreate();
            OdWorldSettings s = Ctl.Settings;
            _enabled = new ValueBinding<bool>(Group, "enabled", s.Enabled);
            _mode = new ValueBinding<string>(Group, "mode", s.Mode);
            _widthPct = new ValueBinding<int>(Group, "widthPct", s.WidthPct);
            _opacityPct = new ValueBinding<int>(Group, "opacityPct", s.OpacityPct);
            _markers = new ValueBinding<bool>(Group, "markers", s.Markers);
            _drape = new ValueBinding<string>(Group, "drape", s.Drape);
            _status = new ValueBinding<string>(Group, "status", Ctl.StatusJson());
            AddBinding(_enabled);
            AddBinding(_mode);
            AddBinding(_widthPct);
            AddBinding(_opacityPct);
            AddBinding(_markers);
            AddBinding(_drape);
            AddBinding(_status);
            AddBinding(new TriggerBinding<bool>(Group, "SetEnabled", SetEnabled));
            AddBinding(new TriggerBinding<string>(Group, "SetMode", SetMode));
            AddBinding(new TriggerBinding<int>(Group, "SetWidthPct", SetWidthPct));
            AddBinding(new TriggerBinding<int>(Group, "SetOpacityPct", SetOpacityPct));
            AddBinding(new TriggerBinding<bool>(Group, "SetMarkers", SetMarkers));
            AddBinding(new TriggerBinding<string>(Group, "SetDrape", SetDrape));
            AddBinding(new TriggerBinding<string, string>(Group, "SetQueries", SetQueries));
            AddBinding(new TriggerBinding(Group, "ResetGuard", ResetGuard));
            Mod.log.Info("CS2Od world arcs: UI system created (bindings group " + Group + ")");
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            OdWorldController c = Ctl;
            if (c.StatusVersion == _shownVersion)
                return;
            _shownVersion = c.StatusVersion;
            // the controller can switch itself off (guard) or change a clamped value: mirror it
            if (_enabled.value != c.Settings.Enabled) _enabled.Update(c.Settings.Enabled);
            if (_mode.value != c.Settings.Mode) _mode.Update(c.Settings.Mode);
            if (_widthPct.value != c.Settings.WidthPct) _widthPct.Update(c.Settings.WidthPct);
            if (_opacityPct.value != c.Settings.OpacityPct) _opacityPct.Update(c.Settings.OpacityPct);
            if (_markers.value != c.Settings.Markers) _markers.Update(c.Settings.Markers);
            if (_drape.value != c.Settings.Drape) _drape.Update(c.Settings.Drape);
            string st = c.StatusJson();
            if (_status.value != st)
                _status.Update(st);
        }

        private void SetEnabled(bool on)
        {
            Guarded(() => Ctl.SetEnabled(on));
        }

        private void SetMode(string mode)
        {
            Guarded(() =>
            {
                Ctl.Settings.Mode = mode;
                Ctl.SettingsChanged();
            });
        }

        private void SetWidthPct(int pct)
        {
            Guarded(() =>
            {
                Ctl.Settings.WidthPct = pct;
                Ctl.SettingsChanged();
            });
        }

        private void SetOpacityPct(int pct)
        {
            Guarded(() =>
            {
                Ctl.Settings.OpacityPct = pct;
                Ctl.SettingsChanged();
            });
        }

        private void SetMarkers(bool on)
        {
            Guarded(() =>
            {
                Ctl.Settings.Markers = on;
                Ctl.SettingsChanged();
            });
        }

        private void SetDrape(string drape)
        {
            Guarded(() =>
            {
                Ctl.Settings.Drape = drape;
                Ctl.SettingsChanged();
            });
        }

        private void SetQueries(string spiderJson, string matrixJson)
        {
            Guarded(() => Ctl.SetQueries(spiderJson, matrixJson));
        }

        private void ResetGuard()
        {
            Guarded(() =>
            {
                Ctl.Guard.Reset();
                Ctl.SettingsChanged();
            });
        }

        private static void Guarded(Action a)
        {
            try
            {
                a();
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od world arcs: a UI request failed: " + ex.Message);
            }
        }
    }
}
