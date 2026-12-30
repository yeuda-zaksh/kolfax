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
using KolFax.App;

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
        var o = Console.OpenStandardOutput();
        o.Write(bytes, 0, bytes.Length);
        o.Flush();
    }

    static int Fake()
    {
        var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        Say("event", "hello", "package", "Test_" + AppInfo.Version + "_x64__a");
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

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--fake") return Fake();
        _out = args[0];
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

        var steps = new Queue<Action>();
        steps.Enqueue(() => Window_(_main, "01-first-run"));
        steps.Enqueue(() =>
        {
            var devices = (IList)Field("_devices");
            Call("PickDevice", devices[0]);
        });
        steps.Enqueue(() =>
        {
            var book = (ContactBook)Field("_book");
            const string mac = "AA:BB:CC:DD:EE:FF";
            string[][] people = { new[] { "אבא", "0521234567" }, new[] { "אמא", "0527654321" }, new[] { "ישראל כהן", "0541112222" }, new[] { "מכולת השכונה", "025551234" }, new[] { "ר' משה לוי", "0583334444" } };
            foreach (var p in people) book.Add(mac, p[0], p[1]);
            string now = DateTime.Now.ToString("yyyyMMdd'T'HHmmss");
            book.AddCall(mac, "0527654321", "RECEIVED", now, 312);
            book.AddCall(mac, "025551234", "DIALED", now, 45);
            book.AddCall(mac, "0521234567", "MISSED", now, 0);
            Call("RefreshContacts");
            Call("RefreshCalls");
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
