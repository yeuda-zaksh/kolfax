// עדכון מתוך התוכנה, בצד של החלון: בדיקה מדי פעם, שאלה למשתמש, הורדה והפעלה מחדש.
using System;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace FaksKol.App
{
    public partial class MainWindow
    {
        bool _checking;
        Version _offered;           // הגרסה שכבר שאלנו עליה בהפעלה הזאת

        /// <summary>קצת אחרי ההפעלה, ואחר כך פעם ביום.</summary>
        void StartUpdates()
        {
            if (Program.UpdateFailed)
                Alert("העדכון לא הצליח", "לא הצלחתי להחליף את קובץ התוכנה, ולכן נשארה הגרסה הקודמת.");
            if (Updater.Current == 0) return;       // בנייה מקומית
            After(20000, AutoCheck);
        }

        void AutoCheck()
        {
            After(24 * 60 * 60 * 1000, AutoCheck);
            if (_settings.AutoUpdate) CheckUpdates(false);
        }

        /// <summary>asked: המשתמש לחץ, ולכן מודיעים גם כשאין חדש או כשאי אפשר לבדוק.</summary>
        void CheckUpdates(bool asked)
        {
            if (_checking) return;
            _checking = true;
            Proc.Background(() =>
            {
                Release found = null;
                string error = "";
                try { found = Updater.Check(); }
                catch (WebException e) { error = e.Message; }
                catch (IOException e) { error = e.Message; }
                catch (ArgumentException e) { error = e.Message; }              // תשובה שאינה JSON, למשל עמוד חסימה
                catch (InvalidOperationException e) { error = e.Message; }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _checking = false;
                    if (error.Length > 0)
                    {
                        Log.Warn("update check: {0}", error);
                        if (asked) Alert("בדיקת עדכון", "לא הצלחתי לבדוק אם יש עדכון. ודא שיש חיבור לאינטרנט ושהסינון לא חוסם את github.com.");
                    }
                    else if (found.Version <= Updater.Mine)
                    {
                        if (asked) Alert("בדיקת עדכון", "הגרסה שלך היא העדכנית ביותר.");
                    }
                    else if (asked || _offered != found.Version) Offer(found, asked);
                }));
            });
        }

        void Offer(Release release, bool now)
        {
            if (_call != null)          // באמצע שיחה לא מפריעים
            {
                After(60000, () => Offer(release, now));
                return;
            }
            _offered = release.Version;
            Box("עדכון", "יש גרסה חדשה", "להוריד ולהתקין עכשיו? התוכנה תיסגר ותיפתח מחדש.\nאנשי הקשר וההגדרות נשארים.",
                action: "עדכן", onAction: () => Fetch(release), close: "לא עכשיו", now: now);
        }

        /// <summary>קובץ עדכון שהגיע בטלפון.</summary>
        public void OfferPatch(string patch)
        {
            if (_call != null)          // העדכון מגיע באמצע שיחה, ומציעים אחרי שהיא נגמרת
            {
                After(5000, () => OfferPatch(patch));
                return;
            }
            var key = Assets.Bytes("update.pub");
            if (key == null) return;
            string exe = Assembly.GetExecutingAssembly().Location, path = "", error;
            try
            {
                string folder = Path.Combine(Assets.LocalData, "update");
                Directory.CreateDirectory(folder);
                path = Path.Combine(folder, "FaksKol-new.exe");
                error = Patch.Apply(exe, patch, path, key);
            }
            catch (IOException e) { error = e.Message; }
            catch (UnauthorizedAccessException e) { error = e.Message; }
            catch (System.Security.Cryptography.CryptographicException e) { error = e.Message; }
            if (error.Length > 0)
            {
                Log.Warn("patch {0}: {1}", patch, error);
                Alert("העדכון לא הותקן", error);
                return;
            }
            Box("עדכון", "התקבל עדכון", "להתקין עכשיו? התוכנה תיסגר ותיפתח מחדש.\nאנשי הקשר וההגדרות נשארים.",
                action: "עדכן", onAction: () =>
                {
                    try { Updater.Start(path, exe, !IsVisible); }
                    catch (Win32Exception e)
                    {
                        Log.Error("update start: {0}", e.Message);
                        Alert("העדכון לא הצליח", "Windows לא הפעיל את הקובץ החדש.");
                        return;
                    }
                    Shutdown();
                }, close: "לא עכשיו", now: true);
        }

        void Fetch(Release release)
        {
            var sheet = new Sheet("עדכון", 440, this);
            var text = El.Text("מוריד את הגרסה החדשה…", 15, "OnSurface", false, true);
            sheet.Body.Children.Add(text);
            bool cancelled = false;
            sheet.AddAction("ביטול", sheet.Close, "Plain").IsCancel = true;
            sheet.Closed += (s, e) => cancelled = true;
            sheet.Show();
            Proc.Background(() =>
            {
                string path = null, error = "";
                try
                {
                    path = Updater.Download(release, p => Dispatcher.BeginInvoke(new Action(() => text.Text = "מוריד את הגרסה החדשה… " + p + "%")), () => cancelled);
                }
                catch (WebException e) { error = e.Message; }
                catch (IOException e) { error = e.Message; }
                catch (UnauthorizedAccessException e) { error = e.Message; }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (cancelled) return;
                    if (error.Length > 0)
                    {
                        Log.Warn("update download: {0}", error);
                        text.Text = "ההורדה לא הצליחה. אפשר לנסות שוב מ\"הגדרות\".";
                        return;
                    }
                    sheet.Close();
                    if (_call != null) { Alert("עדכון", "התחילה שיחה, ולכן העדכון נדחה. אפשר להפעיל אותו שוב מ\"הגדרות\"."); return; }
                    try { Updater.Start(path, Assembly.GetExecutingAssembly().Location, !IsVisible); }
                    catch (Win32Exception e)
                    {
                        Log.Error("update start: {0}", e.Message);
                        Alert("העדכון לא הצליח", "Windows לא הפעיל את הקובץ שהורד.");
                        return;
                    }
                    Shutdown();
                }));
            });
        }
    }
}
