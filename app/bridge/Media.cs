// השהיית מה שמתנגן במחשב בזמן שיחה, והמשך אחריה. רק מה שאנחנו עצרנו ממשיך.
// Voice.exe media pause            עוצר, ומדפיס שורה לכל נגן שנעצר
// Voice.exe media resume <שמות>    ממשיך את הנגנים ששמם ניתן
using System;
using System.Linq;
using System.Threading;
using Windows.Foundation;
using Windows.Media.Control;

static class Media
{
    static T Get<T>(IAsyncOperation<T> op)
    {
        while (op.Status == AsyncStatus.Started) Thread.Sleep(5);
        if (op.Status != AsyncStatus.Completed) throw op.ErrorCode ?? new Exception("canceled");
        return op.GetResults();
    }

    public static int Run(string[] a)
    {
        var all = Get(GlobalSystemMediaTransportControlsSessionManager.RequestAsync()).GetSessions();
        foreach (var s in all)
        {
            var state = s.GetPlaybackInfo().PlaybackStatus;
            if (a[1] == "pause" && state == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            {
                if (Get(s.TryPauseAsync())) Console.Out.WriteLine(s.SourceAppUserModelId);
            }
            else if (a[1] == "resume" && state == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused
                     && a.Skip(2).Contains(s.SourceAppUserModelId))
                Get(s.TryPlayAsync());
        }
        return 0;
    }
}
