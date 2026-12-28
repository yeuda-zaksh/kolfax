// בודק מה הטלפון מאפשר בכתיבת אנשי קשר. הבדיקה עצמה רק קוראת; השליחה היא בכפתור נפרד ובאישור.
using System; using System.Collections.Generic; using System.Drawing; using System.IO; using System.Net; using System.Net.Sockets; using System.Text; using System.Threading.Tasks; using System.Windows.Forms;
using Windows.Foundation; using Size = System.Drawing.Size; using Point = System.Drawing.Point; using Windows.Devices.Bluetooth; using Windows.Devices.Enumeration;

static class AsyncExt
{
    // AsTask המובנה דורש את Windows SDK; זה תחליף קטן שמספיק לנו, עם מגבלת זמן
    public static async Task<T> ToTask<T>(this IAsyncOperation<T> op, int seconds = 45)
    {
        var tcs = new TaskCompletionSource<T>();
        op.Completed = (o, st) =>
        {
            try
            {
                if (st == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                else if (st == AsyncStatus.Canceled) tcs.TrySetCanceled();
                else tcs.TrySetException(o.ErrorCode ?? new Exception("async operation failed"));
            }
            catch (Exception ex) { tcs.TrySetException(ex); }
        };
        if (await Task.WhenAny(tcs.Task, Task.Delay(seconds * 1000)) != tcs.Task)
        {
            try { op.Cancel(); } catch (Exception) { }     // לא להשאיר בקשה תקועה ברקע
            throw new TimeoutException("Windows did not answer in time");
        }
        return await tcs.Task;
    }
}

class BtEnd : EndPoint
{
    readonly ulong addr; readonly Guid service;
    public BtEnd(ulong a, Guid s) { addr = a; service = s; }
    public override AddressFamily AddressFamily { get { return (AddressFamily)32; } }
    public override SocketAddress Serialize()
    {
        var sa = new SocketAddress((AddressFamily)32, 30); byte[] a = BitConverter.GetBytes(addr), g = service.ToByteArray();
        for (int i = 0; i < 8; i++) sa[2 + i] = a[i];
        for (int i = 0; i < 16; i++) sa[10 + i] = g[i];
        return sa;
    }
}

static class Phone
{
    public static Guid Id(int n) { return new Guid(n.ToString("x8") + "-0000-1000-8000-00805f9b34fb"); }
    public static Socket Open(EndPoint ep)
    {
        bool tcp = ep is IPEndPoint;
        var s = tcp ? new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) : new Socket((AddressFamily)32, SocketType.Stream, (ProtocolType)3);
        try { s.ReceiveTimeout = 60000; s.SendTimeout = 20000; s.Connect(ep); return s; } catch { s.Close(); throw; }
    }

    static void Fill(Socket s, byte[] b, int at)
    {
        while (at < b.Length) { int n = s.Receive(b, at, b.Length - at, SocketFlags.None); if (n <= 0) throw new IOException("הטלפון סגר את החיבור"); at += n; }
    }
    static byte[] Ask(Socket s, byte op, byte[] body)
    {
        int n = body.Length + 3; var p = new byte[n]; p[0] = op; p[1] = (byte)(n >> 8); p[2] = (byte)n; body.CopyTo(p, 3);
        for (int i = 0; i < n; ) i += s.Send(p, i, n - i, SocketFlags.None);
        var h = new byte[3]; Fill(s, h, 0); var r = new byte[Math.Max(3, h[1] << 8 | h[2])]; h.CopyTo(r, 0); Fill(s, r, 3); return r;
    }
    static void Head(Stream m, byte id, byte[] d) { int n = d.Length + 3; m.WriteByte(id); m.WriteByte((byte)(n >> 8)); m.WriteByte((byte)n); m.Write(d, 0, d.Length); }

    // שולח כרטיס אחד, כמו "שלח איש קשר" בין שני טלפונים. מחזיר את קוד התשובה (0xA0 = התקבל)
    public static int Push(EndPoint ep, string name, string number)
    {
        byte[] utf = Encoding.UTF8.GetBytes(name); var q = new StringBuilder(); foreach (byte b in utf) q.Append("=" + b.ToString("X2"));
        byte[] card = Encoding.ASCII.GetBytes("BEGIN:VCARD\r\nVERSION:2.1\r\nN;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:" + q + ";;;;\r\nFN;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:" + q + "\r\nTEL;CELL:" + number + "\r\nEND:VCARD\r\n");
        using (var s = Open(ep))
        {
            byte[] r = Ask(s, 0x80, new byte[] { 0x10, 0, 0x20, 0 });
            if (r[0] != 0xA0) return r[0];
            var m = new MemoryStream();
            Head(m, 0x01, Encoding.BigEndianUnicode.GetBytes("test.vcf\0")); Head(m, 0x42, Encoding.ASCII.GetBytes("text/x-vcard\0"));
            m.WriteByte(0xC3); m.Write(new byte[] { 0, 0, (byte)(card.Length >> 8), (byte)card.Length }, 0, 4); Head(m, 0x49, card);
            int code = Ask(s, 0x82, m.ToArray())[0];
            try { Ask(s, 0x81, new byte[0]); } catch { }
            return code;
        }
    }

    // שאלות בלבד. שום פקודה כאן לא כותבת לטלפון ולא קוראת שמות
    public static string Serial(EndPoint ep)
    {
        var o = new StringBuilder();
        using (var s = Open(ep))
        {
            s.ReceiveTimeout = 3000;
            foreach (string c in new[] { "AT", "AT+CGMM", "AT+CPBS=?", "AT+CPBS=\"ME\"", "AT+CPBW=?" })
            {
                s.Send(Encoding.ASCII.GetBytes(c + "\r")); var t = new StringBuilder(); var b = new byte[512];
                try { while (!(t.ToString().Contains("OK\r") || t.ToString().Contains("ERROR"))) { int n = s.Receive(b); if (n <= 0) break; t.Append(Encoding.ASCII.GetString(b, 0, n)); } }
                catch (SocketException) { t.Append("(אין תשובה)"); }
                o.AppendLine("   " + c + " -> " + t.ToString().Replace("\r", " ").Replace("\n", " ").Trim());
                if (c == "AT" && !t.ToString().Contains("OK")) break;
            }
        }
        return o.ToString();
    }
}

class Probe : Form
{
    readonly ComboBox list = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
    readonly Button check = new Button { Text = "1. בדוק את הטלפון (לא משנה בו כלום)", Dock = DockStyle.Top, Height = 46 }, send = new Button { Text = "2. שלח איש קשר אחד לניסיון", Dock = DockStyle.Top, Height = 46, Enabled = false }, copy = new Button { Text = "העתק את התוצאות", Dock = DockStyle.Bottom, Height = 42 };
    readonly TextBox box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = Color.White };
    readonly List<DeviceInformation> found = new List<DeviceInformation>(); ulong addr;
    static readonly Dictionary<int, string> Known = new Dictionary<int, string> { { 0x1105, "קבלת איש קשר או קובץ (OPP)" }, { 0x1104, "סנכרון מלא (IrMC)" }, { 0x112f, "קריאת אנשי קשר (PBAP)" }, { 0x1106, "גישה לקבצים (FTP)" }, { 0x1101, "חיבור טורי (SPP)" }, { 0x1103, "חיבור מודם (DUN)" }, { 0x111f, "דיבורית (HFP)" }, { 0x1112, "אוזנייה (HSP)" }, { 0x1132, "הודעות (MAP)" } };

    public Probe()
    {
        Text = "דיבורית - בדיקת אנשי קשר"; Font = new Font("Segoe UI", 11); ClientSize = new Size(560, 520); RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; StartPosition = FormStartPosition.CenterScreen; Padding = new Padding(12);
        Controls.Add(box); Controls.Add(send); Controls.Add(check); Controls.Add(list); Controls.Add(copy);
        box.Text = "בחר את הטלפון למעלה ולחץ על כפתור 1.\r\nהטלפון צריך להיות דלוק, קרוב ומצומד למחשב.\r\n";
        check.Click += async (s, e) => await Check(); send.Click += async (s, e) => await Send(); copy.Click += (s, e) => Clipboard.SetText(box.Text);
        Load += async (s, e) => await Fill();
    }
    void Say(string t) { box.AppendText(t + "\r\n"); }

    async Task Fill()
    {
        try
        {
            foreach (var d in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)).ToTask()) { found.Add(d); list.Items.Add(d.Name); }
            for (int i = 0; i < found.Count; i++) using (var d = await BluetoothDevice.FromIdAsync(found[i].Id).ToTask()) if (d != null && d.ClassOfDevice.MajorClass == BluetoothMajorClass.Phone && list.SelectedIndex < 0) list.SelectedIndex = i;
            if (found.Count == 0) Say("לא נמצא טלפון מצומד במחשב הזה."); else if (list.SelectedIndex < 0) list.SelectedIndex = 0;
        }
        catch (Exception x) { Say("אין בלוטוס פעיל במחשב הזה. " + x.Message); }
    }

    async Task Check()
    {
        if (list.SelectedIndex < 0) return;
        check.Enabled = send.Enabled = false; box.Clear(); Say("בודק...");
        try
        {
            var ids = new List<int>();
            using (var d = await BluetoothDevice.FromIdAsync(found[list.SelectedIndex].Id).ToTask())
            {
                addr = d.BluetoothAddress; var r = await d.GetRfcommServicesAsync(BluetoothCacheMode.Uncached).ToTask();
                Say("תשובת הטלפון: " + r.Error);
                foreach (var s in r.Services)
                {
                    Guid g = s.ServiceId.Uuid; int n = BitConverter.ToInt32(g.ToByteArray(), 0); bool std = g == Phone.Id(n); string name;
                    if (std) ids.Add(n);
                    Say(" - " + (std && Known.TryGetValue(n, out name) ? name : std ? "שירות " + n.ToString("X4") : "שירות מיוחד " + g)); s.Dispose();
                }
                if (r.Error != BluetoothError.Success) { Say("לא התקבלה תשובה. ודא שהטלפון דלוק וקרוב, ונסה שוב."); return; }
            }
            foreach (int n in new[] { 0x1101, 0x1103 }) if (ids.Contains(n))
            {
                Say(Known[n] + ":");
                try { Say(await Task.Run(() => Phone.Serial(new BtEnd(addr, Phone.Id(n))))); } catch (Exception x) { Say("   לא נפתח: " + x.Message); }
            }
            send.Enabled = ids.Contains(0x1105);
            Say(""); Say(send.Enabled ? "הטלפון מוכן לקבל איש קשר. אפשר ללחוץ על כפתור 2." : "הטלפון לא הציע קבלת אנשי קשר. אם יש בטלפון הגדרה של שיתוף בבלוטוס, הפעל אותה ונסה שוב.");
        }
        catch (Exception x) { Say("תקלה: " + x.Message); }
        finally { check.Enabled = true; }
    }

    async Task Send()
    {
        if (MessageBox.Show(this, "יישלח לטלפון איש קשר חדש:\r\n\r\nניסיון דיבורית   0500000000\r\n\r\nאנשי הקשר הקיימים לא ישתנו, ואפשר למחוק אותו אחר כך בטלפון.", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.None, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign) != DialogResult.OK) return;
        send.Enabled = check.Enabled = false; Say(""); Say("שולח... אם הטלפון מבקש אישור, אשר בו.");
        try { int c = await Task.Run(() => Phone.Push(new BtEnd(addr, Phone.Id(0x1105)), "ניסיון דיבורית", "0500000000")); Say(c == 0xA0 ? "הטלפון קיבל. בדוק ברשימת אנשי הקשר אם מופיע \"ניסיון דיבורית\"." : "הטלפון סירב. קוד " + c.ToString("X2")); }
        catch (Exception x) { Say("השליחה לא הצליחה: " + x.Message); }
        finally { send.Enabled = check.Enabled = true; }
    }

    [STAThread] static int Main(string[] a)
    {
        if (a.Length == 2 && a[0] == "push") return Phone.Push(new IPEndPoint(IPAddress.Loopback, int.Parse(a[1])), "ניסיון דיבורית", "0500000000");
        if (a.Length == 2 && a[0] == "serial") { File.WriteAllText("serial.txt", Phone.Serial(new IPEndPoint(IPAddress.Loopback, int.Parse(a[1])))); return 0; }
        Application.EnableVisualStyles();
        if (a.Length == 2 && a[0] == "shot") { using (var f = new Probe()) { f.CreateControl(); f.PerformLayout(); using (var b = new Bitmap(f.Width, f.Height)) { f.ShowInTaskbar = false; f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-9000, -9000); f.Show(); for (int i = 0; i < 30; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(50); } f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(a[1]); } } return 0; }
        Application.Run(new Probe()); return 0;
    }
}
