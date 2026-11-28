using System;
using Colossal.UI.Binding;
using Game;
using Game.PSI;
using Game.UI;
using Game.UI.Localization;
using Game.UI.Menu;

namespace CS2Od.Ui
{
    /// <summary>
    /// The first-run notice (docs/OPTIONS.md section 4): what the mod records, what it costs and how to turn it off. Two places show it:
    ///   1. a banner at the top of the panel until it is dismissed (this system's bindings, group "CS2OdNotice"; the JS side is ui/src/lib/notice.js),
    ///   2. a one-time game notification (Game.PSI.NotificationSystem, the same top-right list the game uses for mod loading and key conflicts). Clicking it opens this mod's options page.
    /// The dismissal is remembered in od_settings.json (OdSettingsHub), so it never comes back unless the options page's "show the notice again" button asks for it.
    ///
    ///   values   (C# to JS): pending bool, info string (JSON: enabled, interval_min, budget_ms, folder)
    ///   triggers (JS to C#): Dismiss(), OpenOptions()
    /// </summary>
    public sealed partial class OdNoticeUiSystem : UISystemBase
    {
        public const string Group = "CS2OdNotice";
        private const string ToastId = "CS2Od.FirstRun";
        private const float ToastSeconds = 90f;
        private const int ToastAttempts = 40;

        private ValueBinding<bool> _pending;
        private ValueBinding<string> _info;
        private float _nextCheck, _toastAt = -1f;
        private int _toastTries;

        public override GameMode gameMode => GameMode.Game;

        protected override void OnCreate()
        {
            base.OnCreate();
            _pending = new ValueBinding<bool>(Group, "pending", OdSettingsHub.NoticePending);
            _info = new ValueBinding<string>(Group, "info", Info());
            AddBinding(_pending);
            AddBinding(_info);
            AddBinding(new TriggerBinding(Group, "Dismiss", Dismiss));
            AddBinding(new TriggerBinding(Group, "OpenOptions", OpenOptions));
            OdUiSettings.Changed += Refresh;
            Mod.log.Info("CS2Od notice: UI system created (bindings group " + Group + "), notice " + (OdSettingsHub.NoticePending ? "pending" : "dismissed"));
        }

        protected override void OnDestroy()
        {
            OdUiSettings.Changed -= Refresh;
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now < _nextCheck)
                return;
            _nextCheck = now + 1f;
            Refresh();
            bool pending = OdSettingsHub.NoticePending;
            if (pending && !OdSettingsHub.User.ToastShown && _toastTries < ToastAttempts)
                TryPushToast(now);
            if (_toastAt >= 0f && (!pending || now - _toastAt > ToastSeconds))
                PopToast();
        }

        private void Refresh()
        {
            bool pending = OdSettingsHub.NoticePending;
            if (_pending.value != pending)
                _pending.Update(pending);
            string info = Info();
            if (_info.value != info)
                _info.Update(info);
        }

        /// <summary>The live numbers the banner quotes: the recorder's state now (the interval and budget can be changed in the options).</summary>
        private static string Info()
        {
            OdSettings s = OdSettingsHub.Recorder;
            return new OdJsonWriter().Obj().P("enabled", s.Enabled).P("interval_min", s.IntervalMin).P("budget_ms", s.BudgetMs, 2).P("folder", OdSettingsHub.Root ?? "").EndObj().ToString();
        }

        private void Dismiss()
        {
            string err = OdSettingsHub.DismissNotice();
            if (err != null)
                Mod.log.Warn("CS2Od notice: could not save the dismissal: " + err);
            PopToast();
            Refresh();
        }

        private void OpenOptions()
        {
            try
            {
                Unity.Entities.World.DefaultGameObjectInjectionWorld?.GetOrCreateSystemManaged<OptionsUISystem>()?.OpenPage(OdUiSettings.Instance.id, null, false);
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od notice: could not open the options page: " + ex.Message);
            }
        }

        // NotificationSystem.Push does nothing while the game's NotificationUISystem is not bound yet, so the push is verified with Exist and retried (once a second, ToastAttempts times).
        private void TryPushToast(float now)
        {
            _toastTries++;
            try
            {
                NotificationSystem.Push(
                    ToastId,
                    title: LocalizedString.IdWithFallback(OdNoticeIds.NoticeTitleId, OdLocale.English("Notice.Title")),
                    text: LocalizedString.IdWithFallback(OdNoticeIds.NoticeTextId, OdLocale.English("Notice.Text")),
                    onClicked: OnToastClicked);
                if (NotificationSystem.Exist(ToastId))
                {
                    _toastAt = now;
                    OdSettingsHub.MarkToastShown();
                    Mod.log.Info("CS2Od notice: first-run notification shown");
                }
            }
            catch (Exception ex)
            {
                _toastTries = ToastAttempts;
                Mod.log.Warn("CS2Od notice: the game notification is not available (" + ex.Message + "); the panel banner still shows the notice");
            }
        }

        private void OnToastClicked()
        {
            OpenOptions();
            PopToast();
        }

        private void PopToast()
        {
            _toastAt = -1f;
            try
            {
                if (NotificationSystem.Exist(ToastId))
                    NotificationSystem.Pop(ToastId);
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od notice: could not remove the notification: " + ex.Message);
            }
        }
    }
}
