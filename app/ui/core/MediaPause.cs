// עוצר מוזיקה וסרטונים במחשב בזמן שיחה, וממשיך אותם אחריה. דרך Voice.exe media.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace FaksKol.App
{
    public static class MediaPause
    {
        static readonly object Gate = new object();
        static Task _last = Task.FromResult(0);
        static readonly List<string> Stopped = new List<string>();

        public static void Pause() { Queue(() => Run("pause")); }

        public static void Resume()
        {
            Queue(() =>
            {
                if (Stopped.Count == 0) return;
                Run(new[] { "resume" }.Concat(Stopped).ToArray());
                Stopped.Clear();
            });
        }

        /// <summary>לפי הסדר: המשך לא יעקוף את העצירה שלפניו.</summary>
        static void Queue(Action a)
        {
            lock (Gate)
                _last = _last.ContinueWith(t =>
                {
                    try { a(); }
                    catch (Exception e) { Log.Warn("media: {0}", e.Message); }
                });
        }

        static void Run(params string[] args)
        {
            var p = new LineProcess(Assets.File_("Voice.exe"), new[] { "media" }.Concat(args).ToArray());
            p.DropErrors();
            var lines = p.Lines().ToList();
            p.WaitExit(5000);
            if (args[0] != "pause") return;
            foreach (var line in lines)
                if (line.Trim().Length > 0 && !Stopped.Contains(line.Trim())) Stopped.Add(line.Trim());
        }
    }
}
