// תוספות למסך השיחה: רמקול ומיקרופון, והשמעת קובץ לצד השני.
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace FaksKol.App
{
    public partial class MainWindow
    {
        Playback _play;
        StackPanel _extras;
        Button _bSound, _bFile, _bPlayPause;
        DockPanel _playBar;
        TextBlock _playText;
        Sheet _soundWindow;

        FrameworkElement BuildExtras()
        {
            _bSound = El.Button("Plain", "רמקול ומיקרופון", OpenCallSound);
            _bFile = El.Button("Plain", "השמע קובץ לשיחה", PlayIntoCall, Glyph.Play);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            row.Children.Add(_bSound);
            row.Children.Add(_bFile);

            _bPlayPause = El.IconButton(Glyph.Pause, "השהה", () =>
            {
                _play.Send(_play.Paused ? "go" : "pause");
                ShowExtras();
            });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(El.Button("Plain", "10- שניות", () => _play.Send("back")));
            buttons.Children.Add(_bPlayPause);
            buttons.Children.Add(El.Button("Plain", "10+ שניות", () => _play.Send("ahead")));
            buttons.Children.Add(El.IconButton(Glyph.Stop, "עצור את ההשמעה", StopPlaying));
            _playText = El.Text("", 13, "Primary", true).Margin(4, 0, 4, 0);
            _playBar = new DockPanel { HorizontalAlignment = HorizontalAlignment.Center };
            _playBar.Children.Add(buttons.Dock(Dock.Left));
            _playBar.Children.Add(_playText);
            _playBar.Visibility = Visibility.Collapsed;

            _extras = El.Column(row, _playBar);
            _extras.Visibility = Visibility.Collapsed;
            return _extras;
        }

        void ShowExtras()
        {
            if (_extras == null) return;
            bool busy = _call != null && _call.Status != "Incoming";
            _extras.Visible(busy);
            bool playing = _play.Active && !_play.Ended;
            _bFile.Visible(busy && !_play.Active && _cable && _call.Status == "Talking" && _call.Parked == null && _phone.Mode == "windows");
            _playBar.Visible(busy && playing);
            if (!playing) return;
            _playText.Text = _play.Total > 0 ? "מושמע לצד השני  " + Length(_play.At) + " / " + Length(_play.Total) : "מכין את הקובץ…";
            Ui.SetIcon(_bPlayPause, _play.Paused ? Glyph.Play : Glyph.Pause);
            _bPlayPause.ToolTip = _play.Paused ? "המשך" : "השהה";
        }

        void PlayIntoCall()
        {
            string path = OpenFile("בחר קובץ להשמעה בשיחה", AudioFiles, this);
            if (path.Length == 0 || _call == null || _call.Status != "Talking" || _call.Parked != null) return;
            _hold.Stop();
            _play.Start(path);
            AddDebug("רגע, מכין את הקובץ להשמעה…");
            ShowExtras();
        }

        void StopPlaying()
        {
            _play.Stop();
            ShowExtras();
        }

        void PlayEvent(string what)
        {
            if (what == "deaf")
            {
                AddDebug("⚠ Windows לא העביר את השיחה לרכיב הקול, ולכן הצד השני לא שומע את הקובץ.");
                _play.Stop();
            }
            else if (what == "failed") AddDebug("⚠ הקובץ לא הושמע. אולי הוא לא קובץ שמע ש-Windows מכיר.");
            else if (what == "back") AddDebug("✔ הקובץ נגמר, והצד השני שומע אותך שוב.");
            ShowExtras();
        }

        // ── רמקול ומיקרופון ──
        void OpenCallSound()
        {
            if (_soundWindow != null) { _soundWindow.Activate(); return; }
            var w = _soundWindow = new Sheet("רמקול ומיקרופון", 420, this);
            w.Body.Children.Add(El.Text("רמקול ומיקרופון לשיחה", 20, "OnSurface", true));
            foreach (bool mic in new[] { false, true })
            {
                var devices = Devices.List(mic);
                if (devices.Count == 0)
                {
                    w.Body.Children.Add(Labeled(mic ? "מיקרופון" : "רמקול או אוזניות", El.Text("לא נמצא התקן.", 13, "Amber")));
                    continue;
                }
                string current = Devices.Current(mic);
                var chosen = devices.FirstOrDefault(d => d.Id == current) ?? devices[0];
                var volume = new Slider { Minimum = 0, Maximum = 100, Margin = new Thickness(4, 8, 4, 0), FlowDirection = FlowDirection.LeftToRight };
                string id = chosen.Id;
                volume.Value = Math.Max(0, Devices.Volume(id)) * 100;
                volume.ValueChanged += (s, e) => Devices.SetVolume(id, volume.Value / 100);
                var combo = El.Combo(devices.Select(d => d.Name), chosen.Name, name =>
                {
                    var d = devices.First(x => x.Name == name);
                    if (!Devices.Choose(d.Id)) { AddDebug("⚠ Windows לא הסכים להחליף את ההתקן."); return; }
                    id = d.Id;
                    volume.Value = Math.Max(0, Devices.Volume(id)) * 100;
                });
                combo.FlowDirection = FlowDirection.LeftToRight;        // שמות ההתקנים בדרך כלל באנגלית
                w.Body.Children.Add(Labeled(mic ? "מיקרופון" : "רמקול או אוזניות", El.Column(combo, volume)));
            }
            w.Body.Children.Add(El.Text("הבחירה נשמרת ב-Windows כהתקן התקשורת, ולכן היא חלה גם על תוכנות שיחה אחרות. אם שיחה פעילה לא עוברת להתקן שנבחר, העבר את הקול לטלפון ובחזרה.", 12, "OnSurfaceVariant", false, true).Margin(0, 12, 0, 0));
            w.AddAction("סגור", () => w.Close()).IsCancel = true;
            w.Closed += (s, e) => _soundWindow = null;
            w.Show();
        }
    }
}
