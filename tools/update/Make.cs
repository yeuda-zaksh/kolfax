// newkey <קובץ מפתח פרטי> <קובץ מפתח ציבורי>  |  make <חדש.exe> <עדכון.kfu> <קובץ מפתח פרטי> <ישן.exe> [עוד ישנים]
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using FaksKol.App;

static class Make
{
    static int Main(string[] a)
    {
        if (a.Length == 3 && a[0] == "newkey")
        {
            if (File.Exists(a[1])) { Console.WriteLine("key already exists: " + a[1]); return 1; }      // מפתח שאבד: אי אפשר לעדכן יותר
            var options = new CngKeyCreationParameters { ExportPolicy = CngExportPolicies.AllowPlaintextExport };
            using (var k = CngKey.Create(CngAlgorithm.ECDsaP256, null, options))
            {
                File.WriteAllBytes(a[1], k.Export(CngKeyBlobFormat.EccPrivateBlob));
                File.WriteAllBytes(a[2], k.Export(CngKeyBlobFormat.EccPublicBlob));
            }
            return 0;
        }
        if (a.Length >= 5 && a[0] == "make")
        {
            var old = a.Skip(4).Select(Path.GetFullPath).ToArray();
            Patch.Make(old, Path.GetFullPath(a[1]), Path.GetFullPath(a[2]), File.ReadAllBytes(a[3]));
            Console.WriteLine("{0}: {1} bytes, from {2} version(s)", a[2], new FileInfo(a[2]).Length, old.Length);
            return 0;
        }
        Console.WriteLine("usage: newkey <private> <public> | make <new.exe> <out.kfu> <private> <old.exe>...");
        return 1;
    }
}
