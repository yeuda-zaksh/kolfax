// עדכון קטן שאפשר להעביר בטלפון: רק ההבדל בין שני קובצי התוכנה (MSDelta, חלק מ-Windows), חתום.
// מסלול אחד: "KFU1", ‏SHA-256 של הקובץ הישן ושל החדש, אורך החתימה, החתימה, וההבדל.
// כמה מסלולים, מכמה גרסאות ישנות: "KFUM", ולפני כל מסלול האורך שלו. כל מסלול חתום בנפרד.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace FaksKol.App
{
    public static class Patch
    {
        public const string Extension = ".kfu";
        const int Head = 4 + 32 + 32 + 2;
        const long Limit = 5000000;

        [StructLayout(LayoutKind.Sequential)]
        struct Input { public IntPtr Start; public IntPtr Size; public int Editable; }

        [DllImport("msdelta.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateDeltaW(long types, long set, long reset, string source, string target, string sourceOptions, string targetOptions,
            Input options, IntPtr time, uint hash, string delta);
        [DllImport("msdelta.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool ApplyDeltaW(long flags, string source, string delta, string target);

        static byte[] Sha(byte[] data) { using (var s = SHA256.Create()) return s.ComputeHash(data); }

        static byte[] Signed(byte[] head, byte[] delta) { return head.Take(Head - 2).Concat(delta).ToArray(); }

        /// <summary>יוצר קובץ עדכון. key: המפתח הפרטי, שנשאר רק אצל המפרסם.</summary>
        public static void Make(string oldFile, string newFile, string output, byte[] key)
        {
            string temp = output + ".delta";
            try
            {
                if (!CreateDeltaW(0xF, 0, 0, oldFile, newFile, null, null, new Input(), IntPtr.Zero, 0, temp))
                    throw new IOException("CreateDelta " + Marshal.GetLastWin32Error());
                byte[] delta = File.ReadAllBytes(temp);
                var head = new MemoryStream();
                var w = new BinaryWriter(head);
                w.Write(Encoding.ASCII.GetBytes("KFU1"));
                w.Write(Sha(File.ReadAllBytes(oldFile)));
                w.Write(Sha(File.ReadAllBytes(newFile)));
                byte[] signature;
                using (var k = CngKey.Import(key, CngKeyBlobFormat.EccPrivateBlob))
                using (var ec = new ECDsaCng(k) { HashAlgorithm = CngAlgorithm.Sha256 })
                    signature = ec.SignData(Signed(head.ToArray(), delta));
                w.Write((ushort)signature.Length);
                w.Write(signature);
                w.Write(delta);
                File.WriteAllBytes(output, head.ToArray());
            }
            finally { File.Delete(temp); }
        }

        /// <summary>קובץ אחד שמתאים לכמה גרסאות ישנות. התוכנה בוחרת לבד את המסלול שלה.</summary>
        public static void Make(string[] oldFiles, string newFile, string output, byte[] key)
        {
            if (oldFiles.Length == 1) { Make(oldFiles[0], newFile, output, key); return; }
            var all = new MemoryStream();
            var w = new BinaryWriter(all);
            w.Write(Encoding.ASCII.GetBytes("KFUM"));
            foreach (var old in oldFiles)
            {
                string one = output + ".one";
                try
                {
                    Make(old, newFile, one, key);
                    byte[] path = File.ReadAllBytes(one);
                    w.Write(path.Length);
                    w.Write(path);
                }
                finally { File.Delete(one); }
            }
            File.WriteAllBytes(output, all.ToArray());
        }

        // המסלולים שבקובץ. null כשהקובץ קטוע
        static List<byte[]> Paths(byte[] all)
        {
            var paths = new List<byte[]>();
            if (all.Length < 4 || Encoding.ASCII.GetString(all, 0, 4) != "KFUM")
            {
                paths.Add(all);
                return paths;
            }
            for (int at = 4; at < all.Length; )
            {
                if (all.Length - at < 4) return null;
                int length = BitConverter.ToInt32(all, at);
                at += 4;
                if (length <= 0 || length > all.Length - at) return null;
                paths.Add(all.Skip(at).Take(length).ToArray());
                at += length;
            }
            return paths.Count > 0 ? paths : null;
        }

        /// <summary>בונה ב-target את הקובץ החדש. מחזיר "" בהצלחה, אחרת הסבר למשתמש. שום דבר לא רץ לפני שהחתימה נבדקה.</summary>
        public static string Apply(string current, string patch, string target, byte[] publicKey)
        {
            const string broken = "קובץ העדכון פגום.";
            if (new FileInfo(patch).Length > Limit) return broken;
            var paths = Paths(File.ReadAllBytes(patch));
            if (paths == null || paths.Any(p => p.Length < Head || Encoding.ASCII.GetString(p, 0, 4) != "KFU1")) return broken;
            byte[] now = Sha(File.ReadAllBytes(current));
            // המסלול שיוצא מהגרסה הזאת. אם אין, הראשון, כדי להסביר למה (אחרי בדיקת החתימה)
            byte[] all = paths.FirstOrDefault(p => now.SequenceEqual(p.Skip(4).Take(32))) ?? paths[0];
            int length = BitConverter.ToUInt16(all, Head - 2);
            if (all.Length <= Head + length) return broken;
            byte[] signature = all.Skip(Head).Take(length).ToArray(), delta = all.Skip(Head + length).ToArray();
            using (var k = CngKey.Import(publicKey, CngKeyBlobFormat.EccPublicBlob))
            using (var ec = new ECDsaCng(k) { HashAlgorithm = CngAlgorithm.Sha256 })
                if (!ec.VerifyData(Signed(all, delta), signature)) return "העדכון לא חתום על ידי מפרסם התוכנה, ולכן לא הותקן.";
            if (now.SequenceEqual(all.Skip(36).Take(32))) return "העדכון הזה כבר מותקן.";
            if (!now.SequenceEqual(all.Skip(4).Take(32))) return "העדכון הזה מיועד לגרסה אחרת של התוכנה.";
            string temp = target + ".delta";
            try
            {
                File.WriteAllBytes(temp, delta);
                if (!ApplyDeltaW(0, current, temp, target)) return broken;
            }
            finally { File.Delete(temp); }
            return Sha(File.ReadAllBytes(target)).SequenceEqual(all.Skip(36).Take(32)) ? "" : broken;
        }
    }
}
