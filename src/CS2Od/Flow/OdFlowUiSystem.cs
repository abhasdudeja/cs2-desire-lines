using System;
using Colossal.UI.Binding;
using Game;
using Game.UI;

namespace CS2Od.Flow
{
    /// <summary>
    /// The UI system of the road-flow overlay (group "CS2OdFlow"). The front end (ui/src/ui/FlowSection.js) reads one value and calls five triggers:
    ///
    ///   value    status         string  JSON of OdFlowHost.StatusJson(): state, message, settings, filter text, window, legend (min / median / max and the colour stops), cost, errors
    ///   trigger  SetSettings(string json)   a JSON object of settings (enabled, window, decay, max_curves, width_m, opacity, scale_max, scale_mode, min_value, junctions, riders, projected ...)
    ///   trigger  SetFilter(string json)     the OD filter, a flat object with the keys of the OD reads (the panel's own filter in "follow" mode, or the section's copy)
    ///   trigger  EnableRecorder()           switches the OD recorder on (the overlay is fed by it) and asks for a cycle now
    ///   trigger  RunNow()                   asks the recorder for a cycle now
    ///   trigger  Clear()                    forgets the window
    ///
    /// Bad input never throws: the message goes to OdFlowHost.LastError and shows in the status. Everything is on the game's main thread.
    /// </summary>
    public sealed partial class OdFlowUiSystem : UISystemBase
    {
        public const string Group = "CS2OdFlow";
        private const int PushEveryFrames = 20;

        private ValueBinding<string> _status;
        private int _frame;
        private int _lastPushedConfig = -1;

        public override GameMode gameMode => GameMode.Game;

        protected override void OnCreate()
        {
            base.OnCreate();
            _status = new ValueBinding<string>(Group, "status", "");
            AddBinding(_status);
            AddBinding(new TriggerBinding<string>(Group, "SetSettings", SetSettings));
            AddBinding(new TriggerBinding<string>(Group, "SetFilter", SetFilter));
            AddBinding(new TriggerBinding(Group, "EnableRecorder", EnableRecorder));
            AddBinding(new TriggerBinding(Group, "RunNow", RunNow));
            AddBinding(new TriggerBinding(Group, "Clear", Clear));
            Mod.log.Info("CS2Od road flow: UI system created (bindings group " + Group + ")");
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            _frame++;
            bool on = OdFlowHost.Settings.Enabled;
            if (_frame % (on ? PushEveryFrames : PushEveryFrames * 3) != 0 && _lastPushedConfig == OdFlowHost.ConfigVersion)
                return;
            Push();
        }

        private void Push()
        {
            try
            {
                string text = OdFlowHost.StatusJson();
                _lastPushedConfig = OdFlowHost.ConfigVersion;
                if (_status.value != text)
                    _status.Update(text);
            }
            catch (Exception ex)
            {
                OdFlowHost.LastError = "status: " + ex.GetType().Name + ": " + ex.Message;
            }
        }

        private void SetSettings(string json)
        {
            OdFlowHost.ApplySettings(json);
            Push();
        }

        private void SetFilter(string json)
        {
            OdFlowHost.SetFilter(json);
            Push();
        }

        private void EnableRecorder()
        {
            string err = OdFlowHost.EnableRecorder();
            OdFlowHost.LastError = err;
            Push();
        }

        private void RunNow()
        {
            OdFlowHost.RequestRun();
            Push();
        }

        private void Clear()
        {
            OdFlowHost.Collector.ClearWindow();
            OdFlowHost.ConfigVersion++;
            Push();
        }
    }
}
