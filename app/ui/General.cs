// הגדרות כלליות: קיצורים מכל מקום במחשב, שם לטלפון, תיקיית ההקלטות, חלון תמיד למעלה ומחיקת הנתונים.
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace FaksKol.App
{
    public partial class MainWindow
    {
        const int HangId = 10, WindowId = 11;
        int[] _hangArmed, _windowArmed;
        bool _erasing;
        Action<int[]> _picking;          // בחירת מקש אחר ממקש המענה: מה עושים עם מה שנלחץ
        Action _pickCancel;

        void StartKeys()
        {
            HwndSource.FromHwnd(Handle_).AddHook(KeyHook);
            ArmWindowKey();
        }

        IntPtr KeyHook(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (msg != 0x312) return IntPtr.Zero;
            int id = (int)wp;
            if (id == HangId) { handled = true; Post(PopupHangup); }
            else if (id == WindowId) { handled = true; Post(() => TrayEvent("toggle", 0)); }
            return IntPtr.Zero;
        }

        void Arm(ref int[] armed, int[] want, int id)
        {
            if (armed != null) Hotkey.Unregister(Handle_, id);
            armed = want;
            if (want != null && !Hotkey.Register(Handle_, id, want[0], want[1]))
            {
                armed = null;
                Log.Warn("hotkey {0} is taken by another program", id);
            }
        }

        void ArmWindowKey() { Arm(ref _windowArmed, _settings.WindowKey, WindowId); }

        /// <summary>מקש הניתוק תפוס רק בזמן שיחה, כדי שבשאר הזמן יעבוד כרגיל.</summary>
        void ArmHangKey() { Arm(ref _hangArmed, _call != null ? _settings.HangKey : null, HangId); }

        /// <summary>שורה בהגדרות לבחירת מקש.</summary>
        FrameworkElement KeyRow(string what, int[] current, Action<int[]> set)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            Button pick = null, none = null;
            var note = El.Text("", 12, "Amber", false, true);
            Action<int[]> show = key =>
            {
                pick.Content = what + ": " + (key != null ? El.Ltr(Hotkey.Name(key[0], key[1])) : "לא נבחר");
                El.Restyle(pick, "Tonal");
                none.Visible(key != null);
            };
            int[] chosen = current;
            none = El.Button("Plain", "בטל", () => { chosen = null; note.Text = ""; set(null); show(null); });
            pick = El.Button("Tonal", "", () =>
            {
                if (_pickCancel != null) _pickCancel();
                pick.Content = "לחץ עכשיו על המקש…";
                El.Restyle(pick, "Warn");
                note.Text = "Esc לביטול.";
                _pickCancel = () => { _picking = null; _pickCancel = null; note.Text = ""; show(chosen); };
                _picking = key =>
                {
                    if (key == null) { _pickCancel(); return; }
                    if (Hotkey.Typing(key[0], key[1])) { note.Text = "המקש הזה משמש להקלדה. בחר מקש אחר, או צירוף עם Ctrl."; return; }
                    if (!Hotkey.Free(key[0], key[1])) { note.Text = "המקש הזה תפוס. בחר מקש אחר."; return; }
                    chosen = key;
                    set(key);
                    _pickCancel();
                };
            });
            row.Children.Add(none.Dock(Dock.Right));
            row.Children.Add(pick);
            show(current);
            return El.Column(row, note);
        }

        // ── שם לטלפון ──
        string Alias(string mac, string other)
        {
            object name;
            return mac.Length > 0 && _settings.PhoneNames.TryGetValue(mac, out name) && !string.IsNullOrEmpty(name as string) ? (string)name : other;
        }

        void NamePhone(string mac, string original)
        {
            if (mac.Length == 0) return;
            var w = new Sheet("שם לטלפון", 380, this);
            var box = El.Field(original);
            box.Text = Alias(mac, original);
            w.Body.Children.Add(El.Text("איך לקרוא לטלפון?", 20, "OnSurface", true).Margin(0, 0, 0, 10));
            w.Body.Children.Add(box);
            w.AddAction("שמור", () =>
            {
                string name = box.Text.Trim();
                if (name.Length == 0 || name == original) _settings.PhoneNames.Remove(mac);
                else _settings.PhoneNames[mac] = name;
                _settings.Save();
                w.Close();
                FillDevices("");
                if (_phone.Mac == mac) SetStatus("מחובר: " + Alias(mac, original), "Primary");
            }).IsDefault = true;
            w.AddAction("ביטול", () => w.Close(), "Plain").IsCancel = true;
            w.ContentRendered += (s, e) => { box.Focus(); box.SelectAll(); };
            w.Show();
        }

        // ── תיקיית ההקלטות ──
        void ChooseRecordFolder()
        {
            using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "היכן לשמור את ההקלטות", SelectedPath = Recorder.Folder })
            {
                if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                SetRecordFolder(d.SelectedPath);
            }
        }

        void SetRecordFolder(string folder)
        {
            _settings.RecordFolder = folder;
            _settings.Save();
            Recorder.Folder = folder.Length > 0 ? folder : Recorder.DefaultFolder;
            CloseOptions();
            OpenOptions();
        }

        // ── מחיקת כל הנתונים ──
        void EraseAll()
        {
            if (_call != null) { AddDebug("⚠ אי אפשר למחוק באמצע שיחה."); return; }
            if (!Dialogs.Ask(this, "מחיקת כל הנתונים",
                "למחוק את אנשי הקשר, יומן השיחות, ההגדרות, הצלילים ויומן התקלות שהתוכנה שומרת?\n" +
                "אי אפשר לשחזר. ההקלטות והמסמכים שהתקבלו נשארים, וגם מה ששמור בטלפון.\nהתוכנה תיסגר בסיום.", "מחק הכול", "ביטול")) return;
            _erasing = true;
            string home = Path.GetDirectoryName(Program.SettingsPath);
            Shutdown();
            string log = Log.Path;
            Log.Close();
            var files = new List<string> { Program.ContactsPath, Program.ContactsPath + ".bad", Program.SettingsPath };
            if (log != null) files.AddRange(new[] { log, log + ".1", log + ".2" });
            foreach (var name in new[] { "ringtone.wav", "holdmusic.wav", "play.wav" }) files.Add(Path.Combine(home, name));
            foreach (var file in files)
            {
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            foreach (var folder in new[] { "rings", "speech" })
            {
                try { Directory.Delete(Path.Combine(home, folder), true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
