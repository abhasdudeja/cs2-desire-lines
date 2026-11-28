using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Colossal.UI.Binding;
using CS2Od;
using Game;
using Game.UI;

namespace CS2Od.Ui
{
    /// <summary>
    /// The OD panel's UI system (UISystemBase, registered at SystemUpdatePhase.UIUpdate in Mod.cs). It owns the bindings the JS module reads and the triggers it calls
    /// (group "CS2Od"; names and shapes in docs/OD_UI.md) and talks to the data only through IOdUiData.
    ///
    ///   values  (C# to JS): panelOpen bool, source string, city string (the loaded city + timeline), state string, days / cities / matrix / spider / compare / status / recorder / exportResult (each an envelope JSON string)
    ///   triggers (JS to C#): Toggle(), SetOpen(bool), Request(int seq, string kind, string filterJson), Export(int seq, string kind, string stem, string content), SaveState(string json), SetDemo(bool)
    ///
    /// Envelope of an answer: {"seq":N,"kind":"matrix","ms":1.2,"source":"real","body":{the od_matrix body}}; the JS side matches seq to drop stale answers.
    /// A failed read is {"error","kind"} inside "body", never an exception. Everything runs on the game's main thread, as the OD module requires.
    /// </summary>
    public sealed partial class OdUiSystem : UISystemBase
    {
        public const string Group = "CS2Od";

        /// <summary>Survives the system being recreated by a city reload within one session: the panel's last filters (JSON written by the JS side).</summary>
        private static string s_State = "";
        private static bool s_Open;
        // the in-world arcs read this to stay off while the panel is forced onto the demo city (docs/OD_WORLD.md). The demo city is a hidden advanced option
        // of the options page (od_settings.json "demo_data", default off): it is never shown otherwise, not even when no store exists (the panel shows an empty state then).
        public static bool DemoForced => OdSettingsHub.DemoData;

        private ValueBinding<bool> _panelOpen;
        private ValueBinding<string> _source;
        private ValueBinding<string> _city;
        private ValueBinding<string> _state;
        private ValueBinding<string> _days, _cities, _matrix, _spider, _compare, _status, _recorder, _exportResult;

        private IOdUiData _real;
        private IOdUiData _synthetic;
        private bool _toggleDown;

        public override GameMode gameMode => GameMode.Game;

        /// <summary>The data source in use: the demo city only when the hidden "Demo data" option is on, else the real module (which answers "unavailable" while no city
        /// is running; the panel then shows an empty state).</summary>
        public IOdUiData Data
        {
            get
            {
                if (OdSettingsHub.DemoData)
                    return _synthetic ?? (_synthetic = new OdUiDataSynthetic());
                return _real ?? (_real = new OdUiDataReal());
            }
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            _panelOpen = new ValueBinding<bool>(Group, "panelOpen", s_Open);
            _source = new ValueBinding<string>(Group, "source", "real");
            _state = new ValueBinding<string>(Group, "state", s_State);
            _city = new ValueBinding<string>(Group, "city", "");
            _days = Str("days");
            _cities = Str("cities");
            _matrix = Str("matrix");
            _spider = Str("spider");
            _compare = Str("compare");
            _status = Str("status");
            _recorder = Str("recorder");
            _exportResult = Str("exportResult");
            AddBinding(_panelOpen);
            AddBinding(_source);
            AddBinding(_state);
            AddBinding(_city);
            AddBinding(_days);
            AddBinding(_cities);
            AddBinding(_matrix);
            AddBinding(_spider);
            AddBinding(_compare);
            AddBinding(_status);
            AddBinding(_recorder);
            AddBinding(_exportResult);
            AddBinding(new TriggerBinding(Group, "Toggle", Toggle));
            AddBinding(new TriggerBinding<bool>(Group, "SetOpen", SetOpen));
            AddBinding(new TriggerBinding<int, string, string>(Group, "Request", Request));
            AddBinding(new TriggerBinding<int, string, string, string>(Group, "Export", Export));
            AddBinding(new TriggerBinding<string>(Group, "SaveState", SaveState));
            AddBinding(new TriggerBinding<bool>(Group, "SetDemo", SetDemo));
            Mod.log.Info("CS2Od panel: UI system created (bindings group " + Group + ")");
        }

        private ValueBinding<string> Str(string name) => new ValueBinding<string>(Group, name, "");

        protected override void OnUpdate()
        {
            base.OnUpdate();
            // hotkey: edge detection on the proxy action (the pattern of BetterTransitView)
            ProxyActionPoll();
            string src = Data.Source;
            if (_source.value != src)
                _source.Update(src);
            // the loaded city (and its timeline): when it changes the panel drops what it holds and reads again
            string city = CityToken(src);
            if (_city.value != city)
                _city.Update(city);
        }

        /// <summary>"" while no city is bound, "demo" for the demo city, else the city key and the branch being recorded into.</summary>
        private static string CityToken(string source)
        {
            OdService svc = OdService.Instance;
            if (source != "real" || svc == null)
                return source == "real" ? "" : "demo";
            return svc.Core.CityKey == null ? "" : svc.Core.CityKey + ":" + svc.Store.WriteBranch;
        }

        private void ProxyActionPoll()
        {
            try
            {
                if (OdUiSettings.ToggleAction == null)
                    return;
                bool down = OdUiSettings.ToggleAction.IsPressed();
                if (down && !_toggleDown)
                    Toggle();
                _toggleDown = down;
            }
            catch (Exception ex)
            {
                OdUiSettings.ToggleAction = null;
                Mod.log.Warn("CS2Od panel: hotkey polling disabled: " + ex.Message);
            }
        }

        private void Toggle() => SetOpen(!_panelOpen.value);

        private void SetOpen(bool open)
        {
            s_Open = open;
            _panelOpen.Update(open);
        }

        // The demo city can only be switched OFF from the panel (a leftover offer in older front ends); switching it on is the options page's hidden advanced option.
        private void SetDemo(bool demo)
        {
            if (!demo && OdSettingsHub.DemoData)
                OdSettingsHub.SetDemoData(false);
            _source.Update(Data.Source);
        }

        private void SaveState(string json)
        {
            if (json != null && json.Length <= 200000)
            {
                s_State = json;
                _state.Update(json);
            }
        }

        // ---------------------------------------------------------------------------------------------- requests

        private void Request(int seq, string kind, string filterJson)
        {
            var sw = Stopwatch.StartNew();
            IOdUiData data = Data;
            string body;
            ValueBinding<string> target;
            try
            {
                switch (kind)
                {
                    case "days": body = data.Days(); target = _days; break;
                    case "cities": body = data.Cities(); target = _cities; break;
                    case "matrix": body = data.Matrix(filterJson); target = _matrix; break;
                    case "spider": body = data.Spider(filterJson); target = _spider; break;
                    case "compare": body = data.Compare(filterJson); target = _compare; break;
                    case "status": body = data.Status(); target = _status; break;
                    case "recorder": body = data.SetRecorder(filterJson); target = _recorder; break;
                    default: throw new InvalidOperationException("unknown request kind '" + kind + "'");
                }
            }
            catch (Exception ex)
            {
                // IOdUiData never throws by contract; this is the net under a faulty implementation. Answer the matching binding with an error body.
                body = OdUiQuery.Error("internal", ex.Message);
                target = kind == "days" ? _days : kind == "cities" ? _cities : kind == "matrix" ? _matrix : kind == "spider" ? _spider : kind == "compare" ? _compare : kind == "recorder" ? _recorder : _status;
            }
            target.Update(Envelope(seq, kind, sw.Elapsed.TotalMilliseconds, data.Source, body));
        }

        private static string Envelope(int seq, string kind, double ms, string source, string body)
        {
            var w = new OdJsonWriter();
            w.Obj().P("seq", seq).P("kind", kind).P("ms", ms, 2).P("source", source).Key("body").Raw(string.IsNullOrEmpty(body) ? "null" : body).EndObj();
            return w.ToString();
        }

        // ---------------------------------------------------------------------------------------------- export

        public static string ExportDirectory => Path.Combine(UnityEngine.Application.persistentDataPath, "ModsData", "CS2Od", "od_exports");

        private void Export(int seq, string kind, string stem, string content)
        {
            string result = OdUiExport.Write(ExportDirectory, kind, stem, content, DateTime.Now);
            var w = new OdJsonWriter();
            w.Obj().P("seq", seq).P("kind", "export").Key("body").Raw(result).EndObj();
            _exportResult.Update(w.ToString());
        }
    }
}
