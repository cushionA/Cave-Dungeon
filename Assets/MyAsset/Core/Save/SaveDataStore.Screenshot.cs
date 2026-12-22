using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Game.Core
{
    public partial class SaveDataStore
    {
        public const int k_ScreenshotWidth = 160;
        public const int k_ScreenshotHeight = 90;
        public const int k_ScreenshotBytes = k_ScreenshotWidth * k_ScreenshotHeight * 3;
        private const string k_ScreenshotExtension = ".preview";

        private static ulong? ScreenshotKey(string json) => TryReadIndexHash(json.AsSpan(), out ulong key) ? key : null;

        // 既存の本文の指紋から計算を続け、同じ枠の別世代や壊れた画像を除く。
        private static ulong ImageFingerprint(ulong key, byte[] pixels) =>
            Fingerprint(key, MemoryMarshal.Cast<byte, char>(pixels.AsSpan()));

        private static byte[] ReadScreenshot(string source, ulong key)
        {
            string image = source + k_ScreenshotExtension;
            if (!File.Exists(image)) return null;
            try
            {
                using FileStream stream = new FileStream(image, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length != sizeof(ulong) + k_ScreenshotBytes) return null;
                using BinaryReader reader = new BinaryReader(stream);
                ulong expected = reader.ReadUInt64();
                byte[] pixels = reader.ReadBytes(k_ScreenshotBytes);
                return pixels.Length == k_ScreenshotBytes && ImageFingerprint(key, pixels) == expected ? pixels : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        // 本文の置換が成功した時だけ同じロック内で世代を進める。画像の失敗で本体を巻き戻さない。
        private static void CommitScreenshot(string path, bool hadMain, ulong? key, byte[] pixels)
        {
            string image = path + k_ScreenshotExtension;
            string backup = path + k_BackupExtension + k_ScreenshotExtension;
            string temporary = image + k_TempExtension;
            try
            {
                if (hadMain && File.Exists(image))
                {
                    if (File.Exists(backup)) File.Replace(image, backup, null);
                    else File.Move(image, backup);
                }
                else
                {
                    if (hadMain && File.Exists(backup)) File.Delete(backup);
                    if (File.Exists(image)) File.Delete(image);
                }
                if (!key.HasValue || pixels?.Length != k_ScreenshotBytes) return;

                using (BinaryWriter writer = new BinaryWriter(File.Open(temporary, FileMode.Create, FileAccess.Write, FileShare.None)))
                {
                    writer.Write(ImageFingerprint(key.Value, pixels));
                    writer.Write(pixels);
                }
                File.Move(temporary, image);
            }
            catch (IOException) { DeleteImageFile(temporary); }
            catch (UnauthorizedAccessException) { DeleteImageFile(temporary); }
        }

        private static void DeleteScreenshot(string path)
        {
            DeleteImageFile(path + k_ScreenshotExtension);
            DeleteImageFile(path + k_ScreenshotExtension + k_TempExtension);
        }

        private static void DeleteImageFile(string file)
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
