// רמקול ומיקרופון לשיחה: רשימה, בחירה ועוצמה. ברירת המחדל "לתקשורת" של Windows היא זו שהשיחה משתמשת בה.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace FaksKol.App
{
    public sealed class AudioDevice
    {
        public string Id, Name;
    }

    public static class Devices
    {
        const int Communications = 2;

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumerator
        {
            void EnumAudioEndpoints(int flow, int mask, out ICollection list);
            void GetDefaultAudioEndpoint(int flow, int role, out IEndpoint d);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IEndpoint d);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICollection { void GetCount(out int n); void Item(int i, out IEndpoint d); }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEndpoint
        {
            void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            void OpenPropertyStore(int access, out IStore s);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid Id; public int Pid; }
        [StructLayout(LayoutKind.Sequential)] struct PropValue { public short Type; public short A, B, C; public IntPtr Data, Data2; }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IStore { void GetCount(out int n); void GetAt(int i, out PropKey k); void GetValue(ref PropKey k, out PropValue v); }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume
        {
            void A1(); void A2(); void A3(); void A4();
            void SetMasterVolumeLevelScalar(float level, IntPtr context);
            void A6();
            void GetMasterVolumeLevelScalar(out float level);
        }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfig { }

        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            void A1(); void A2(); void A3(); void A4(); void A5(); void A6(); void A7(); void A8(); void A9(); void A10();
            void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        }

        static IEnumerator All() { return (IEnumerator)new Enumerator(); }

        static string Name(IEndpoint d)
        {
            IStore s; PropValue v;
            d.OpenPropertyStore(0, out s);
            var key = new PropKey { Id = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };
            s.GetValue(ref key, out v);
            return v.Type == 31 ? Marshal.PtrToStringUni(v.Data) ?? "?" : "?";
        }

        static string Id(IEndpoint d)
        {
            string id;
            d.GetId(out id);
            return id;
        }

        /// <summary>רמקולים (mic=false) או מיקרופונים. ריק כשאין או כשאי אפשר לקרוא.</summary>
        public static List<AudioDevice> List(bool mic)
        {
            var found = new List<AudioDevice>();
            try
            {
                ICollection c; int n;
                All().EnumAudioEndpoints(mic ? 1 : 0, 1, out c);
                c.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IEndpoint d;
                    c.Item(i, out d);
                    found.Add(new AudioDevice { Id = Id(d), Name = Name(d) });
                }
            }
            catch (COMException e) { Log.Warn("devices: {0}", e.Message); }
            // שני התקנים באותו שם: שיהיה אפשר לבחור בכל אחד
            foreach (var same in found.GroupBy(d => d.Name).Where(g => g.Count() > 1))
            {
                int i = 1;
                foreach (var d in same) d.Name += " (" + i++ + ")";
            }
            return found;
        }

        public static string Current(bool mic)
        {
            try
            {
                IEndpoint d;
                All().GetDefaultAudioEndpoint(mic ? 1 : 0, Communications, out d);
                return Id(d);
            }
            catch (COMException) { return ""; }
        }

        public static bool Choose(string id)
        {
            try
            {
                ((IPolicyConfig)new PolicyConfig()).SetDefaultEndpoint(id, Communications);
                return true;
            }
            catch (COMException e)
            {
                Log.Warn("device: {0}", e.Message);
                return false;
            }
        }

        static IVolume VolumeOf(string id)
        {
            IEndpoint d; object o;
            All().GetDevice(id, out d);
            Guid g = typeof(IVolume).GUID;
            d.Activate(ref g, 23, IntPtr.Zero, out o);
            return (IVolume)o;
        }

        /// <summary>0 עד 1, או -1 כשאי אפשר.</summary>
        public static double Volume(string id)
        {
            try
            {
                float level;
                VolumeOf(id).GetMasterVolumeLevelScalar(out level);
                return level;
            }
            catch (COMException) { return -1; }
        }

        public static void SetVolume(string id, double level)
        {
            try { VolumeOf(id).SetMasterVolumeLevelScalar((float)Math.Max(0, Math.Min(1, level)), IntPtr.Zero); }
            catch (COMException e) { Log.Warn("volume: {0}", e.Message); }
        }
    }
}
