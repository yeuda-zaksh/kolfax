// ההגדרות, באותו קובץ settings.json ובאותם שמות כמו בגרסה הקודמת.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace FaksKol.App
{
    public sealed class Settings
    {
        public List<string> Phones = new List<string>();
        public string RingName = "צלצול 1", Announce = "off", KeySpeed = "רגיל", ThemeName = "dark", HoldName;
        public bool ShowTech, KeepKeys, Big, RecordAll, Hold, Hush = true, AutoUpdate = true, ToldOldWindows;
        public string NewsSeen = "", CallsWork = "", ToldCallBug = "";
        public int[] AnswerKey, HangKey, WindowKey;
        public bool PauseMedia, KeepOnPhone, OnTop, ToldTray;
        public string RecordFolder = "", MissedSeen = "";
        public Dictionary<string, object> PhoneNames = new Dictionary<string, object>();     // כתובת -> שם שנתנו לטלפון
        public bool Unsaved;

        readonly string _path;
        Dictionary<string, object> _raw = new Dictionary<string, object>();

        // הקובץ קיים ולא נקרא: ברירות המחדל כפי שהיו, כדי לדעת מה שונה מאז ולא לדרוס את השאר
        Dictionary<string, string> _unread;

        public Settings(string path)
        {
            _path = path;
            var found = Read();
            if (found != null) _raw = found;
            Load();
            if (found == null)
            {
                _unread = new Dictionary<string, string>();
                foreach (var f in Fields()) _unread[f.Key] = Text(f.Value);
            }
        }

        // null: הקובץ קיים ואי אפשר לקרוא אותו עכשיו. ריק: אין קובץ, או שהוא פגום
        Dictionary<string, object> Read()
        {
            try { return Json.ParseObject(File.ReadAllText(_path)) ?? new Dictionary<string, object>(); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            return new Dictionary<string, object>();
        }

        static string Text(object value) { return new JavaScriptSerializer().Serialize(value); }

        void Load()
        {
            var phones = new List<string>();
            foreach (var p in Json.List(_raw, "phones")) phones.Add(Convert.ToString(p));
            Phones = phones;
            RingName = Json.Str(_raw, "ring_name", RingName);
            Announce = Json.Str(_raw, "announce", Announce);
            KeySpeed = Json.Str(_raw, "key_speed", KeySpeed);
            ThemeName = Json.Str(_raw, "theme", ThemeName);
            HoldName = Json.Str(_raw, "hold_name", HoldMusic.Tunes[0]);
            ShowTech = Json.Bool(_raw, "show_tech");
            KeepKeys = Json.Bool(_raw, "keep_keys");
            Big = Json.Bool(_raw, "big");
            RecordAll = Json.Bool(_raw, "record_all");
            Hold = Json.Bool(_raw, "hold");
            Hush = Json.Bool(_raw, "hush", true);
            AutoUpdate = Json.Bool(_raw, "auto_update", true);
            ToldOldWindows = Json.Bool(_raw, "told_old_windows");
            NewsSeen = Json.Str(_raw, "news_seen");
            CallsWork = Json.Str(_raw, "calls_work");
            ToldCallBug = Json.Str(_raw, "told_call_bug");
            AnswerKey = Key("answer_key");
            HangKey = Key("hang_key");
            WindowKey = Key("window_key");
            PauseMedia = Json.Bool(_raw, "pause_media");
            KeepOnPhone = Json.Bool(_raw, "keep_on_phone");
            OnTop = Json.Bool(_raw, "on_top");
            ToldTray = Json.Bool(_raw, "told_tray");
            RecordFolder = Json.Str(_raw, "record_folder");
            MissedSeen = Json.Str(_raw, "missed_seen");
            object names;
            var map = _raw.TryGetValue("phone_names", out names) ? names as Dictionary<string, object> : null;
            PhoneNames = map != null ? new Dictionary<string, object>(map) : new Dictionary<string, object>();
        }

        int[] Key(string name)
        {
            var key = new List<int>();
            foreach (var n in Json.List(_raw, name))
            {
                int v;
                if (int.TryParse(Convert.ToString(n), out v)) key.Add(v);
            }
            return key.Count == 2 && Hotkey.Valid(key[0], key[1]) ? key.ToArray() : null;
        }

        Dictionary<string, object> Fields()
        {
            return new Dictionary<string, object>
            {
                { "phones", Phones },
                { "ring_name", RingName },
                { "announce", Announce },
                { "key_speed", KeySpeed },
                { "theme", ThemeName },
                { "hold_name", HoldName },
                { "show_tech", ShowTech },
                { "keep_keys", KeepKeys },
                { "big", Big },
                { "record_all", RecordAll },
                { "hold", Hold },
                { "hush", Hush },
                { "auto_update", AutoUpdate },
                { "told_old_windows", ToldOldWindows },
                { "news_seen", NewsSeen },
                { "calls_work", CallsWork },
                { "told_call_bug", ToldCallBug },
                { "answer_key", AnswerKey },
                { "hang_key", HangKey },
                { "window_key", WindowKey },
                { "pause_media", PauseMedia },
                { "keep_on_phone", KeepOnPhone },
                { "on_top", OnTop },
                { "told_tray", ToldTray },
                { "record_folder", RecordFolder },
                { "missed_seen", MissedSeen },
                { "phone_names", PhoneNames },
            };
        }

        /// <summary>ההגדרות לדיווח על תקלה, בלי הטלפונים.</summary>
        public string Summary()
        {
            return string.Join("\n", Fields().Where(f => f.Key != "phones" && f.Key != "phone_names" && f.Key != "record_folder").Select(f => f.Key + " = " + Text(f.Value)));
        }

        public void Save()
        {
            if (_unread != null)
            {
                var found = Read();
                if (found == null) { Failed("the file cannot be read"); return; }
                foreach (var f in Fields())
                    if (Text(f.Value) != _unread[f.Key]) found[f.Key] = f.Value;
                _raw = found;
                _unread = null;
                Load();
            }
            foreach (var f in Fields()) _raw[f.Key] = f.Value;
            try
            {
                Json.Save(_path, _raw);         // כיבוי באמצע כתיבה לא מוחק את ההגדרות
                Unsaved = false;
            }
            catch (IOException e) { Failed(e.Message); }
            catch (UnauthorizedAccessException e) { Failed(e.Message); }
        }

        void Failed(string why)
        {
            if (!Unsaved) Log.Warn("settings were not saved: {0}", why);
            Unsaved = true;
        }
    }
}
