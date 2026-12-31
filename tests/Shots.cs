// מצלם את מסכי התוכנה מול טלפון מדומה, בלי בלוטוס ובלי לרשום כלום במחשב. הרצה: tests\shots.ps1
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FaksKol.App;

static class Shots
{
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, int flags);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("psapi.dll")] static extern bool QueryWorkingSetEx(IntPtr process, IntPtr buffer, int size);
    struct RECT { public int L, T, R, B; }

    static string _out;
    static MainWindow _main;

    static void Say(params string[] pairs)
    {
        var d = new Dictionary<string, object>();
        for (int i = 0; i < pairs.Length; i += 2) d[pairs[i]] = pairs[i + 1];
        var bytes = Encoding.UTF8.GetBytes(Json.Write(d) + "\n");
        lock (Gate)
        {
            var o = Console.OpenStandardOutput();
            o.Write(bytes, 0, bytes.Length);
            o.Flush();
        }
    }

    static readonly object Gate = new object();

    // בהדגמה: כפתור בחלון הצד יוצר קובץ, והטלפון המדומה מצלצל
    static void Ringing()
    {
        string flag = Environment.GetEnvironmentVariable("FAKSKOL_RING");
        if (flag == null) return;
        var watch = new System.Threading.Thread(() =>
        {
            while (true)
            {
                if (File.Exists(flag))
                {
                    File.Delete(flag);
                    Say("event", "call", "id", "9", "status", "Incoming", "number", "0527654321", "direction", "Incoming", "audio", "RemoteDevice");
                }
                System.Threading.Thread.Sleep(200);
            }
        }) { IsBackground = true };
        watch.Start();
    }

    static int Fake()
    {
        var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        Say("event", "hello", "package", "Test_" + AppInfo.Version + "_x64__a");
        Ringing();
        string line;
        while ((line = input.ReadLine()) != null)
        {
            var parts = line.Trim().Split(new[] { ' ' }, 2);
            string c = parts[0], a = parts.Length > 1 ? parts[1] : "";
            if (c == "quit") break;
            if (c == "list")
            {
                Say("event", "device", "id", "x&AABBCCDDEEFF_C00000000#y", "name", "הנוקיה של אבא");
                Say("event", "device", "id", "x&112233445566_C00000000#y", "name", "טלפון מהמשרד");
                Say("event", "list_done", "count", "2");
            }
            else if (c == "connect") Say("event", "connected");
            else if (c == "disconnect" || c == "release") Say("event", "disconnected");
            else if (c == "end" || c == "reject") Say("event", "call", "status", "Ended", "number", "", "audio", "");
            else if (c == "answer") Say("event", "call", "id", "9", "status", "Talking", "number", "0527654321", "direction", "Incoming", "audio", "RemoteDevice");
            else if (c == "dial")
            {
                Say("event", "result", "cmd", c, "status", "Succeeded");
                Say("event", "call", "id", "1", "status", "Talking", "number", a, "audio", "RemoteDevice");
            }
            else Say("event", "result", "cmd", c, "status", "Succeeded");
        }
        return 0;
    }

    static object Field(string name) { return typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_main); }

    static void Call(string name, params object[] args)
    {
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(_main, args);
    }

    static void Window_(Window w, string name)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        RECT r;
        GetWindowRect(hwnd, out r);
        using (var bmp = new System.Drawing.Bitmap(r.R - r.L, r.B - r.T))
        {
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                var dc = g.GetHdc();
                PrintWindow(hwnd, dc, 2);
                g.ReleaseHdc(dc);
            }
            if ((GetWindowLong(hwnd, -20) & 0x400000) != 0) bmp.RotateFlip(System.Drawing.RotateFlipType.RotateNoneFlipX);      // ×××× ××××× ××©××× ××¦××× ×××¨××
            bmp.Save(Path.Combine(_out, name + ".png"));
        }
    }

    static void Popup_(string name)
    {
        var popup = Field("_popup");
        var w = (Window)popup.GetType().GetField("_window", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(popup);
        var root = (FrameworkElement)w.Content;
        var image = new RenderTargetBitmap((int)root.ActualWidth + 24, (int)root.ActualHeight + 24, 96, 96, PixelFormats.Pbgra32);
        image.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using (var f = File.Create(Path.Combine(_out, name + ".png"))) png.Save(f);
    }

    static void Memory(string when)
    {
        GC.Collect();
        using (var p = System.Diagnostics.Process.GetCurrentProcess())
        using (var counter = new System.Diagnostics.PerformanceCounter("Process", "Working Set - Private", p.ProcessName, true))
            File.AppendAllText(Path.Combine(_out, "memory.txt"), string.Format("{0}: private working set {1:N1} MB, commit {2:N1} MB\r\n",
                when, counter.RawValue / 1048576.0, p.PrivateMemorySize64 / 1048576.0));
    }

    static void Fill()
    {
        var book = (ContactBook)Field("_book");
        const string mac = "AA:BB:CC:DD:EE:FF";
        string[][] people = { new[] { "אבא", "0521234567" }, new[] { "אמא", "0527654321" }, new[] { "ישראל כהן", "0541112222" }, new[] { "מכולת השכונה", "025551234" }, new[] { "ר' משה לוי", "0583334444" } };
        foreach (var p in people) book.Add(mac, p[0], p[1]);
        string now = DateTime.Now.ToString("yyyyMMdd'T'HHmmss");
        book.AddCall(mac, "0527654321", "RECEIVED", now, 312);
        book.AddCall(mac, "025551234", "DIALED", now, 45);
        book.AddCall(mac, "0521234567", "MISSED", now, 0);
        book.AddCall(mac, "0541112222", "REJECTED", now, 0);
        Call("RefreshContacts");
        Call("RefreshCalls");
    }

    // התוכנה חיה, עם טלפון מדומה וחלון צד קטן: לבדוק את העיצוב בלי בלוטוס ובלי לשנות כלום במחשב
    static int Demo(Application app)
    {
        var panel = new Window { Title = "הדגמה", Width = 230, SizeToContent = SizeToContent.Height, FlowDirection = FlowDirection.RightToLeft, Left = 40, Top = 120 };
        var list = new System.Windows.Controls.StackPanel { Margin = new Thickness(12) };
        Action<string, Action> add = (text, act) =>
        {
            var b = new System.Windows.Controls.Button { Content = text, Margin = new Thickness(0, 4, 0, 4), Padding = new Thickness(8) };
            b.Click += (s, e) => act();
            list.Children.Add(b);
        };
        add("שיחה נכנסת", () => File.WriteAllText(Path.Combine(_out, "ring.txt"), ""));
        bool light = true;
        add("בהיר / כהה", () => { light = !light; Theme.Apply(light); });
        add("סגור את ההדגמה", panel.Close);
        panel.Content = list;
        panel.Closed += (s, e) => { _main.Shutdown(); app.Shutdown(); };

        // אנשי קשר ושיחות לדוגמה, פעם אחת אחרי החיבור
        bool filled = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        timer.Tick += (s, e) =>
        {
            var devices = (IList)Field("_devices");
            if (filled || devices.Count == 0) return;
            filled = true;
            Fill();
            timer.Stop();
        };
        timer.Start();
        panel.Show();
        app.Run();
        Log.Close();
        return 0;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--fake") return Fake();
        bool demo = args.Length > 1 && args[1] == "--demo";
        _out = args[0];
        if (demo) Environment.SetEnvironmentVariable("FAKSKOL_RING", Path.Combine(_out, "ring.txt"));
        string home = Path.Combine(_out, "home");
        if (Directory.Exists(home)) Directory.Delete(home, true);
        Directory.CreateDirectory(home);
        File.Delete(Path.Combine(_out, "memory.txt"));
        Program.SettingsPath = Path.Combine(home, "settings.json");
        Program.ContactsPath = Path.Combine(home, "contacts.json");
        Program.Bridge = () => new[] { Assembly.GetExecutingAssembly().Location, "--fake" };
        Program.Register = () => { Console.WriteLine("REGISTER BLOCKED"); return ""; };
        Log.Path = Path.Combine(home, "shots.log");
        File.AppendAllText(Path.Combine(_out, "memory.txt"), "");
        File.WriteAllText(Program.SettingsPath, "{\"news_seen\": \"" + AppInfo.Version + "\", \"theme\": \"light\", \"told_old_windows\": true}");

        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (s, e) => { Console.WriteLine("UI ERROR: " + e.Exception); e.Handled = true; };
        Theme.Load();
        Theme.Apply(true);
        var settings = new Settings(Program.SettingsPath);
        _main = new MainWindow(settings, false);

        if (demo) return Demo(app);

        var steps = new Queue<Action>();
        steps.Enqueue(() => Window_(_main, "01-first-run"));
        steps.Enqueue(() => Call("OpenTab", "dial"));
        steps.Enqueue(() => Window_(_main, "01b-dial-offline"));
        steps.Enqueue(() =>
        {
            var devices = (IList)Field("_devices");
            Call("PickDevice", devices[0]);
        });
        steps.Enqueue(() =>
        {
            Fill();
            Window_(_main, "02-dial");
            Memory("connected, idle");
        });
        steps.Enqueue(() => Call("OpenTab", "calls"));
        steps.Enqueue(() => Window_(_main, "03-calls"));
        steps.Enqueue(() => Call("OpenTab", "people"));
        steps.Enqueue(() => Window_(_main, "04-people"));
        steps.Enqueue(() => Call("OpenTab", "fax"));
        steps.Enqueue(() => Window_(_main, "05-fax"));
        steps.Enqueue(() => Call("OpenOptions"));
        steps.Enqueue(() => Window_(_main, "06-options"));
        steps.Enqueue(() => ((System.Windows.Controls.ScrollViewer)Field("_optionsContent")).ScrollToVerticalOffset(1050));
        steps.Enqueue(() => Window_(_main, "06c-options-calls"));
        steps.Enqueue(() => ((System.Windows.Controls.ScrollViewer)Field("_optionsContent")).ScrollToBottom());
        steps.Enqueue(() => Window_(_main, "06d-options-end"));
        steps.Enqueue(() => Call("OpenCallSound"));
        steps.Enqueue(() => { });
        steps.Enqueue(() => { var w = (Window)Field("_soundWindow"); Window_(w, "06e-sound"); w.Close(); });
        steps.Enqueue(() => Call("OpenReport"));
        for (int i = 0; i < 40; i++) steps.Enqueue(() => { });
        steps.Enqueue(() => { var r = (Window)Field("_report"); Window_(r, "06b-report"); File.WriteAllText(Path.Combine(_out, "report.txt"), ((System.Windows.Controls.TextBox)((System.Windows.Controls.Panel)((Sheet)r).Body).Children[4]).Text); r.Close(); });
        steps.Enqueue(() => { Call("CloseOptions"); ((System.Windows.Controls.TextBox)Field("_dialBox")).Text = "05"; });
        steps.Enqueue(() => Window_(_main, "07-suggest"));
        steps.Enqueue(() => { ((System.Windows.Controls.TextBox)Field("_dialBox")).Text = "0527654321"; Call("Dial"); });
        steps.Enqueue(() => { });
        steps.Enqueue(() => Window_(_main, "08-call"));
        steps.Enqueue(() => { Theme.Apply(false); });
        steps.Enqueue(() => Window_(_main, "09-call-dark"));
        steps.Enqueue(() =>
        {
            var popup = (CallPopup)Field("_popup");
            ((DispatcherTimer)Field("_pollTimer")).Stop();
            ((DispatcherTimer)Field("_talkJob")).Stop();
            popup.Tuck(false);
            popup.Show(new PopupView { State = "שיחה נכנסת", Name = "אמא", Number = "052-7654321", Ringing = true, CanPark = true });
        });
        steps.Enqueue(() => Popup_("10-popup-ringing"));
        steps.Enqueue(() =>
        {
            var popup = (CallPopup)Field("_popup");
            var view = new PopupView { State = "שיחה פעילה  1:24", Name = "ישראל כהן", Number = "054-1112222", CanDial = true };
            popup.Show(view);
            var press = typeof(CallPopup).GetMethod("Press", BindingFlags.Instance | BindingFlags.NonPublic);
            press.Invoke(popup, new object[] { "more" });
            press.Invoke(popup, new object[] { "pad" });
        });
        steps.Enqueue(() => { Popup_("11-popup-keypad"); ((CallPopup)Field("_popup")).HidePopup(); Call("CallEnded"); Call("ChooseView", true); });
        steps.Enqueue(() => Window_(_main, "12-big-dark"));
        steps.Enqueue(() => { Theme.Apply(true); });
        steps.Enqueue(() => { Window_(_main, "13-big-light"); Memory("big view"); });
        steps.Enqueue(() => { _main.Shutdown(); });

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        timer.Tick += (s, e) =>
        {
            if (steps.Count == 0) { timer.Stop(); app.Shutdown(); return; }
            try { steps.Dequeue()(); }
            catch (Exception ex) { Console.WriteLine("STEP ERROR: " + ex); }
        };
        timer.Start();
        app.Run();
        Log.Close();
        return 0;
    }
}
